<#
  Builds the program and runs every test. Needs Windows, .NET Framework 4.8 and Python 3.9+.
  Works only on images it creates in a temporary folder; it never opens a physical disk for writing.

    -Quick     fewer random rounds and no power-loss test (about a minute)
    -NoUi      skip the tests with a real window (it stays off-screen)
    -NoMount   skip the test that mounts a real drive letter
    -Keep      keep the work folder and save screenshots in it
#>
param([switch]$Quick, [switch]$NoUi, [switch]$NoMount, [switch]$Keep)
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
    foreach ($t in 'ReadTests', 'WriteTests', 'MountTests', 'UiTests', 'FormatTests') {
        Step "Build $t" {
            & "$net\csc.exe" /nologo /codepage:65001 "/out:$work\$t.exe" "/lib:$net\WPF" `
                "/r:$work\MacWinDiskBridge.exe,System.Core.dll,System.Xaml.dll,System.ServiceProcess.dll,System.Web.Extensions.dll,WindowsBase.dll,PresentationCore.dll,PresentationFramework.dll" `
                "$PSScriptRoot\$t.cs"
        }
    }
    $more = @{ SafetyTests = 'FakeDisk'; CopyTests = 'FakeDisk'; WindowTests = 'FakeDisk', 'PrivateHive', 'ReadOnlyWindowTests', 'WindowsDiskTests' }
    foreach ($t in $more.Keys) {
        Step "Build $t" {
            & "$net\csc.exe" /nologo /codepage:65001 "/out:$work\$t.exe" "/lib:$net\WPF" `
                "/r:$work\MacWinDiskBridge.exe,System.Core.dll,System.Xaml.dll,WindowsBase.dll,PresentationCore.dll,PresentationFramework.dll" `
                "$PSScriptRoot\$t.cs" ($more[$t] | ForEach-Object { "$PSScriptRoot\$_.cs" })
        }
    }
    if ($script:failed) { throw 'The tests do not build.' }

    Step 'Build SetupTests' {
        & "$net\csc.exe" /nologo /codepage:65001 "/out:$work\SetupTests.exe" "/lib:$net\WPF" `
            "/r:$work\MacWinDiskBridge-Setup.exe,System.Core.dll,System.Xaml.dll,WindowsBase.dll,PresentationCore.dll,PresentationFramework.dll" `
            "$PSScriptRoot\SetupTests.cs" "$PSScriptRoot\PrivateHive.cs"
    }
    Step 'Installer' { & "$work\SetupTests.exe" "$work\MacWinDiskBridge.exe" "$work\MacWinDiskBridge-Setup.exe" "$work\setup" }

    Step 'Translations' { python "$PSScriptRoot\check_translations.py" }
    Step 'Make images' { python "$PSScriptRoot\hfs_make.py" "$work\hfs"; python "$PSScriptRoot\apfs_uret.py" "$work\apfs" }
    Step 'Encryption of the test images' { python "$PSScriptRoot\aes_make.py" }
    Step 'Make compressed images' { python "$PSScriptRoot\dmg_make.py" "$work\hfs" }
    Step 'Make images with losses' { python "$PSScriptRoot\extras_make.py" "$work\extras" "$work\hfs" }
    Step 'Compression, keys and previews' { python "$PSScriptRoot\format_make.py" "$work\formats"; & "$work\FormatTests.exe" "$work\formats" $(if ($Quick) { 20 } else { 200 }) }
    Step 'Read HFS+' { & "$work\ReadTests.exe" read "$work\hfs" }
    Step 'Make special images' {
        # Kept apart: the random test writes to every image in the hfs folder, and some of these must refuse that.
        Copy-Item "$work\hfs" "$work\special" -Recurse
        python "$PSScriptRoot\sparse_make.py" "$work\special"
        python "$PSScriptRoot\journal_make.py" "$work\special"
        Copy-Item "$work\apfs\duz.img" "$work\special\apfs.img"
    }
    Step 'Read APFS' { & "$work\ReadTests.exe" read "$work\apfs" }
    $n = if ($Quick) { 100 } else { 800 }
    Step 'Damaged HFS+ images' { & "$work\ReadTests.exe" damaged "$work\hfs\kucuk.img" $n }
    Step 'Damaged APFS images' { & "$work\ReadTests.exe" damaged "$work\apfs\cok_birim.img" $n }
    Step 'Damaged compressed files' { & "$work\ReadTests.exe" damaged "$work\hfs\sikisik.img" ([int]($n / 2)) }
    Step 'Damaged encrypted images' { & "$work\ReadTests.exe" damaged "$work\apfs\filevault.img" $n }
    Step 'Damaged images with snapshots' { & "$work\ReadTests.exe" damaged "$work\apfs\anlik.img" $n }
    foreach ($t in Get-ChildItem "$work\hfs\*.dmg") { Step "Damaged $($t.Name)" { & "$work\ReadTests.exe" damaged $t.FullName ([int]($n / 4)) } }
    Step 'Sync, rescue copy, usage' { & "$work\CopyTests.exe" "$work\hfs" "$work\copy" "$work\extras" "$work\apfs" }
    Step 'Command line' { python "$PSScriptRoot\cli_test.py" "$work\mwdb.exe" "$work\hfs" "$work\apfs" "$work\cli" "$work\extras" }
    Step 'Typed password (console without a window)' { python "$PSScriptRoot\console_test.py" "$work\mwdb.exe" "$work\apfs" }
    Step 'Safety rules' { & "$work\SafetyTests.exe" rules "$work\special" "$work\rules" }
    Step 'Referee: safety rules' { python "$PSScriptRoot\check_images.py" "$work\rules" }
    Step 'Window logic (never shown)' { & "$work\WindowTests.exe" "$work\hfs" "$work\window" "$work\apfs" "$work\extras" }
    Step 'Referee: window logic' { python "$PSScriptRoot\check_images.py" "$work\window" }
    $n = if ($Quick) { 1 } else { 3 }
    Step 'Random writes' { & "$work\WriteTests.exe" random "$work\hfs" "$work\random" $n }
    Step 'Referee: random writes' { python "$PSScriptRoot\check_images.py" "$work\random" }
    if (-not $Quick) {
        Step 'Power loss at every write' { & "$work\WriteTests.exe" powerloss "$work\hfs" "$work\cut" dolu_dugum.img }
        Step 'Referee: power loss' { python "$PSScriptRoot\check_images.py" "$work\cut" }
        Step 'Power loss with a write cache' { & "$work\SafetyTests.exe" power "$work\special" "$work\cache" 1 }
        Step 'Referee: write cache' { python "$PSScriptRoot\check_images.py" "$work\cache" }
    }
    New-Item -ItemType Directory "$work\mount", "$work\ui", "$work\ui\img" | Out-Null
    if ($NoMount) { Write-Host "`nDrive letter tests skipped (-NoMount)." -ForegroundColor Yellow }
    elseif (Get-Service WebClient -ErrorAction SilentlyContinue) {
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
