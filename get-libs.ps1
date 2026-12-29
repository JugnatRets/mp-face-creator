# Copies the three CodeWalker libraries this project builds against into lib\. They aren't in the repository.
param([Parameter(Mandatory)][string]$CodeWalker)
$ErrorActionPreference = 'Stop'
$lib = Join-Path $PSScriptRoot 'lib'
New-Item -ItemType Directory -Force $lib | Out-Null
foreach ($name in 'CodeWalker.Core.dll', 'SharpDX.dll', 'SharpDX.Mathematics.dll') { Copy-Item (Join-Path $CodeWalker $name) $lib }
"Copied to $lib"
