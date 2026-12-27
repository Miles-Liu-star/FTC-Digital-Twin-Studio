# Run separately from the runtime tests. Never touch the original assets, user shortcuts or running builds.
$ErrorActionPreference = 'Stop'
$root = (Get-Item -LiteralPath "$PSScriptRoot\..\..").FullName
$sample = ([char]0x4E2D).ToString() + [char]0x6587 + ' & [Studio] ' + [guid]::NewGuid().ToString('N').Substring(0,8)
$work = [IO.Directory]::CreateDirectory((Join-Path $root ".build\$sample")).FullName
Copy-Item -LiteralPath "$root\desktop" -Destination $work -Recurse
Copy-Item -LiteralPath "$root\studio.ps1" -Destination $work
$script = Join-Path $work 'desktop\build.ps1'
$launcher = Join-Path $work 'FTC Digital Twin Studio.exe'
$ico = Join-Path $work 'desktop\assets\Studio.ico'

Add-Type -TypeDefinition @'
using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
public static class StudioIconTest {
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode)]
    static extern IntPtr LoadLibraryEx(string path, IntPtr file, int flags);
    [DllImport("kernel32.dll")] static extern bool FreeLibrary(IntPtr module);
    [DllImport("kernel32.dll")] static extern IntPtr FindResource(IntPtr module, int id, int type);
    [DllImport("kernel32.dll")] static extern int SizeofResource(IntPtr module, IntPtr resource);
    [DllImport("kernel32.dll")] static extern IntPtr LoadResource(IntPtr module, IntPtr resource);
    [DllImport("kernel32.dll")] static extern IntPtr LockResource(IntPtr resource);
    static byte[] Read(IntPtr module, int id, int type) {
        var item = FindResource(module,id,type);
        if (item == IntPtr.Zero) throw new Exception("Missing native icon resource " + id);
        var bytes = new byte[SizeofResource(module,item)];
        Marshal.Copy(LockResource(LoadResource(module,item)),bytes,0,bytes.Length);
        return bytes;
    }
    public static void Verify(string exe, string source) {
        var icon = File.ReadAllBytes(source);
        var module = LoadLibraryEx(exe,IntPtr.Zero,2);
        try {
            var group = Read(module,32512,14);
            int count = BitConverter.ToUInt16(icon,4);
            if (count == 0 || count != BitConverter.ToUInt16(group,4)) throw new Exception("Wrong icon count");
            for (int i=0; i<count; i++) {
                var frame = Read(module,BitConverter.ToUInt16(group,6+14*i+12),3);
                int offset = BitConverter.ToInt32(icon,6+16*i+12);
                int length = BitConverter.ToInt32(icon,6+16*i+8);
                if (!frame.SequenceEqual(icon.Skip(offset).Take(length))) throw new Exception("Icon mismatch " + i);
            }
            Console.WriteLine("PASS {0} native ICO: {1} identical frames",Path.GetFileName(exe),count);
        } finally { FreeLibrary(module); }
    }
}
'@
$desktop = & $script -Incremental
function Get-BuildTimes {
    return ([IO.File]::GetLastWriteTimeUtc($launcher).Ticks, [IO.File]::GetLastWriteTimeUtc($desktop).Ticks)
}
function Confirm-Rebuild([string]$file, [bool]$gui, [bool]$main) {
    $before = Get-BuildTimes
    if ($file) { [IO.File]::SetLastWriteTimeUtc((Join-Path $work $file), [DateTime]::UtcNow.AddSeconds(1)) }
    $next = & $script -Incremental
    $after = Get-BuildTimes
    if ($next -ne $desktop -or ($before[0] -ne $after[0]) -ne $gui -or ($before[1] -ne $after[1]) -ne $main) {
        throw "Wrong incremental build for '$file'"
    }
    Write-Host "PASS incremental '$file' launcher=$gui desktop=$main"
}
Confirm-Rebuild '' $false $false
Confirm-Rebuild 'desktop\assets\Studio.ico' $true $true
Confirm-Rebuild 'desktop\assets\Studio.png' $true $true
Confirm-Rebuild 'desktop\Main.xaml' $false $true
Confirm-Rebuild 'desktop\ConfigureRobot.xaml' $false $true
Confirm-Rebuild 'desktop\launcher\Launcher.cs' $true $false
Confirm-Rebuild 'desktop\test\Smoke.cs' $false $false
$lock = [IO.File]::OpenRead($desktop)
try { $variant = & $script } finally { $lock.Dispose() }
if ([IO.Path]::GetFileName($variant) -ne 'Studio-1.exe') { throw 'Locked desktop slot was not skipped' }
foreach ($exe in $launcher,$desktop,$variant) {
    $version = [Diagnostics.FileVersionInfo]::GetVersionInfo($exe)
    if ($version.ProductName -ne 'FTC Digital Twin Studio' -or $version.FileDescription -ne $version.ProductName) {
        throw "Missing product metadata on $exe"
    }
    [StudioIconTest]::Verify($exe, $ico)
}
Write-Host "PASS isolated branding build in $work"
