[CmdletBinding()]
param([switch]$Remove)
$ErrorActionPreference = 'Stop'
if (!('Studio.ShellIdentity' -as [type])) {
    Add-Type -LiteralPath (Join-Path $PSScriptRoot 'desktop\ShellIdentity.cs')
}
$name = [Studio.ShellIdentity]::Name
$launcher = Join-Path $PSScriptRoot "$name.exe"
if (!$Remove -and ![IO.File]::Exists($launcher)) { throw 'Run Studio.cmd -Mode Build first.' }

function Set-StudioShortcut([string]$folder) {
    if (!$folder) { throw 'Windows did not return a current-user shortcut folder.' }
    $path = Join-Path $folder "$name.lnk"
    if ($Remove -and ![IO.File]::Exists($path)) { return }
    $link = $shell.CreateShortcut($path)
    try {
        if ([IO.File]::Exists($path) -and $link.TargetPath -ne $launcher) {
            Write-Warning "Skipped a shortcut to another location: $path"
            return
        }
        if (!$Remove) {
            $link.TargetPath = $launcher
            $link.WorkingDirectory = $PSScriptRoot
            $link.Arguments = ''
            $link.IconLocation = "$launcher,0"
            $link.Description = $name
            $link.Save()
        }
    } finally { [void][Runtime.InteropServices.Marshal]::ReleaseComObject($link) }
    if ($Remove) {
        Remove-Item -LiteralPath $path
        Write-Host "Removed $path"
    } else {
        [Studio.ShellIdentity]::StampShortcut($path)
        Write-Host "Updated $path"
    }
}

$shell = New-Object -ComObject WScript.Shell
try {
    foreach ($location in 'DesktopDirectory','Programs') {
        Set-StudioShortcut ([Environment]::GetFolderPath($location))
    }
} finally { [void][Runtime.InteropServices.Marshal]::ReleaseComObject($shell) }
