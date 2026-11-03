# Watches a running CompactPerf for memory, handle and thread growth, and reports its CPU share.
#   .\scripts\soak.ps1 -Minutes 60                 # watch the running widget for an hour
#   .\scripts\soak.ps1 -Minutes 10 -Exe publish\win-x64\CompactPerf.exe   # start it first if needed
param(
    [int]$Minutes = 10,
    [int]$IntervalSeconds = 30,
    [string]$Exe = ""
)
$ErrorActionPreference = "Continue"
if (-not (Get-Process CompactPerf -ErrorAction SilentlyContinue)) {
    if (-not $Exe) { "CompactPerf is not running; pass -Exe to start it"; exit 1 }
    Start-Process -FilePath $Exe -WorkingDirectory (Split-Path $Exe)
    Start-Sleep -Seconds 5
}
$p = Get-Process CompactPerf | Select-Object -First 1
$rows = New-Object System.Collections.Generic.List[object]
$t0 = Get-Date
$cpu0 = $p.TotalProcessorTime
$end = $t0.AddMinutes($Minutes)
while ((Get-Date) -le $end) {
    $p.Refresh()
    if ($p.HasExited) { "process exited"; break }
    $rows.Add([pscustomobject]@{
        Time         = (Get-Date).ToString('HH:mm:ss')
        WorkingSetMB = [math]::Round($p.WorkingSet64 / 1MB, 1)
        PrivateMB    = [math]::Round($p.PrivateMemorySize64 / 1MB, 1)
        Handles      = $p.HandleCount
        Threads      = $p.Threads.Count
        CpuSec       = [math]::Round($p.TotalProcessorTime.TotalSeconds, 1)
    })
    Start-Sleep -Seconds $IntervalSeconds
}
$rows | Format-Table -AutoSize | Out-String -Width 120
$first = $rows[0]; $last = $rows[$rows.Count - 1]
$elapsed = ((Get-Date) - $t0).TotalSeconds
"over {0:N1} min: private {1} -> {2} MB, working set {3} -> {4} MB, handles {5} -> {6}, threads {7} -> {8}, CPU {9:N2} % of one core" -f `
    ($elapsed / 60), $first.PrivateMB, $last.PrivateMB, $first.WorkingSetMB, $last.WorkingSetMB, $first.Handles, $last.Handles, $first.Threads, $last.Threads, `
    (($p.TotalProcessorTime - $cpu0).TotalSeconds / $elapsed * 100)
