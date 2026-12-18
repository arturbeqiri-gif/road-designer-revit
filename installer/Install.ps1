param([ValidateSet('2026','2027')][string]$Version='2027',[switch]$SkipBuild)
$ErrorActionPreference='Stop'
$repoRoot=Split-Path $PSScriptRoot -Parent
$config='Revit'+$Version
$tfm=if($Version -eq '2027'){'net10.0-windows'}else{'net8.0-windows'}
if(-not $SkipBuild){ & dotnet build (Join-Path $repoRoot 'src\RoadDesigner.Revit\RoadDesigner.Revit.csproj') -c $config -v:q; if($LASTEXITCODE -ne 0){throw 'Build failed'} }
$source=Join-Path $repoRoot "src\RoadDesigner.Revit\bin\$config\$tfm"
$buildStamp=Get-Date -Format 'yyyyMMddTHHmmssfff'
$target=Join-Path $env:LOCALAPPDATA "RevitRoadDesigner\$Version\build-$buildStamp"
$manifestDir=Join-Path $env:APPDATA "Autodesk\Revit\Addins\$Version"
New-Item -ItemType Directory -Path $target,$manifestDir -Force | Out-Null
foreach($name in @('RoadDesigner.Revit.dll','RoadDesigner.Core.dll','RoadDesigner.UI.dll','RoadDesigner.Revit.deps.json')){Copy-Item -LiteralPath (Join-Path $source $name) -Destination $target -Force}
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
[System.IO.File]::WriteAllText((Join-Path $manifestDir 'RevitRoadDesigner.addin'),$xml)
Write-Host "Installed Revit $Version add-in: $target"
Write-Host 'Restart Revit to load the Road Designer ribbon.'
