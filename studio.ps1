param(
    [ValidateSet('Desktop', 'Build', 'List', 'Serve', 'Replay', 'Test', 'InputTest')]
    [string]$Mode = 'Desktop',
    [string]$Project = $env:FTC_PROJECT,
    [string]$Config,
    [string]$InputConfig = "$PSScriptRoot\config\input.json",
    [string]$Replay,
    [string]$Jdk = $env:JAVA_HOME,
    [string]$AndroidSdk = $env:ANDROID_HOME,
    [switch]$Fetch,
    [switch]$GuiStartup
)
$ErrorActionPreference = 'Stop'
if ($GuiStartup) {
    if ($Mode -ne 'Desktop') { throw 'GUI startup requires Desktop mode.' }
    [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
    $ProgressPreference = 'SilentlyContinue'
}
function Write-StudioStage([string]$message) {
    if ($GuiStartup) { [Console]::WriteLine("STAGE $message") }
}

$androidInstalls = @(Get-ItemProperty -LiteralPath 'HKCU:\SOFTWARE\Android Studio','HKLM:\SOFTWARE\Android Studio' -ErrorAction SilentlyContinue)

function Resolve-StudioJdk {
    $compiler = Get-Command javac.exe -ErrorAction SilentlyContinue
    $roots = @($Jdk, "$env:ProgramFiles\Android\Android Studio\jbr")
    foreach ($install in $androidInstalls) { if ($install.Path) { $roots += "$($install.Path)\jbr" } }
    if ($compiler) { $roots += Split-Path -Parent (Split-Path -Parent $compiler.Source) }
    foreach ($root in $roots) {
        if ($root -and [IO.File]::Exists("$root\bin\javac.exe") -and [IO.File]::Exists("$root\bin\java.exe")) {
            if ([IO.File]::Exists("$root\release")) {
                $version = Select-String -LiteralPath "$root\release" -Pattern '^JAVA_VERSION="(\d+)'
                if ($version -and [int]$version.Matches[0].Groups[1].Value -lt 17) { continue }
            }
            return (Resolve-Path -LiteralPath $root).Path
        }
    }
    throw 'JDK 17+ required. Use -Jdk with the JDK root or the Android Studio jbr directory.'
}

function Resolve-StudioAndroidJar {
    $roots = @($AndroidSdk, $env:ANDROID_SDK_ROOT)
    $local = if ($Project) { Join-Path $Project 'local.properties' }
    if ($local -and (Test-Path -LiteralPath $local -PathType Leaf)) {
        foreach ($line in Get-Content -LiteralPath $local) {
            if ($line -match '^sdk\.dir=(.+)$') { $roots += $Matches[1].Replace('\:', ':').Replace('\\', '\') }
        }
    }
    $roots += "$env:LOCALAPPDATA\Android\Sdk"
    foreach ($install in $androidInstalls) {
        if ($install.SdkPath) { $roots += $install.SdkPath }
        if ($install.Path) { $roots += "$($install.Path)-SDK" }
    }
    $foundSdk = $false
    foreach ($root in $roots) {
        if (!$root -or !(Test-Path -LiteralPath "$root\platforms")) { continue }
        $foundSdk = $true
        $platform = Get-ChildItem -LiteralPath "$root\platforms" -Directory |
            Where-Object { $_.Name -match '^android-(3[4-9]|[4-9]\d)(\.\d+)?$' } |
            Sort-Object Name | Where-Object { Test-Path -LiteralPath "$($_.FullName)\android.jar" } |
            Select-Object -First 1
        if ($platform) { return (Join-Path $platform.FullName 'android.jar') }
    }
    if ($foundSdk) { throw 'Missing android.jar. Install Android SDK Platform 34 or newer.' }
    throw 'Android SDK not found. Set ANDROID_HOME or -AndroidSdk.'
}

function Get-StudioDigest([IO.Stream]$stream) {
    $sha = [Security.Cryptography.SHA256]::Create()
    try { return [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-', '') }
    finally { $stream.Dispose(); $sha.Dispose() }
}

function Install-StudioDependency($group, $name, $version, $extension, $digest) {
    $filename = "$name-$version.$extension"
    $stored = Join-Path $build "dependencies\$filename"
    $target = Join-Path $build "lib\$name.jar"
    $file = $stored
    if (!(Test-Path -LiteralPath $stored)) {
        $cached = Get-ChildItem -LiteralPath "$cache\$group\$name\$version" -File -Recurse -Filter $filename -ErrorAction SilentlyContinue |
            Select-Object -First 1
        if ($cached) {
            $file = $cached.FullName
        } elseif ($Fetch) {
            $url = "https://repo.maven.apache.org/maven2/$($group.Replace('.', '/'))/$name/$version/$filename"
            Invoke-WebRequest -Uri $url -UseBasicParsing -OutFile "$stored.part"
            $file = "$stored.part"
        } else {
            throw "Missing $filename in Gradle cache. Run Studio.cmd -Mode Build -Fetch to download pinned dependencies."
        }
    }
    $actual = Get-StudioDigest ([IO.File]::OpenRead($file))
    if ($actual -ne $digest) {
        throw "Unexpected SHA-256 for $file"
    }
    if ($file -eq "$stored.part") {
        Move-Item -LiteralPath $file -Destination $stored
        $file = $stored
    }
    # An open Studio JVM holds the dependency jars. Reuse identical files during tests.
    $existing = if (Test-Path -LiteralPath $target) { Get-StudioDigest ([IO.File]::OpenRead($target)) }
    if ($extension -eq 'aar') {
        $zip = [IO.Compression.ZipFile]::OpenRead($file)
        try {
            $entry = $zip.GetEntry('classes.jar')
            if ($existing -ne (Get-StudioDigest ($entry.Open()))) {
                [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $target, $true)
            }
        }
        finally { $zip.Dispose() }
    } elseif ($existing -ne $digest) {
        Copy-Item -LiteralPath $file -Destination $target -Force
    }
}

function Invoke-StudioJava {
    # Windows PowerShell drops empty positional arguments to native programs.
    [string[]]$nativeArgs = foreach ($arg in $args) {
        if ([string]::IsNullOrEmpty($arg) -and $PSVersionTable.PSVersion.Major -lt 7) { '""' }
        else { [string]$arg }
    }
    & $java '-Dfile.encoding=UTF-8' -cp $classpath @nativeArgs
    if ($LASTEXITCODE -ne 0) { throw "Studio JVM exited with code $LASTEXITCODE" }
}

function Install-StudioSdl {
    $archive = "$build\dependencies\SDL3-3.2.28-win32-x64.zip"
    $library = "$build\SDL3.dll"
    $digest = '55F17C87B32E07EF46365D604131C063014E4E47CE58DA9EC061720DDFB90D82'
    if ((Test-Path -LiteralPath $library) -and (Get-StudioDigest ([IO.File]::OpenRead($library))) -eq $digest) { return }
    if (!(Test-Path -LiteralPath $archive) -and $Fetch) {
        $url = 'https://github.com/libsdl-org/SDL/releases/download/release-3.2.28/SDL3-3.2.28-win32-x64.zip'
        Invoke-WebRequest -Uri $url -UseBasicParsing -OutFile "$archive.part"
        $archive += '.part'
    }
    if (!(Test-Path -LiteralPath $archive)) {
        $message = 'Missing SDL3. Use Studio.cmd -Mode Build -Fetch to install the pinned Windows x64 gamepad library.'
        if ($Mode -eq 'Desktop' -and !(Test-Path -LiteralPath $library)) { Write-Warning $message; return }
        throw $message
    }
    if ((Get-StudioDigest ([IO.File]::OpenRead($archive))) -ne 'FB620C8A98F66AC46A9C9A4EA486C53EAE82C5BBE1625CF55E87FD96E7A00D04') {
        throw "Unexpected SHA-256 for $archive"
    }
    if ($archive.EndsWith('.part')) {
        $destination = $archive.Substring(0, $archive.Length - 5)
        Move-Item -LiteralPath $archive -Destination $destination
        $archive = $destination
    }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = [IO.Compression.ZipFile]::OpenRead($archive)
    try {
        [IO.Compression.ZipFileExtensions]::ExtractToFile($zip.GetEntry('SDL3.dll'), $library, $true)
        [IO.Compression.ZipFileExtensions]::ExtractToFile($zip.GetEntry('LICENSE.txt'), "$build\SDL3-LICENSE.txt", $true)
    } finally { $zip.Dispose() }
}

function Test-StudioBuild($target, $inputs) {
    if ($Mode -eq 'Build' -or $Fetch -or !(Test-Path -LiteralPath $target)) { return $false }
    $stamp = (Get-Item -LiteralPath $target).LastWriteTimeUtc
    foreach ($inputFile in $inputs) {
        if ((Get-Item -LiteralPath $inputFile).LastWriteTimeUtc -gt $stamp) { return $false }
    }
    return $true
}

function Build-StudioRuntime {
    $sources = @(Get-ChildItem -LiteralPath "$PSScriptRoot\runtime\src" -Filter '*.java' -File -Recurse | ForEach-Object FullName)
    $contacts = "$PSScriptRoot\assets\fields\biobuzz_2026_2027\collision\drive.json"
    $stamp = "$build\runtime.ok"
    $complete = $true
    foreach ($artifact in 'classes\com\qualcomm\robotcore\eventloop\opmode\OpModeInternal.class', 'lib\RobotCore.jar', 'lib\Hardware.jar', 'lib\gson.jar', 'lib\asm.jar',
                           'classes\studio\Main.class', 'classes\studio\hardware\drive.json', 'classes\com\qualcomm\robotcore\eventloop\opmode\OpMode.class') {
        if (!(Test-Path -LiteralPath "$build\$artifact")) { $complete = $false }
    }
    $current = $complete -and (Test-StudioBuild $stamp ($sources + @($contacts, "$PSScriptRoot\tools\SdkAdapter.java", "$PSScriptRoot\studio.ps1")))
    if ($current -and !$GuiStartup) { return }
    if (!$current -and $Mode -eq 'Desktop') { Write-Host 'Building the Java runtime and FTC SDK adapters...' }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    foreach ($dir in 'dependencies', 'lib', 'classes', 'tools') {
        [IO.Directory]::CreateDirectory("$build\$dir") | Out-Null
    }
    Install-StudioDependency 'org.firstinspires.ftc' RobotCore '12.0.0' aar '9962D23F3C17DE03F93AE7509DDAB7A92FDCCD9ACDCF9D7BF9D3DE0B5F0EE3EB'
    Install-StudioDependency 'org.firstinspires.ftc' Hardware '12.0.0' aar 'AAC18059BB25BCD839C2ECD58B1CD3A320A9DEEC7515AB1182FC0B02B9B19613'
    Install-StudioDependency 'com.google.code.gson' gson '2.11.0' jar '57928D6E5A6EDEB2ABD3770A8F95BA44DCE45F3B23B7A9DC2B309C581552A78B'
    Install-StudioDependency 'org.ow2.asm' asm '9.8' jar '876EAB6A83DAECAD5CA67EB9FCABB063C97B5AEB8CF1FCA7A989ECDE17522051'

    if ($current) { return }
    Write-StudioStage 'Building FTC SDK adapters and runtime...'
    & $javac --release 17 -encoding UTF-8 -cp "$build\lib\asm.jar" -d "$build\tools" tools\SdkAdapter.java
    if ($LASTEXITCODE -ne 0) { throw 'SDK adapter compilation failed. Check the JDK version.' }
    & $java -cp "$build\tools;$build\lib\asm.jar" SdkAdapter "$build\lib\RobotCore.jar" "$build\classes"
    if ($LASTEXITCODE -ne 0) { throw 'SDK adaptation failed.' }
    & $javac --release 17 -encoding UTF-8 -cp $classpath -d "$build\classes" $sources
    if ($LASTEXITCODE -ne 0) { throw 'Runtime compilation failed.' }
    Copy-Item -LiteralPath $contacts -Destination "$build\classes\studio\hardware\drive.json" -Force
    Set-Content -LiteralPath $stamp -Value 'FTC SDK 12.0.0' -Encoding ASCII
}

Write-StudioStage 'Loading hardware configuration...'
if ($Mode -in 'Test','InputTest') {
    if (!$Project) { $Project = Join-Path $PSScriptRoot 'runtime\fixtures\lifecycle' }
    $Config = Join-Path $PSScriptRoot 'runtime\test\motion.json'
} elseif (!$Project -and $Mode -eq 'Desktop') {
    if (!('Studio.WorkspaceHistory' -as [type])) { Add-Type -Path "$PSScriptRoot\desktop\WorkspaceHistory.cs" }
    $Project = [Studio.WorkspaceHistory]::new($PSScriptRoot).Restore()
}
if ($Project) { $Project = (Resolve-Path -LiteralPath $Project).Path }
if ($Config) { $Config = (Resolve-Path -LiteralPath $Config).Path }
if ($Mode -eq 'Replay' -and (!$Replay -or !$Project -or !$Config)) { throw 'Specify -Replay, -Project and -Config.' }
if ($Mode -in 'Desktop','Test','InputTest') { $InputConfig = (Resolve-Path -LiteralPath $InputConfig).Path }
if ($Mode -eq 'Replay') { $Replay = (Resolve-Path -LiteralPath $Replay).Path }
$build = Join-Path $PSScriptRoot '.build'
$cache = $env:GRADLE_USER_HOME
if (!$cache) { $cache = Join-Path $env:USERPROFILE '.gradle' }
$cache = Join-Path $cache 'caches\modules-2\files-2.1'
Write-StudioStage 'Checking JDK and Android SDK...'
$jdkRoot = Resolve-StudioJdk
$java = "$jdkRoot\bin\java.exe"
$javac = "$jdkRoot\bin\javac.exe"
$androidJar = Resolve-StudioAndroidJar
$classpath = "$build\classes;$build\lib\*;$androidJar"

Push-Location -LiteralPath $PSScriptRoot
try {
    [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
    $OutputEncoding = [Console]::OutputEncoding
    Write-StudioStage 'Preparing FTC runtime...'
    Build-StudioRuntime
    # Optional, pinned desktop classpath for projects importing Pedro 3.0.2.
    # Use the exact artifacts already resolved by the robot project.
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    foreach ($dep in @(
        @{Name='core'; Kind='jar'; Hash='6920F9BAB25B72FA0347C9D6D452D33784DED36849F3D34CE095C5C1421AD06E'},
        @{Name='revhub'; Kind='aar'; Hash='E1C00EB5AA2E767B7045811070045E06AC14363475BCDB09E0AD1CEE24CE723E'}
    )) {
        $filename = "$($dep.Name)-3.0.2.$($dep.Kind)"
        $cached = Get-ChildItem -LiteralPath "$cache\com.pedropathing\$($dep.Name)\3.0.2" -File -Recurse -Filter $filename -ErrorAction SilentlyContinue
        if ($cached -or (Test-Path -LiteralPath "$build\dependencies\$filename")) {
            Install-StudioDependency 'com.pedropathing' $dep.Name '3.0.2' $dep.Kind $dep.Hash
        } else {
            [Console]::Error.WriteLine("Pedro unavailable: put $filename in .build/dependencies or resolve the robot Gradle dependencies.")
        }
    }
    Write-StudioStage 'Checking SDL3 input support...'
    if ($Mode -in 'Desktop','Build','Test','InputTest') { Install-StudioSdl }
    if ($Mode -eq 'Build') {
        Write-StudioStage 'Building PhysicsHost and Physics Playground...'
        & dotnet build PhysicsHost -c Release -p:RestoreLockedMode=true
        if ($LASTEXITCODE -ne 0) { throw 'PhysicsHost build failed.' }
        & "$PSScriptRoot\desktop\build.ps1" -Playground
    }
    if ($Mode -in 'Desktop','Build') {
        Write-StudioStage 'Preparing Studio desktop...'
        $desktopPath = & "$PSScriptRoot\desktop\build.ps1" -Incremental:($Mode -ne 'Build' -and !$Fetch)
    }
    switch ($Mode) {
        'Build' { Write-Host 'Studio build complete.' }
        'Desktop' {
            if ($GuiStartup) {
                $values = @($desktopPath, $java, $classpath, $Project, $Config, $InputConfig)
                [Console]::WriteLine('DESKTOP ' + (ConvertTo-Json -InputObject $values -Compress))
                return
            }
            $params = @($java, $classpath, $Project, $Config, $InputConfig) | ForEach-Object { '"' + $_ + '"' }
            Start-Process -FilePath $desktopPath -WorkingDirectory $PSScriptRoot -ArgumentList $params
        }
        'List'   { Invoke-StudioJava studio.Main list $Project $Config }
        'Serve'  { Invoke-StudioJava studio.Main serve $Project $Config }
        'Replay' { Invoke-StudioJava studio.Main replay $Project $Config $Replay }
        { $_ -in 'Test','InputTest' } {
            $tests = (Get-ChildItem -LiteralPath "$PSScriptRoot\runtime\test" -Filter '*.java' -File -Recurse).FullName
            & $javac --release 17 -encoding UTF-8 -cp $classpath -d "$build\tests" $tests
            if ($LASTEXITCODE -ne 0) { throw 'Test compilation failed.' }
            $classpath += ";$build\tests"
            & "$PSScriptRoot\desktop\build.ps1" -InputTest
            & "$build\InputTest.exe" $InputConfig "$build\input-check"
            if ($LASTEXITCODE -ne 0) { throw 'Gamepad input tests failed.' }
            Invoke-StudioJava studio.GamepadTest $Config "$build\input-check\frames.jsonl"
            if ($Mode -eq 'InputTest') { break }
            # Dedicated regression inputs. Never load personal profiles for tests.
            $Config = Join-Path $PSScriptRoot 'runtime\test\motion.json'
            Invoke-StudioJava studio.LinearTest $Config
            Invoke-StudioJava studio.P2Audit $Config
            Invoke-StudioJava studio.hardware.RegistryTest
            Invoke-StudioJava studio.hardware.LookupTest $Config
            Invoke-StudioJava studio.hardware.HardwareTest $Config
            Invoke-StudioJava studio.hardware.PinpointTest
            Invoke-StudioJava studio.hardware.MotionTest $Config
            Invoke-StudioJava studio.hardware.CollisionTest
            Invoke-StudioJava studio.hardware.CustomCollisionTest
            Invoke-StudioJava studio.ConfigureRobotTest $Config
            Invoke-StudioJava studio.SensorTest $Config
            Invoke-StudioJava studio.RuntimeTest $Project $Config
            & "$PSScriptRoot\desktop\build.ps1" -Test
            $Project = Join-Path $PSScriptRoot 'runtime\fixtures\lifecycle'
            $isolated = Join-Path $build ('language-' + [Guid]::NewGuid().ToString('N'))
            [IO.Directory]::CreateDirectory($isolated) | Out-Null
            Copy-Item -LiteralPath $InputConfig -Destination "$isolated\input.json"
            $setting = Join-Path $isolated 'ui-language.txt'
            foreach ($case in 'zh-CN keep zh-TW','zh-CN switch zh-HK','en-US switch zh-TW','zh-CN keep en-US','zh-CN keep zh-Hant') {
                $parts = $case.Split(' ')
                & "$build\StudioSmoke.exe" $java $classpath $Project $Config "$isolated\input.json" --language $setting @parts
                if ($LASTEXITCODE -ne 0) { throw "Language restart failed: $case" }
            }
            if ([IO.File]::ReadAllText($setting) -ne 'zh-CN') { throw 'Chinese preference was not saved' }
            $oldSetting = Join-Path $isolated 'old-language.txt'
            [IO.File]::WriteAllText($oldSetting, 'zh-TW')
            & "$build\StudioSmoke.exe" $java $classpath $Project $Config "$isolated\input.json" --language $oldSetting zh-CN keep zh-TW
            if ($LASTEXITCODE -ne 0) { throw 'Legacy language fallback failed' }
            Write-Host "Language screenshots: $isolated"
            & "$build\StudioSmoke.exe" $java $classpath $Project $Config $InputConfig
            if ($LASTEXITCODE -ne 0) { throw 'WPF smoke test failed.' }
            Invoke-StudioJava studio.XmlTest "$build\desktop-check\p1.xml"
            Invoke-StudioJava studio.Main replay $Project $Config "$build\desktop-check\last.jsonl" | Out-Null
            Invoke-StudioJava studio.Main replay $Project $Config "$build\desktop-check\collisions.jsonl" | Out-Null
            Write-Host 'PASS custom initial geometry and live switches replayed with matching hardware and telemetry'
            Write-Host 'PASS WPF recording replayed with matching hardware and telemetry'
        }
    }
} finally {
    Pop-Location
}
