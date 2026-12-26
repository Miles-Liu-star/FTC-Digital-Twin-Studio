param([switch]$Test, [switch]$InputTest, [string]$DesktopName = 'Studio.exe')
$ErrorActionPreference = 'Stop'
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$output = Join-Path (Split-Path -Parent $PSScriptRoot) '.build'
New-Item -ItemType Directory -Force -Path $output | Out-Null
$compiler = Join-Path $framework 'csc.exe'
if (!(Test-Path -LiteralPath $compiler)) { throw 'The Windows .NET Framework compiler is required.' }
$files = @(Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.cs' -File | ForEach-Object FullName)
if ($InputTest) {
    $files += @(Get-ChildItem -LiteralPath "$PSScriptRoot\test" -Filter '*.cs' -File |
        Where-Object Name -ne 'Smoke.cs' | ForEach-Object FullName)
    $target = @('/target:exe', '/main:Studio.InputTest', "/out:$output\InputTest.exe")
} elseif ($Test) {
    $files += "$PSScriptRoot\test\Smoke.cs"
    $target = @('/target:exe', '/main:Studio.Smoke', "/out:$output\StudioSmoke.exe")
} else {
    $target = @('/target:winexe', "/out:$output\$DesktopName")
}
& $compiler /nologo @target /platform:x64 /optimize+ /codepage:65001 /langversion:5 /warnaserror+ `
    "/resource:$PSScriptRoot\Main.xaml,Main.xaml" `
    "/lib:$framework\WPF" /reference:WindowsBase.dll,PresentationCore.dll,PresentationFramework.dll `
    /reference:System.Xaml.dll,System.Windows.Forms.dll,System.Web.Extensions.dll $files
if ($LASTEXITCODE -ne 0) { throw 'Studio desktop compilation failed.' }
