param(
    [switch]$Test, [switch]$InputTest, [switch]$LauncherOnly, [switch]$Incremental, [switch]$Playground,
    [ValidatePattern('^Studio(-[0-9]+)?\.exe$')][string]$DesktopName = 'Studio.exe'
)
$ErrorActionPreference = 'Stop'
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$root = Split-Path -Parent $PSScriptRoot
$output = Join-Path $root '.build'
[IO.Directory]::CreateDirectory($output) | Out-Null
$compiler = Join-Path $framework 'csc.exe'
if (!(Test-Path -LiteralPath $compiler)) { throw 'The Windows .NET Framework compiler is required.' }

function Invoke-StudioCompiler($target, $files) {
    # Relative resources also work with commas in the project path.
    $options = @('/nologo','/platform:x64','/optimize+','/codepage:65001','/langversion:5','/warnaserror+',
        '/resource:assets\Studio.ico,Studio.ico', "/lib:$framework\WPF",
        '/reference:WindowsBase.dll,PresentationCore.dll,PresentationFramework.dll',
        '/reference:System.Xaml.dll,System.Windows.Forms.dll,System.Web.Extensions.dll',
        '/reference:System.IO.Compression.dll,System.IO.Compression.FileSystem.dll')
    & $compiler @options @target $files | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "Studio compilation failed (csc exit $LASTEXITCODE)." }
}

function Get-StudioFingerprint($inputs) {
    # Use the same ordering as EnvironmentBootstrap.ComputeSignature regardless of system locale.
    $ordered = [Collections.Generic.SortedDictionary[string,object]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($file in $inputs) { $ordered[$file.FullName] = $file }
    $records = foreach ($file in $ordered.Values) {
        $sha = [Security.Cryptography.SHA256]::Create()
        $stream = $file.OpenRead()
        try { $hash = [BitConverter]::ToString($sha.ComputeHash($stream)) }
        finally { $stream.Dispose(); $sha.Dispose() }
        '{0}|{1}|{2}' -f $file.FullName.Substring($root.Length), $file.LastWriteTimeUtc.Ticks, $hash
    }
    return ($records -join [Environment]::NewLine)
}

function Test-StudioBinary($path, $signature) {
    $stamp = Join-Path $output ([IO.Path]::GetFileName($path) + '.inputs')
    return ($Incremental -and [IO.File]::Exists($path) -and [IO.File]::Exists($stamp) -and
        [IO.File]::GetLastWriteTimeUtc($stamp) -ge [IO.File]::GetLastWriteTimeUtc($path) -and
        [IO.File]::ReadAllText($stamp) -ceq $signature)
}

function Remove-PreviousImage($file) {
    # The old image remains mapped until its own session exits. Retry on a later build.
    try { [IO.File]::Delete($file) }
    catch [IO.IOException] { }
    catch [UnauthorizedAccessException] { }
}

function Publish-StudioBinary($path, $signature, $files, $resource) {
    $name = [IO.Path]::GetFileName($path)
    $stage = [IO.Directory]::CreateDirectory((Join-Path $output ([guid]::NewGuid().ToString('N')))).FullName
    $temp = Join-Path $stage $name
    try {
        Invoke-StudioCompiler @('/target:winexe', "/out:$temp", '/win32icon:assets\Studio.ico', $resource) $files
        if ([IO.File]::Exists($path)) {
            # Rename a loaded launcher image instead of writing through its open handle.
            $old = Join-Path $output ("previous-" + [guid]::NewGuid().ToString('N') + '.exe')
            [IO.File]::Move($path, $old)
            try { [IO.File]::Move($temp, $path) }
            catch { [IO.File]::Move($old, $path); throw }
            Remove-PreviousImage $old
        } else { [IO.File]::Move($temp, $path) }
        [IO.File]::WriteAllText((Join-Path $output "$name.inputs"), $signature)
        Write-Host "Built $path"
    } finally {
        if ([IO.File]::Exists($temp)) { [IO.File]::Delete($temp) }
        [IO.Directory]::Delete($stage)
    }
}

Push-Location -LiteralPath $PSScriptRoot
try {
    $sources = @(Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.cs' -File)
    $files = @($sources.Name)
    $files += '/resource:assets\REV-31-1595.gz,1595.gz','/resource:assets\REV-31-1153.gz,1153.gz'
    $files += '/resource:assets\3606-0000-0096.gz,3606-0000-0096.gz','/resource:assets\3606-0100-0096.gz,3606-0100-0096.gz'
    $files += '/resource:assets\BioBuzz.gz,BioBuzz.gz'
    $files += '/resource:ConfigureRobot.xaml,ConfigureRobot.xaml'
    if ($Playground) {
        $files += @(Get-ChildItem -LiteralPath "$PSScriptRoot\physics" -Filter '*.cs' -File | ForEach-Object FullName)
        Invoke-StudioCompiler @('/target:exe','/main:Studio.Playground',"/out:$output\PhysicsPlayground.exe",'/resource:Main.xaml,Main.xaml','/resource:physics\Playground.xaml,Playground.xaml') $files
        return
    }
    if ($InputTest -or $Test) {
        if ($InputTest) {
            $files += @(Get-ChildItem -LiteralPath "$PSScriptRoot\test" -Filter '*.cs' -File |
                Where-Object { $_.Name -notlike 'Collision*Test.cs' -and $_.Name -notlike 'Wiring*Test.cs' -and $_.Name -notin 'Smoke.cs','ConfigureTest.cs','SensorEditorTest.cs','RobotModelTest.cs' } | ForEach-Object FullName)
            $target = @('/target:exe', '/main:Studio.InputTest', "/out:$output\InputTest.exe")
        } else {
            $files += 'test\Smoke.cs'
            $files += 'test\ConfigureTest.cs'
            $files += 'test\SensorEditorTest.cs'
            $files += 'test\RobotModelTest.cs'
            $files += @(Get-ChildItem -LiteralPath "$PSScriptRoot\test" -Filter 'Wiring*Test.cs' -File | ForEach-Object FullName)
            $files += @(Get-ChildItem -LiteralPath "$PSScriptRoot\test" -Filter 'Collision*Test.cs' -File | ForEach-Object FullName)
            $target = @('/target:exe', '/main:Studio.Smoke', "/out:$output\StudioSmoke.exe")
        }
        Invoke-StudioCompiler ($target + '/resource:Main.xaml,Main.xaml') $files
        return
    }

    $common = @(Get-Item -LiteralPath "$PSScriptRoot\build.ps1","$root\studio.ps1","$PSScriptRoot\Brand.cs","$PSScriptRoot\ShellIdentity.cs","$PSScriptRoot\WorkspaceHistory.cs")
    $common += @(Get-ChildItem -LiteralPath "$PSScriptRoot\assets" -Recurse -File |
        Where-Object { $_.Extension -in '.ico','.png','.jpg','.jpeg','.svg','.bmp','.xaml','.gz' -and $_.Name -notmatch '^[~.]' })
    $launcher = Join-Path $root 'FTC Digital Twin Studio.exe'
    if ([IO.File]::Exists($launcher)) {
        foreach ($old in (Get-ChildItem -LiteralPath $output -File -Filter 'previous-*.exe')) {
            if ($old.Name -match '^previous-[a-f0-9]{32}\.exe$') { Remove-PreviousImage $old.FullName }
        }
    }
    $launchSources = @(Get-ChildItem -LiteralPath "$PSScriptRoot\launcher" -Filter '*.cs' -File)
    $signature = Get-StudioFingerprint ($common + $launchSources + (Get-Item -LiteralPath "$PSScriptRoot\launcher\Splash.xaml"))
    if (!(Test-StudioBinary $launcher $signature)) {
        Publish-StudioBinary $launcher $signature (@('Brand.cs','ShellIdentity.cs','WorkspaceHistory.cs') + $launchSources.FullName) '/resource:launcher\Splash.xaml,Splash.xaml'
    }
    if ($LauncherOnly) { return }

    $signature = Get-StudioFingerprint ($common + $sources + (Get-Item -LiteralPath "$PSScriptRoot\Main.xaml","$PSScriptRoot\ConfigureRobot.xaml"))
    for ($index = 0; $index -le 8; $index++) {
        $name = if (!$index) { $DesktopName } else { "Studio-$index.exe" }
        $path = Join-Path $output $name
        if (!(Test-StudioBinary $path $signature)) {
            if ([IO.File]::Exists($path)) {
                try { [IO.File]::Open($path, 'Open', 'ReadWrite', 'None').Dispose() }
                catch [IO.IOException] { continue }
            }
            Publish-StudioBinary $path $signature $files '/resource:Main.xaml,Main.xaml'
        }
        return $path
    }
    throw 'All Studio desktop build slots are in use. Close an older Studio window and retry.'
} finally { Pop-Location }
