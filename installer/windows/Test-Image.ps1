param([Parameter(Mandatory)][string]$Image)
$ErrorActionPreference = 'Stop'
$Image = (Resolve-Path -LiteralPath $Image).Path
$root = [IO.Path]::GetFullPath("$PSScriptRoot\..\..")
$check = Join-Path $root ('.build\probe-' + [guid]::NewGuid().ToString('N'))
[IO.Directory]::CreateDirectory($check) | Out-Null
$original = @{}
foreach ($key in 'JAVA_HOME','ANDROID_HOME','ANDROID_SDK_ROOT','FTC_STUDIO_ROOT','FTC_STUDIO_LOG_DIR','GRADLE_USER_HOME','Path') {
    $original[$key] = [Environment]::GetEnvironmentVariable($key)
    [Environment]::SetEnvironmentVariable($key, "$check\missing")
}
try {
    $env:Path = "$env:SystemRoot\System32;$env:SystemRoot"
    $env:FTC_STUDIO_LOG_DIR = $check
    $launcher = "$Image\FTC Digital Twin Studio.exe"
    if ((Test-Path "$Image\examples\bench") -or (Test-Path "$Image\config\default.json")) { throw 'Unexpected starter files' }
    $params = "-PrepareOnly -Project ""$root\runtime\fixtures\lifecycle"" -Config ""$root\runtime\test\motion.json"" -InputConfig config\input.json"
    $proc = Start-Process -FilePath $launcher -WorkingDirectory $check -ArgumentList $params -WindowStyle Hidden -PassThru -Wait -RedirectStandardOutput "$check\output.txt" -RedirectStandardError "$check\error.txt"
    $lines = Get-Content -LiteralPath "$check\output.txt" -Encoding UTF8
    if ($proc.ExitCode -or $lines -notcontains 'READY') { throw "Launcher failed. Inspect $check" }
    $p = @{}
    foreach ($line in $lines) { if ($line -match '^(\w+)=(.*)$') { $p[$Matches[1]] = $Matches[2] } }
    if ($p.java -ne "$Image\java\bin\java.exe" -or $p.desktop -ne "$Image\app\Studio.exe" -or !$p.classpath) {
        throw "External runtime or missing launch parameters. Inspect $check"
    }
    foreach ($file in $p.classpath.Split(';')) {
        if (!$file.StartsWith("$Image\app\lib\", [StringComparison]::OrdinalIgnoreCase)) { throw "External classpath: $file" }
    }
    $frames = @(& $p.java '-Dfile.encoding=UTF-8' -cp $p.classpath studio.Main replay $p.project $p.config "$root\runtime\fixtures\lifecycle.jsonl")
    if ($LASTEXITCODE) { throw "Replay failed: $frames" }
    $states = foreach ($line in $frames) {
        $reply = $line | ConvertFrom-Json
        if ($reply.error) { throw $reply.error }
        $reply.state
    }
    if (($states -join ',') -ne 'INIT,RUNNING,RUNNING,RUNNING,STOPPED') { throw "Unexpected replay: $states" }
    Write-Host 'PASS isolated launcher preparation, bundled JVM, TeamCode compilation and external fixture replay'
} finally {
    foreach ($key in $original.Keys) { [Environment]::SetEnvironmentVariable($key, $original[$key]) }
}
