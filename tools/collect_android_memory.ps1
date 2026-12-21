# adb-memory-collector.ps1
# Usage: .\collect_android_memory.ps1 -Package "de.launcher21.launcher21" -IntervalSeconds 300 -DurationMinutes 60 -DumpHeap
param(
	[Parameter(Mandatory=$true)]
	[string]$Package,

	[int]$IntervalSeconds = 300,
	[int]$DurationMinutes = 60,
	[switch]$DumpHeap
)

$endTime = (Get-Date).AddMinutes($DurationMinutes)
$iteration = 0

function Get-PidForPackage($package) {
	$pid = & adb shell pidof $package 2>$null
	if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrEmpty($pid)) { return $null }
	return $pid.Trim()
}

Write-Host "Collecting memory info for package: $Package"
Write-Host "Interval: $IntervalSeconds s, Duration: $DurationMinutes min, DumpHeap: $DumpHeap"

# Ensure adb available
$adbPath = (Get-Command adb -ErrorAction SilentlyContinue).Path
if (-not $adbPath) { Write-Error "adb not found in PATH."; exit 1 }

# Create output folder
$outDir = "adb_memory_$(Get-Date -Format 'yyyyMMdd_HHmmss')"
New-Item -ItemType Directory -Path $outDir | Out-Null

# Start logcat in background
$logFile = Join-Path $outDir "logcat_$(Get-Date -Format 'yyyyMMdd_HHmmss').log"
Write-Host "Starting logcat -> $logFile"
Start-Process -FilePath adb -ArgumentList "logcat -v time" -RedirectStandardOutput $logFile -NoNewWindow

while ((Get-Date) -lt $endTime) {
	$iteration++
	$ts = Get-Date -Format 'yyyyMMdd_HHmmss'
	Write-Host "Iteration $iteration @ $ts"

	$pid = Get-PidForPackage $Package
	if ($null -eq $pid) {
		Write-Warning "Package not running (pid not found). Skipping meminfo/dump for this iteration."; Start-Sleep -Seconds $IntervalSeconds; continue
	}

	# meminfo
	$meminfoFile = Join-Path $outDir "meminfo_${ts}_pid${pid}.txt"
	& adb shell dumpsys meminfo $pid > $meminfoFile

	# optional small memory snapshot via dumpsys meminfo <package>
	$meminfoFile2 = Join-Path $outDir "meminfo_${ts}_${Package}.txt"
	& adb shell dumpsys meminfo $Package > $meminfoFile2

	if ($DumpHeap) {
		$remote = "/sdcard/heap_${ts}_pid${pid}.hprof"
		Write-Host "Triggering heap dump to $remote"
		& adb shell am dumpheap $pid $remote
		# pull the heapfile (may be large)
		$local = Join-Path $outDir "heap_${ts}_pid${pid}.hprof"
		& adb pull $remote $local
		# optional local conversion if hprof-conv available
		$hconv = (Get-Command hprof-conv -ErrorAction SilentlyContinue).Path
		if ($hconv) {
			$converted = "$local-converted.hprof"
			& hprof-conv $local $converted
		}
	}

	Start-Sleep -Seconds $IntervalSeconds
}

Write-Host "Done. Collected data in $outDir"

# Note: The logcat process is left running; user can stop manually via: adb kill-server or find the process and stop it.
