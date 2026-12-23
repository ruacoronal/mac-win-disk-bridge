<#
  Reads images made by macOS and writes to copies of the HFS+ ones. Image files only.
  Usage: tests\macos\run-windows.ps1 <folder from make_images.sh>
#>
param([Parameter(Mandatory = $true)][string]$Images)
$ErrorActionPreference = 'Stop'
$tests = Split-Path $PSScriptRoot
$repo = Split-Path $tests
$Images = (Resolve-Path $Images).Path
$net = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$bin = Join-Path $Images 'bin'
$written = Join-Path $Images 'written'
New-Item -ItemType Directory -Force $bin, $written | Out-Null
Copy-Item "$repo\dist\MacWinDiskBridge.exe" $bin
foreach ($t in @('ReadTests'), @('SafetyTests', 'FakeDisk')) {
    & "$net\csc.exe" /nologo /codepage:65001 "/out:$bin\$($t[0]).exe" `
        "/r:$bin\MacWinDiskBridge.exe,System.Core.dll,System.Web.Extensions.dll" ($t | ForEach-Object { "$tests\$_.cs" })
    if ($LASTEXITCODE) { exit 1 }
}
$failed = $false
& "$bin\ReadTests.exe" read $Images
if ($LASTEXITCODE) { $failed = $true }
& "$bin\SafetyTests.exe" packed "$Images\packed" "$bin\work"
if ($LASTEXITCODE) { $failed = $true }
& "$bin\SafetyTests.exe" write $Images $written
if ($LASTEXITCODE) { $failed = $true }
if ($failed) { exit 1 }
