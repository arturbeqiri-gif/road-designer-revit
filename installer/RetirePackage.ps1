param(
    [Parameter(Mandatory)][ValidateSet('2026','2027')][string]$Version,
    [Parameter(Mandatory)][ValidatePattern('^build-[0-9]{8}T[0-9]{9}$')][string]$Package,
    [Parameter(Mandatory)][ValidatePattern('^[0-9]+(,[0-9]+)*$')][string]$Instances
)
$ErrorActionPreference='Stop'
foreach($number in $Instances.Split(',')){
    $instance=Get-Process -Id ([int]$number) -ErrorAction SilentlyContinue
    if($instance -and $instance.ProcessName -eq 'Revit'){$instance.WaitForExit()}
}
$root=Join-Path $env:LOCALAPPDATA "RevitRoadDesigner\$Version"
$path=Join-Path $root $Package
if(!(Test-Path -LiteralPath $path -PathType Container)){return}
foreach($part in @((Split-Path $root -Parent),$root,$path)){
    if((Get-Item -LiteralPath $part).Attributes -band [IO.FileAttributes]::ReparsePoint){return}
}
if((Resolve-Path -LiteralPath $path).Path -ne $path){return}
$manifest=Join-Path $env:APPDATA "Autodesk\Revit\Addins\$Version\RevitRoadDesigner.addin"
$active=([xml](Get-Content -LiteralPath $manifest -Raw -Encoding UTF8)).RevitAddIns.AddIn.Assembly
if(!(Test-Path -LiteralPath $active) -or (Split-Path $active -Parent) -eq $path){return}
foreach($instance in @(Get-Process -Name Revit -ErrorAction SilentlyContinue)){
    if($instance.Modules | Where-Object {(Split-Path $_.FileName -Parent) -eq $path}){return}
}
$files=@('RoadDesigner.Revit.dll','RoadDesigner.Core.dll','RoadDesigner.UI.dll','RoadDesigner.Revit.deps.json')
$items=@(Get-ChildItem -LiteralPath $path -Force)
if($items.Count -ne $files.Count){return}
foreach($item in $items){
    if($item.PSIsContainer -or $item.Name -notin $files -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)){return}
}
$archive=Join-Path (Split-Path $PSScriptRoot -Parent) "artifacts\retired-$Version-on-exit"
New-Item -ItemType Directory -Force -Path $archive | Out-Null
Move-Item -LiteralPath $path -Destination $archive
