[CmdletBinding()]
param(
    [string]$Jdk = $env:JAVA_HOME, [string]$AndroidSdk = $env:ANDROID_HOME,
    [string]$Iscc, [switch]$Fetch, [switch]$ImageOnly
)
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath("$PSScriptRoot\..\..")
if (!$Jdk -or !(Test-Path -LiteralPath "$Jdk\jmods\jdk.compiler.jmod")) {
    throw 'Pass -Jdk with a Windows x64 JDK 21 or 25 including jmods.'
}
$Jdk = (Resolve-Path -LiteralPath $Jdk).Path
$release = Get-Content -LiteralPath "$Jdk\release" -Raw
if ($release -notmatch 'JAVA_VERSION="(21|25)[."]' -or $release -notmatch 'OS_ARCH="(amd64|x86_64)"' -or $release -notmatch 'OS_NAME="Windows') {
    throw 'Expected JDK 21 or 25 for Windows x64.'
}
$work = Join-Path $root ('.build\win-' + [guid]::NewGuid().ToString('N').Substring(0,8))
$src = "$work\src"
$image = "$work\image"
$lib = "$image\app\lib"
$deps = "$src\.build\dependencies"
$bench = 'examples\bench\src\main\java\example'
Write-Host "Isolated build: $work"
foreach ($dir in $deps,$lib,"$image\config","$src\config","$src\runtime","$src\tools","$src\desktop","$src\$bench","$image\$bench") {
    [IO.Directory]::CreateDirectory($dir) | Out-Null
}
$field = 'assets\fields\biobuzz_2026_2027'
[IO.Directory]::CreateDirectory("$image\$field") | Out-Null
foreach ($folder in 'visual','collision','config') {
    Copy-Item -LiteralPath "$root\$field\$folder" -Destination "$image\$field" -Recurse
}
# Clean source tree. No stale classes, personal profiles or running developer binaries.
Copy-Item -LiteralPath "$root\studio.ps1" -Destination $src
Copy-Item -LiteralPath "$root\tools\SdkAdapter.java" -Destination "$src\tools"
Copy-Item -LiteralPath "$root\runtime\src" -Destination "$src\runtime" -Recurse
Get-ChildItem -LiteralPath "$root\desktop" -File | Where-Object Extension -in '.cs','.ps1','.xaml' | Copy-Item -Destination "$src\desktop"
Copy-Item -LiteralPath "$root\desktop\launcher","$root\desktop\assets" -Destination "$src\desktop" -Recurse
foreach ($target in $src,$image) {
    Copy-Item -LiteralPath "$root\config\default.json","$root\config\input.json" -Destination "$target\config"
    Copy-Item -LiteralPath "$root\$bench\EncoderBench.java" -Destination "$target\$bench"
}
$cache = $env:GRADLE_USER_HOME
if (!$cache) { $cache = "$HOME\.gradle" }
$cache = Join-Path $cache 'caches\modules-2\files-2.1'
foreach ($name in 'RobotCore-12.0.0.aar','Hardware-12.0.0.aar','gson-2.11.0.jar','asm-9.8.jar','SDL3-3.2.28-win32-x64.zip') {
    $path = "$root\.build\dependencies\$name"
    if (Test-Path -LiteralPath $path) { Copy-Item -LiteralPath $path -Destination $deps }
}
function Copy-MavenInput($group,$artifact,$version,$extension) {
    $name = "$artifact-$version.$extension"
    $path = "$root\.build\dependencies\$name"
    if (!(Test-Path -LiteralPath $path)) {
        $path = Get-ChildItem -LiteralPath "$cache\$group\$artifact\$version" -File -Filter $name -Recurse -ErrorAction SilentlyContinue |
            Select-Object -First 1 -ExpandProperty FullName
    }
    if ($path) { Copy-Item -LiteralPath $path -Destination $deps }
    elseif ($Fetch) {
        $url = "https://repo.maven.apache.org/maven2/$($group.Replace('.', '/'))/$artifact/$version/$name"
        Invoke-WebRequest -UseBasicParsing -Uri $url -OutFile "$deps\$name"
    } else { throw "Missing $name. Use -Fetch or supply the file in .build\dependencies." }
}
# studio.ps1 checks the Pedro, SDK, Gson, ASM and SDL hashes.
Copy-MavenInput com.pedropathing core 3.0.2 jar
Copy-MavenInput com.pedropathing revhub 3.0.2 aar
Copy-MavenInput org.firstinspires.ftc RobotServer 12.0.0 aar
$aar = "$deps\RobotServer-12.0.0.aar"
if ((Get-FileHash -LiteralPath $aar).Hash -ne '3DB66B7977C949F134A7C5E1CD62CD2321EE0684EA3DB02D5A4F24B13A60AE26') {
    throw 'Unexpected RobotServer 12.0.0 SHA-256.'
}
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [IO.Compression.ZipFile]::OpenRead($aar)
try {
    [IO.Compression.ZipFileExtensions]::ExtractToFile($zip.GetEntry('assets/java/android.jar'), "$lib\android.jar")
} finally { $zip.Dispose() }
& "$src\studio.ps1" -Mode Build -Project "$src\examples\bench" -Jdk $Jdk -AndroidSdk $AndroidSdk -Fetch:$Fetch
if ($LASTEXITCODE) { throw "Studio build failed: $LASTEXITCODE" }
$launcher = 'FTC Digital Twin Studio.exe'
Copy-Item -LiteralPath "$src\$launcher" -Destination $image
Copy-Item -LiteralPath "$src\.build\Studio.exe","$src\.build\SDL3.dll" -Destination "$image\app"
foreach ($name in 'RobotCore','Hardware','gson','asm','core','revhub') {
    Copy-Item -LiteralPath "$src\.build\lib\$name.jar" -Destination $lib
}
& "$Jdk\bin\jar.exe" --create --file "$lib\studio.jar" -C "$src\.build\classes" .
if ($LASTEXITCODE) { throw 'Could not archive the adapted runtime.' }
Copy-Item -LiteralPath "$PSScriptRoot\licenses" -Destination $image -Recurse
Copy-Item -LiteralPath "$src\.build\SDL3-LICENSE.txt" -Destination "$image\licenses"
Copy-Item -LiteralPath "$PSScriptRoot\THIRD-PARTY.md" -Destination $image
$version = (Get-Item -LiteralPath "$image\$launcher").VersionInfo.ProductVersion
[IO.File]::WriteAllText("$image\app\studio.install", $version)
Write-Host "Linking Java for Studio $version"
$modules = 'java.se,jdk.compiler,jdk.zipfs,jdk.unsupported,jdk.crypto.ec,jdk.charsets,jdk.localedata'
& "$Jdk\bin\jlink.exe" --add-modules $modules --no-header-files --no-man-pages --strip-debug --output "$image\java"
if ($LASTEXITCODE) { throw 'jlink failed.' }
foreach ($name in 'LICENSE','NOTICE','README') {
    if (Test-Path -LiteralPath "$Jdk\$name") { Copy-Item -LiteralPath "$Jdk\$name" -Destination "$image\java" }
}
& "$PSScriptRoot\Test-Image.ps1" -Image $image
Write-Host "Validated image: $image"
if (!$ImageOnly) { & "$PSScriptRoot\Package.ps1" -Image $image -Iscc $Iscc }
