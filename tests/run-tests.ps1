<#
  Builds the program and runs every test. Needs Windows, .NET Framework 4.8 and Python 3.9+.
  Works only on images it creates in a temporary folder; it never opens a physical disk for writing.

    -Quick     fewer random rounds and no power-loss test (about a minute)
    -NoUi      skip the window tests
    -Keep      keep the work folder and save screenshots in it
#>
param([switch]$Quick, [switch]$NoUi, [switch]$Keep)
$ErrorActionPreference = 'Stop'
$env:PYTHONDONTWRITEBYTECODE = '1'
$env:PYTHONIOENCODING = 'utf-8'
[Console]::OutputEncoding = New-Object Text.UTF8Encoding $false
$repo = Split-Path $PSScriptRoot
$work = Join-Path ([IO.Path]::GetTempPath()) ('mwdb-tests-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory $work | Out-Null
$script:failed = @()

function Step([string]$name, [scriptblock]$body) {
    Write-Host "`n== $name" -ForegroundColor Cyan
    & $body | Out-Host
    if ($LASTEXITCODE -ne 0) { $script:failed += $name; Write-Host "FAILED: $name" -ForegroundColor Red }
}

try {
    $net = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
    Step 'Build' { & "$repo\build.cmd" "$work\MacWinDiskBridge.exe" }
    if ($script:failed) { throw 'The program does not build.' }
    foreach ($t in 'ReadTests', 'WriteTests', 'MountTests', 'UiTests') {
        Step "Build $t" {
            & "$net\csc.exe" /nologo /codepage:65001 "/out:$work\$t.exe" "/lib:$net\WPF" `
                "/r:$work\MacWinDiskBridge.exe,System.Core.dll,System.Xaml.dll,System.ServiceProcess.dll,System.Web.Extensions.dll,WindowsBase.dll,PresentationCore.dll,PresentationFramework.dll" `
                "$PSScriptRoot\$t.cs"
        }
    }
    if ($script:failed) { throw 'The tests do not build.' }

    Step 'Build SetupTests' {
        & "$net\csc.exe" /nologo /codepage:65001 "/out:$work\SetupTests.exe" "/lib:$net\WPF" `
            "/r:$work\MacWinDiskBridge-Setup.exe,System.Core.dll,System.Xaml.dll,WindowsBase.dll,PresentationCore.dll,PresentationFramework.dll" `
            "$PSScriptRoot\SetupTests.cs"
    }
    Step 'Installer' { & "$work\SetupTests.exe" "$work\MacWinDiskBridge.exe" "$work\MacWinDiskBridge-Setup.exe" "$work\setup" }

    Step 'Translations' { python "$PSScriptRoot\check_translations.py" }
    Step 'Make images' { python "$PSScriptRoot\hfs_make.py" "$work\hfs"; python "$PSScriptRoot\apfs_uret.py" "$work\apfs" }
    Step 'Read HFS+' { & "$work\ReadTests.exe" read "$work\hfs" }
    Step 'Read APFS' { & "$work\ReadTests.exe" read "$work\apfs" }
    $n = if ($Quick) { 100 } else { 800 }
    Step 'Damaged HFS+ images' { & "$work\ReadTests.exe" damaged "$work\hfs\kucuk.img" $n }
    Step 'Damaged APFS images' { & "$work\ReadTests.exe" damaged "$work\apfs\cok_birim.img" $n }
    $n = if ($Quick) { 1 } else { 3 }
    Step 'Random writes' { & "$work\WriteTests.exe" random "$work\hfs" "$work\random" $n }
    Step 'Referee: random writes' { python "$PSScriptRoot\check_images.py" "$work\random" }
    if (-not $Quick) {
        Step 'Power loss at every write' { & "$work\WriteTests.exe" powerloss "$work\hfs" "$work\cut" dolu_dugum.img }
        Step 'Referee: power loss' { python "$PSScriptRoot\check_images.py" "$work\cut" }
    }
    New-Item -ItemType Directory "$work\mount", "$work\ui", "$work\ui\img" | Out-Null
    if (Get-Service WebClient -ErrorAction SilentlyContinue) {
        Copy-Item "$work\hfs\gunluk.img" "$work\mount"
        Step 'Drive letter' { & "$work\MountTests.exe" "$work\mount\gunluk.img" "$work\mount\files" }
        Step 'Referee: drive letter' { python "$PSScriptRoot\check_images.py" "$work\mount" }
    } else { Write-Host "`nDrive letter tests skipped: this Windows has no WebClient service." -ForegroundColor Yellow }
    if (-not $NoUi) {
        Copy-Item "$work\hfs\gunluk.img" "$work\ui\img"
        Step 'Window' { & "$work\UiTests.exe" "$work\apfs\cok_birim.img" "$work\ui\img\gunluk.img" "$work\ui" "$work\ui" }
        Step 'Referee: window' { python "$PSScriptRoot\check_images.py" "$work\ui\img" }
    }
}
catch { $script:failed += "$_" }
finally {
    if ($Keep) { Write-Host "`nWork folder: $work" }
    else { Get-ChildItem $work -Recurse -Force -File | ForEach-Object { $_.IsReadOnly = $false }; Remove-Item $work -Recurse -Force }
}
if ($script:failed) { Write-Host "`nFAILED: $($script:failed -join ', ')" -ForegroundColor Red; exit 1 }
Write-Host "`nAll tests passed." -ForegroundColor Green
