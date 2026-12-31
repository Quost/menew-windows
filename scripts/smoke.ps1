<#
.SYNOPSIS
  Smoke test of a published Menew.exe (CI): it starts and stays up, and a second launch hands over to it and exits.

.DESCRIPTION
  Menew is a tray app without a window at start, so "stays up" is all that can be checked without a desktop session.
  The second launch exercises the single-instance hand-over of Program.cs (redirect on a worker thread, pumping
  wait on the main one): it must exit with code 0 on its own, leaving exactly one Menew running.

.EXAMPLE
  ./scripts/smoke.ps1 -Exe artifacts/publish/win-x64/Menew.exe
#>
param(
    [Parameter(Mandatory)] [string] $Exe
)

$ErrorActionPreference = 'Stop'
$Exe = (Resolve-Path $Exe).Path
$name = [IO.Path]::GetFileNameWithoutExtension($Exe)

function Stop-Menew {
    Get-Process -Name $name -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
}

$first = Start-Process -FilePath $Exe -PassThru
# keep a handle so ExitCode stays readable after the process is gone
$null = $first.Handle
Start-Sleep -Seconds 8
if ($first.HasExited) { throw "Menew exited at start with code $($first.ExitCode)" }

try {
    $second = Start-Process -FilePath $Exe -PassThru
    $null = $second.Handle
    if (-not $second.WaitForExit(30000)) {
        throw 'the second launch of Menew did not exit within 30 s (single-instance hand-over hung)'
    }
    if ($second.ExitCode -ne 0) { throw "the second launch of Menew exited with code $($second.ExitCode) (hand-over failed)" }
    Start-Sleep -Seconds 2
    $running = @(Get-Process -Name $name -ErrorAction SilentlyContinue)
    if ($first.HasExited) { throw "the first Menew exited after the second launch, with code $($first.ExitCode)" }
    if ($running.Count -ne 1) { throw "expected 1 Menew process after the second launch, found $($running.Count)" }
    Write-Host 'Menew started, and a second launch handed over to it and exited (1 process left).'
}
finally {
    Stop-Menew
}

$dir = Split-Path $Exe
Get-ChildItem $dir | Measure-Object -Property Length -Sum | ForEach-Object { 'publish size: {0:N1} MB' -f ($_.Sum / 1MB) }
