param(
    [ValidateSet('Desktop', 'Build', 'List', 'Serve', 'Replay', 'Test')]
    [string]$Mode = 'Desktop',
    [string]$Project = $env:FTC_PROJECT,
    [string]$Config = "$PSScriptRoot\config\biobuzz.json",
    [string]$Replay = "$PSScriptRoot\examples\go.jsonl",
    [string]$Jdk = $env:JAVA_HOME,
    [string]$AndroidSdk = $env:ANDROID_HOME,
    [switch]$Fetch
)
$ErrorActionPreference = 'Stop'

function Resolve-StudioJdk {
    $compiler = Get-Command javac.exe -ErrorAction SilentlyContinue
    $roots = @($Jdk, "$env:ProgramFiles\Android\Android Studio\jbr", 'D:\AndroidStudio\jbr')
    if ($compiler) { $roots += Split-Path -Parent (Split-Path -Parent $compiler.Source) }
    foreach ($root in $roots) {
        if ($root -and (Test-Path -LiteralPath "$root\bin\javac.exe")) {
            return (Resolve-Path -LiteralPath $root).Path
        }
    }
    throw 'JDK 17+ required. Use -Jdk with the JDK root or the Android Studio jbr directory.'
}

function Resolve-StudioAndroidJar {
    $roots = @($AndroidSdk, $env:ANDROID_SDK_ROOT)
    $local = Join-Path $Project 'local.properties'
    if (Test-Path -LiteralPath $local -PathType Leaf) {
        foreach ($line in Get-Content -LiteralPath $local) {
            if ($line -match '^sdk\.dir=(.+)$') { $roots += $Matches[1].Replace('\:', ':').Replace('\\', '\') }
        }
    }
    $roots += @("$env:LOCALAPPDATA\Android\Sdk", 'D:\AndroidStudio-SDK')
    foreach ($root in $roots) {
        if (!$root -or !(Test-Path -LiteralPath "$root\platforms")) { continue }
        $platform = Get-ChildItem -LiteralPath "$root\platforms" -Directory |
            Where-Object { $_.Name -match '^android-(3[4-9]|[4-9]\d)(\.\d+)?$' } |
            Sort-Object Name | Where-Object { Test-Path -LiteralPath "$($_.FullName)\android.jar" } |
            Select-Object -First 1
        if ($platform) { return (Join-Path $platform.FullName 'android.jar') }
    }
    throw 'Install Android SDK Platform 34 or newer and set ANDROID_HOME or -AndroidSdk.'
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
    & $java '-Dfile.encoding=UTF-8' -cp $classpath @args
    if ($LASTEXITCODE -ne 0) { throw "Studio JVM exited with code $LASTEXITCODE" }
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
    $sources = @(Get-ChildItem runtime\src -Filter '*.java' -File -Recurse | ForEach-Object FullName)
    $stamp = "$build\runtime.ok"
    $complete = $true
    foreach ($artifact in 'lib\RobotCore.jar', 'lib\Hardware.jar', 'lib\gson.jar', 'lib\asm.jar',
                           'classes\studio\Main.class', 'classes\com\qualcomm\robotcore\eventloop\opmode\OpMode.class') {
        if (!(Test-Path -LiteralPath "$build\$artifact")) { $complete = $false }
    }
    if ($complete -and (Test-StudioBuild $stamp ($sources + @('tools\SdkAdapter.java', 'studio.ps1')))) { return }
    if ($Mode -eq 'Desktop') { Write-Host 'Building the Java runtime and FTC SDK adapters...' }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    foreach ($dir in 'dependencies', 'lib', 'classes', 'tools') {
        New-Item -ItemType Directory -Force -Path "$build\$dir" | Out-Null
    }
    Install-StudioDependency 'org.firstinspires.ftc' RobotCore '12.0.0' aar '9962D23F3C17DE03F93AE7509DDAB7A92FDCCD9ACDCF9D7BF9D3DE0B5F0EE3EB'
    Install-StudioDependency 'org.firstinspires.ftc' Hardware '12.0.0' aar 'AAC18059BB25BCD839C2ECD58B1CD3A320A9DEEC7515AB1182FC0B02B9B19613'
    Install-StudioDependency 'com.google.code.gson' gson '2.11.0' jar '57928D6E5A6EDEB2ABD3770A8F95BA44DCE45F3B23B7A9DC2B309C581552A78B'
    Install-StudioDependency 'org.ow2.asm' asm '9.8' jar '876EAB6A83DAECAD5CA67EB9FCABB063C97B5AEB8CF1FCA7A989ECDE17522051'

    & $javac --release 17 -encoding UTF-8 -cp "$build\lib\asm.jar" -d "$build\tools" tools\SdkAdapter.java
    if ($LASTEXITCODE -ne 0) { throw 'SDK adapter compilation failed. Check the JDK version.' }
    & $java -cp "$build\tools;$build\lib\asm.jar" SdkAdapter "$build\lib\RobotCore.jar" "$build\classes"
    if ($LASTEXITCODE -ne 0) { throw 'SDK adaptation failed.' }
    & $javac --release 17 -encoding UTF-8 -cp $classpath -d "$build\classes" $sources
    if ($LASTEXITCODE -ne 0) { throw 'Runtime compilation failed.' }
    Set-Content -LiteralPath $stamp -Value 'FTC SDK 12.0.0' -Encoding ASCII
}

if (!$Project) {
    $Project = "$PSScriptRoot\..\..\java\FTC\25787-guangzhou1\1BIOBUZZ_25787-master"
    if (!(Test-Path -LiteralPath $Project)) { $Project = "$PSScriptRoot\examples\bench" }
}
$Project = (Resolve-Path -LiteralPath $Project).Path
$Config = (Resolve-Path -LiteralPath $Config).Path
if ($Mode -eq 'Replay') { $Replay = (Resolve-Path -LiteralPath $Replay).Path }
$build = Join-Path $PSScriptRoot '.build'
$cache = $env:GRADLE_USER_HOME
if (!$cache) { $cache = Join-Path $env:USERPROFILE '.gradle' }
$cache = Join-Path $cache 'caches\modules-2\files-2.1'
$jdkRoot = Resolve-StudioJdk
$java = "$jdkRoot\bin\java.exe"
$javac = "$jdkRoot\bin\javac.exe"
$androidJar = Resolve-StudioAndroidJar
$classpath = "$build\classes;$build\lib\*;$androidJar"

Push-Location -LiteralPath $PSScriptRoot
try {
    [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
    $OutputEncoding = [Console]::OutputEncoding
    Build-StudioRuntime
    if ($Mode -in 'Desktop','Build') {
        $uiSources = (Get-ChildItem desktop -File).FullName
        if (!(Test-StudioBuild "$build\Studio.exe" $uiSources)) { & "$PSScriptRoot\desktop\build.ps1" }
    }
    switch ($Mode) {
        'Build' { Write-Host "Built $build\Studio.exe" }
        'Desktop' {
            $params = @($java, $classpath, $Project, $Config) | ForEach-Object { '"' + $_ + '"' }
            Start-Process -FilePath "$build\Studio.exe" -WorkingDirectory $PSScriptRoot -ArgumentList $params
        }
        'List'   { Invoke-StudioJava studio.Main list $Project $Config }
        'Serve'  { Invoke-StudioJava studio.Main serve $Project $Config }
        'Replay' { Invoke-StudioJava studio.Main replay $Project $Config $Replay }
        'Test' {
            $tests = (Get-ChildItem runtime\test -Filter '*.java' -File -Recurse).FullName
            & $javac --release 17 -encoding UTF-8 -cp $classpath -d "$build\tests" $tests
            if ($LASTEXITCODE -ne 0) { throw 'Test compilation failed.' }
            $classpath += ";$build\tests"
            Invoke-StudioJava studio.hardware.HardwareTest $Config
            Invoke-StudioJava studio.RuntimeTest $Project $Config
            & "$PSScriptRoot\desktop\build.ps1" -Test
            & "$build\StudioSmoke.exe" $java $classpath $Project $Config
            if ($LASTEXITCODE -ne 0) { throw 'WPF smoke test failed.' }
            Invoke-StudioJava studio.Main replay $Project $Config "$build\desktop-check\last.jsonl" | Out-Null
            Write-Host 'PASS WPF recording replayed with matching hardware and telemetry'
        }
    }
} finally {
    Pop-Location
}
