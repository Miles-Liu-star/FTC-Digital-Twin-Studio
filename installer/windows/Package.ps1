[CmdletBinding()]
param([Parameter(Mandatory)][string]$Image, [string]$Iscc, [switch]$AssetsOnly)
$ErrorActionPreference = 'Stop'
$Image = (Resolve-Path -LiteralPath $Image).Path
$root = [IO.Path]::GetFullPath("$PSScriptRoot\..\..")
if (!$AssetsOnly -and !$Iscc) {
    $Iscc = (Get-Command ISCC.exe -ErrorAction SilentlyContinue).Source
    if (!$Iscc) {
        $key = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\Inno Setup 7_is1'
        foreach ($hive in 'HKCU:','HKLM:','HKLM:\Software\WOW6432Node') {
            $path = if ($hive -like '*WOW6432Node') { $hive + $key.Substring(8) } else { "$hive\$key" }
            $location = (Get-ItemProperty -LiteralPath $path -ErrorAction SilentlyContinue).InstallLocation
            if ($location -and (Test-Path -LiteralPath "$location\ISCC.exe")) { $Iscc = "$location\ISCC.exe"; break }
        }
    }
}
if (!$AssetsOnly -and !$Iscc) { throw 'Pass -Iscc with the full path to the Inno Setup 7 compiler (ISCC.exe).' }
$version = (Get-Item -LiteralPath "$Image\FTC Digital Twin Studio.exe").VersionInfo.ProductVersion
if ($version -notmatch '^\d+\.\d+\.\d+$' -or $version -ne (Get-Content -LiteralPath "$Image\app\studio.install" -Raw)) {
    throw 'Invalid or inconsistent image version.'
}
$dir = "$root\.build\release\$version"
[IO.Directory]::CreateDirectory($dir) | Out-Null
if (!$AssetsOnly) {
    & $Iscc --quiet "-dImage=$Image" "-o$dir" "$PSScriptRoot\Studio.iss"
    if ($LASTEXITCODE) { throw "ISCC failed: $LASTEXITCODE" }
}
$setup = Get-Item -LiteralPath "$dir\FTC-Digital-Twin-Studio-Setup.exe"
if ($setup.VersionInfo.FileVersion.Trim() -ne "$version.0") { throw "Unexpected Setup file version: $($setup.VersionInfo.FileVersion)" }
$hash = (Get-FileHash -LiteralPath $setup.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
[IO.File]::WriteAllText($setup.FullName + '.sha256', "$hash  $($setup.Name)" + [Environment]::NewLine, [Text.Encoding]::ASCII)
foreach ($doc in 'INSTALL.md','RELEASE-NOTES.md') {
    $content = [IO.File]::ReadAllText("$PSScriptRoot\$doc").Replace('@VERSION@', $version)
    [IO.File]::WriteAllText("$dir\$doc", $content, [Text.UTF8Encoding]::new($false))
}
Copy-Item -LiteralPath "$PSScriptRoot\THIRD-PARTY.md" -Destination $dir -Force
Write-Host "$($setup.FullName) ($($setup.Length) bytes)"
Write-Host "SHA256 $hash"
