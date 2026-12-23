# Tests, then builds the portable package: releases/<version>/FlowDesk-<version>-win-x64.zip
param([switch]$SkipTests)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$version = ([xml](Get-Content Directory.Build.props)).Project.PropertyGroup.Version
function Invoke-Checked([scriptblock]$Command) { & $Command; if ($LASTEXITCODE -ne 0) { throw "Failed: $Command" } }

if (-not $SkipTests) { Invoke-Checked { dotnet test tests/FlowDesk.Tests -c Release --nologo } }
$out = Join-Path $PSScriptRoot "releases/$version"
$app = Join-Path $out 'FlowDesk'
if (Test-Path $app) { Remove-Item $app -Recurse -Force }
Invoke-Checked { dotnet publish src/FlowDesk.App -c Release -r win-x64 --self-contained -p:DebugType=none -p:SatelliteResourceLanguages=en -o $app --nologo }
# Everything that the README links to.
Copy-Item LICENSE, THIRD_PARTY_NOTICES.md, README.md, README.tr.md, CHANGELOG.md, CONTRIBUTING.md, SECURITY.md, docs $app -Recurse
New-Item -ItemType Directory -Force (Join-Path $app 'assets') | Out-Null
Copy-Item assets/logo.svg (Join-Path $app 'assets')
$zip = Join-Path $out "FlowDesk-$version-win-x64.zip"
if (Test-Path $zip) { Remove-Item $zip }
Invoke-Checked { & "$env:SystemRoot\System32\tar.exe" -a -c -f $zip -C $out FlowDesk }
[IO.File]::WriteAllText((Join-Path $out 'SHA256SUMS.txt'), "$((Get-FileHash $zip -Algorithm SHA256).Hash.ToLower())  $(Split-Path $zip -Leaf)`n")
Write-Output "$zip ($([math]::Round((Get-Item $zip).Length / 1MB)) MB)"
