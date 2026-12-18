param([ValidateSet('2026','2027')][string]$Version='2027',[switch]$SkipBuild)
$ErrorActionPreference='Stop'
$repoRoot=Split-Path $PSScriptRoot -Parent
$config='Revit'+$Version
$tfm=if($Version -eq '2027'){'net10.0-windows'}else{'net8.0-windows'}
if(-not $SkipBuild){ & dotnet build (Join-Path $repoRoot 'src\RoadDesigner.Revit\RoadDesigner.Revit.csproj') -c $config -v:q; if($LASTEXITCODE -ne 0){throw 'Build failed'} }
$source=Join-Path $repoRoot "src\RoadDesigner.Revit\bin\$config\$tfm"
$buildStamp=Get-Date -Format 'yyyyMMddTHHmmssfff'
$root=Join-Path $env:LOCALAPPDATA "RevitRoadDesigner\$Version"
$target=Join-Path $root "build-$buildStamp"
$manifestDir=Join-Path $env:APPDATA "Autodesk\Revit\Addins\$Version"
$manifest=Join-Path $manifestDir 'RevitRoadDesigner.addin'
$files=@('RoadDesigner.Revit.dll','RoadDesigner.Core.dll','RoadDesigner.UI.dll','RoadDesigner.Revit.deps.json')
New-Item -ItemType Directory -Path $root,$manifestDir -Force | Out-Null
foreach($dir in @((Split-Path $root -Parent),$root)){
    if((Get-Item -LiteralPath $dir).Attributes -band [IO.FileAttributes]::ReparsePoint){throw "Unexpected linked installation directory: $dir"}
}
$hashes=@{}
foreach($name in $files){$hashes[$name]=(Get-FileHash -LiteralPath (Join-Path $source $name)).Hash}
function Test-RoadPackage([string]$Directory){
    foreach($name in $files){
        $path=Join-Path $Directory $name
        if(!(Test-Path -LiteralPath $path -PathType Leaf) -or (Get-FileHash -LiteralPath $path).Hash -ne $hashes[$name]){return $false}
    }
    return $true
}
$previous=@(Get-ChildItem -LiteralPath $root -Directory | Where-Object {
    $_.Name -match '^build-[0-9]{8}T[0-9]{9}$' -and $_.Parent.FullName -eq $root -and !($_.Attributes -band [IO.FileAttributes]::ReparsePoint)
})
$current=''
if(Test-Path -LiteralPath $manifest){
    $current=Split-Path ([xml](Get-Content -LiteralPath $manifest -Raw -Encoding UTF8)).RevitAddIns.AddIn.Assembly -Parent
}
if($current -in $previous.FullName -and (Test-RoadPackage $current)){
    $target=$current
}else{
    New-Item -ItemType Directory -Path $target | Out-Null
    foreach($name in $files){Copy-Item -LiteralPath (Join-Path $source $name) -Destination $target}
}
if(!(Test-RoadPackage $target)){throw 'Package verification failed. Previous manifest retained.'}
$assembly=[System.Security.SecurityElement]::Escape((Join-Path $target 'RoadDesigner.Revit.dll'))
$xml=@"
<?xml version="1.0" encoding="utf-8"?>
<RevitAddIns>
  <AddIn Type="Application">
    <Name>Revit Road Designer</Name>
    <Assembly>$assembly</Assembly>
    <AddInId>62823914-30E4-4A62-BD74-2D8C1FB8DC24</AddInId>
    <FullClassName>RoadDesigner.Revit.App</FullClassName>
    <VendorId>RRDS</VendorId>
    <VendorDescription>Local parametric road design</VendorDescription>
  </AddIn>
</RevitAddIns>
"@
$temp="$manifest.$buildStamp.tmp"
[System.IO.File]::WriteAllText($temp,$xml)
if(Test-Path -LiteralPath $manifest){[IO.File]::Replace($temp,$manifest,"$temp.bak");Remove-Item -LiteralPath "$temp.bak"}
else{[IO.File]::Move($temp,$manifest)}
$active=([xml](Get-Content -LiteralPath $manifest -Raw -Encoding UTF8)).RevitAddIns.AddIn.Assembly
if($active -ne (Join-Path $target 'RoadDesigner.Revit.dll') -or !(Test-RoadPackage $target)){throw 'Active installation verification failed.'}
Write-Host "Installed Revit $Version add-in: $target"
$loaded=@()
foreach($process in @(Get-Process -Name Revit -ErrorAction SilentlyContinue)){
    try{
        $loaded+=@($process.Modules | Where-Object {$_.ModuleName -in $files} | ForEach-Object {Split-Path $_.FileName -Parent})
    }catch{Write-Warning 'Unable to check loaded libraries. Cleanup deferred.';return}
}
# Move only complete, known plugin packages. Never move libraries, RVT files or unknown content.
$archive=Join-Path $repoRoot "artifacts\retired-$Version-$buildStamp"
foreach($dir in @($previous.FullName)+@($root)){
    if(!$dir -or $dir -eq $target){continue}
    if($dir -in $loaded){
        if($dir -ne $root){
            $packageName=Split-Path $dir -Leaf
            $instances=(Get-Process -Name Revit -ErrorAction SilentlyContinue).Id -join ','
            if($instances){
                $helper=Join-Path $PSScriptRoot 'RetirePackage.ps1'
                Start-Process -FilePath 'powershell.exe' -WindowStyle Hidden -ArgumentList @(
                    '-NoProfile','-ExecutionPolicy','Bypass','-File',('"{0}"' -f $helper),
                    '-Version',$Version,'-Package',$packageName,'-Instances',$instances
                )
                Write-Host "Will archive $packageName when Revit closes."
            }
        }
        continue
    }
    $items=@(Get-ChildItem -LiteralPath $dir -Force)
    $package=@($items | Where-Object {$_.Name -in $files -and !$_.PSIsContainer -and !($_.Attributes -band [IO.FileAttributes]::ReparsePoint)})
    if($package.Count -ne $files.Count){continue}
    if($dir -ne $root -and $items.Count -ne $files.Count){continue}
    try{
        if(!(Test-Path -LiteralPath $archive)){New-Item -ItemType Directory -Path $archive | Out-Null}
        if($dir -eq $root){
            foreach($file in $package){Move-Item -LiteralPath $file.FullName -Destination $archive}
        }else{
            if((Split-Path (Resolve-Path -LiteralPath $dir).Path -Parent) -ne $root){throw 'Unexpected package path'}
            Move-Item -LiteralPath $dir -Destination $archive
        }
    }catch{Write-Warning "Cleanup deferred for $dir. $_"}
}
if(Test-Path -LiteralPath $archive){Write-Host "Retired packages: $archive"}
if($loaded.Count -and $target -notin $loaded){Write-Host 'Restart Revit to load the updated add-in.'}
