# Run explicitly on a disposable Windows profile without an existing Studio installation.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Setup, [Parameter(Mandatory)][string]$PreviousSetup,
      [switch]$UpgradeOnly)
$ErrorActionPreference = 'Stop'
$Setup = (Resolve-Path -LiteralPath $Setup).Path
$PreviousSetup = (Resolve-Path -LiteralPath $PreviousSetup).Path
$name = 'FTC Digital Twin Studio'
$default = "$env:LOCALAPPDATA\Programs\$name"
$data = "$env:LOCALAPPDATA\$name"
$key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\FTCDigitalTwinStudio.Desktop_is1'
$test = Join-Path ([IO.Path]::GetFullPath("$PSScriptRoot\..\..\.build")) ('install-' + [guid]::NewGuid().ToString('N').Substring(0,8))
$custom = Join-Path $env:TEMP ("Studio $([char]0x4e2d)$([char]0x6587) Path " + [guid]::NewGuid().ToString('N').Substring(0,8))
$shell = New-Object -ComObject WScript.Shell
$folders = @([Environment]::GetFolderPath('DesktopDirectory'), [Environment]::GetFolderPath('Programs'))
$links = @()
$original = @{}
function Assert-Result($condition, $message) { if (!$condition) { throw $message } }
Assert-Result (![IO.Directory]::Exists($default) -and !(Test-Path -LiteralPath $key)) 'Existing installation. Stop.'
Assert-Result (!(Test-Path -LiteralPath "$HOME\AppData\LocalLow\FTC Digital Twin Studio\config\workspace.path") -and !(Test-Path -LiteralPath "$data\workspace.txt") -and !(Test-Path -LiteralPath "$data\config\workspace.path") -and !(Test-Path -LiteralPath "$data\config\robots\default\active.txt")) 'Use an account without an active project or profile.'
Assert-Result (!$env:FTC_PROJECT -and !$env:FTC_STUDIO_LOG_DIR) 'Remove project and logging overrides before testing.'
foreach ($folder in $folders) {
    $link = "$folder\$name.lnk"
    if (Test-Path -LiteralPath $link) {
        $original[$link] = (Get-FileHash -LiteralPath $link).Hash
        $link = "$folder\$name (Installed).lnk"
    }
    Assert-Result (!(Test-Path -LiteralPath $link)) "Shortcut already exists: $link"
    $links += $link
}
[IO.Directory]::CreateDirectory($test) | Out-Null
Write-Host "Test records: $test"
function Invoke-Wizard($file, $phase, $extra) {
    $log = "$test\$phase.log"
    $options = '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP- /LOG="' + $log + '" ' + $extra
    $p = Start-Process -FilePath $file -ArgumentList $options -PassThru -WindowStyle Hidden
    Assert-Result ($p.WaitForExit(120000)) "$phase timed out. Inspect $log"
    Assert-Result ($p.ExitCode -eq 0) "$phase failed with exit code $($p.ExitCode). Inspect $log"
}
function Check-OriginalLinks {
    foreach ($link in $original.Keys) {
        Assert-Result ((Get-FileHash -LiteralPath $link).Hash -eq $original[$link]) 'Developer shortcut changed.'
    }
}
function Check-Install($dir, $exe) {
    $reg = Get-ItemProperty -LiteralPath $key
    $version = (Get-Item -LiteralPath $exe).VersionInfo.FileVersion.Trim() -replace '\.0$',''
    Assert-Result ($reg.InstallLocation.TrimEnd('\') -eq $dir -and $reg.DisplayVersion -eq $version) 'Unexpected installation path/version.'
    Assert-Result ((Get-Item -LiteralPath "$dir\$name.exe").VersionInfo.ProductVersion -eq $version) 'Wrong launcher version.'
    foreach ($link in $links) {
        $item = $shell.CreateShortcut($link)
        Assert-Result ($item.TargetPath -eq "$dir\$name.exe" -and $item.WorkingDirectory.TrimEnd('\') -eq $dir) "Bad link: $link"
        Assert-Result ($item.IconLocation.StartsWith("$dir\$name.exe", [StringComparison]::OrdinalIgnoreCase)) "Bad icon: $link"
    }
    foreach ($folder in $folders) {
        $ours = @(Get-ChildItem -LiteralPath $folder -Filter "$name*.lnk" | Where-Object { $shell.CreateShortcut($_.FullName).TargetPath -eq "$dir\$name.exe" })
        Assert-Result ($ours.Count -eq 1) 'Expected one installed shortcut in each folder.'
    }
    Check-OriginalLinks
    Write-Host "PASS registered $version, two shortcut targets, working directories and icons: $dir"
}
function Start-LinkTest($link,$dir) {
    $started = Get-Date
    Start-Process -FilePath $link -WindowStyle Hidden
    $log = $null
    $desktop = $null
    try {
        do {
            Start-Sleep -Milliseconds 400
            $desktop = Get-Process -Name Studio -ErrorAction SilentlyContinue | Where-Object Path -eq "$dir\app\Studio.exe" | Select-Object -First 1
            $log = Get-ChildItem -LiteralPath "$data\Logs" -Filter '*.log' -ErrorAction SilentlyContinue |
                Where-Object { $_.LastWriteTime -ge $started -and (Select-String -LiteralPath $_.FullName -SimpleMatch "Installed image: $dir" -Quiet) } |
                Select-Object -First 1
            if ($desktop -and $log -and (Select-String -LiteralPath $log.FullName -Pattern '  READY$' -Quiet)) { break }
        } until (((Get-Date) - $started).TotalSeconds -gt 45)
        Assert-Result ($desktop -and $log -and (Select-String -LiteralPath $log.FullName -Pattern '  READY$' -Quiet)) "No WPF READY: $link"
        $java = Get-Process -Name java -ErrorAction SilentlyContinue | Where-Object Path -eq "$dir\java\bin\java.exe"
        Assert-Result ($null -ne $java) 'Expected a bundled Java process.'
        Write-Host "PASS WPF READY and bundled Java via $link"
        $script:retainedLog = $log.FullName
    } finally {
        if ($desktop) {
            $desktop.Refresh()
            if (!$desktop.CloseMainWindow() -or !$desktop.WaitForExit(10000)) { throw 'Close the installed test window before uninstalling.' }
            Start-Sleep -Seconds 1
        }
    }
}
function Uninstall-TestCopy($dir, $phase) {
    $reg = Get-ItemProperty -LiteralPath $key
    $uninstaller = "$dir\unins000.exe"
    Assert-Result ($reg.InstallLocation.TrimEnd('\') -eq $dir -and $reg.UninstallString.Trim('"') -eq $uninstaller) 'Unexpected uninstall target. Stop.'
    Invoke-Wizard $uninstaller $phase ''
    Start-Sleep -Seconds 1
    Assert-Result (!(Test-Path -LiteralPath $key) -and !(Test-Path -LiteralPath "$dir\$name.exe")) 'Uninstall incomplete.'
    foreach ($link in $links) { Assert-Result (!(Test-Path -LiteralPath $link)) 'Installed link remained.' }
    Check-OriginalLinks
    Write-Host "PASS uninstall and preserved original links: $dir"
}
function Check-Data {
    foreach ($file in $hashes.Keys) { Assert-Result ((Get-FileHash -LiteralPath $file).Hash -eq $hashes[$file]) "Changed data: $file" }
    Write-Host 'PASS configuration, profile, external project and log hashes unchanged'
}
function Save-TestData($dir) {
    $profiles = "$data\config\robots\default"
    [IO.Directory]::CreateDirectory($profiles) | Out-Null
    $script:robot = Join-Path $profiles ('check-' + [guid]::NewGuid().ToString('N') + '.json')
    [IO.File]::Copy("$PSScriptRoot\..\..\runtime\test\motion.json", $robot)
    $external = "$test\external"
    Copy-Item -LiteralPath "$PSScriptRoot\..\..\runtime\fixtures\lifecycle" -Destination $external -Recurse
    $script:hashes = @{}
    foreach ($file in "$data\config\input.json",$robot,$retainedLog,"$external\src\main\java\fixture\MotorCycle.java") {
        $hashes[$file] = (Get-FileHash -LiteralPath $file).Hash
    }
}
if (!$UpgradeOnly) {
    Invoke-Wizard $Setup 'default' ''
    try {
        Check-Install $default $Setup
        Start-LinkTest $links[0] $default
        Start-LinkTest $links[1] $default
        Save-TestData $default
    } finally { Uninstall-TestCopy $default 'remove-default' }
    Check-Data
}
Invoke-Wizard $PreviousSetup 'previous' ('/DIR="' + $custom + '"')
try {
    Check-Install $custom $PreviousSetup
    if ($UpgradeOnly) {
        Start-LinkTest $links[0] $custom
        Save-TestData $custom
    }
    Invoke-Wizard $Setup 'upgrade' ''
    Check-Install $custom $Setup
    Check-Data
    Start-LinkTest $links[1] $custom
    & "$PSScriptRoot\Test-Image.ps1" -Image $custom
} finally { Uninstall-TestCopy $custom 'remove-upgrade' }
Check-Data
Invoke-Wizard $Setup 'reinstall' ('/DIR="' + $custom + '"')
try {
    Check-Install $custom $Setup
    Check-Data
} finally { Uninstall-TestCopy $custom 'remove-reinstall' }
Check-Data
# Remove only the unique, unchanged test profile created above.
if ((Get-FileHash -LiteralPath $robot).Hash -eq $hashes[$robot]) { [IO.File]::Delete($robot) }
Write-Host 'PASS installation lifecycle'
