<#
Copies src/Shelf, the pages and the launching that plugins for PC games have in common, into another plugin. The original is here.

  .\tools\shelf.ps1 ..\VibeCast-plugin-xbox           copies it
  .\tools\shelf.ps1 ..\VibeCast-plugin-xbox -Check    only says what is different
#>
param([Parameter(Mandatory)][string]$Plugin, [switch]$Check)

$ErrorActionPreference = 'Stop'
$from = Join-Path (Split-Path $PSScriptRoot) 'src\Shelf'
$dir = (Resolve-Path $Plugin).Path
if (-not (Test-Path "$dir\plugin.json")) { throw "$dir is not a plugin: it has no plugin.json." }
$to = "$dir\src\Shelf"
New-Item -ItemType Directory -Force $to | Out-Null

$names = @(Get-ChildItem $from -File | ForEach-Object Name)
$other = @(Get-ChildItem $to -File | ForEach-Object Name)
foreach ($n in $names) {
    if (($other -contains $n) -and (Get-FileHash "$from\$n").Hash -eq (Get-FileHash "$to\$n").Hash) { continue }
    if ($Check) { "$n is different"; continue }
    Copy-Item "$from\$n" "$to\$n" -Force
    "$n copied"
}
# Never deleted here: it may be the other plugin's own.
$other | Where-Object { $names -notcontains $_ } | ForEach-Object { "$_ is only there" }
