# Runs the tests in .\linux at the same time, each in a container of its own. Needs only Docker.
#   -Programs  The output of build-linux.ps1. Pictures and logs come to its folder "results".
#   -Newer     The same with a higher version, for the update.
param([Parameter(Mandatory)][string]$Programs, [string]$Newer, [string[]]$Tests = @('commands', 'repair', 'desktop', 'package'))
$ErrorActionPreference = 'Stop'
$Programs = (Resolve-Path $Programs).Path
$results = (New-Item "$Programs/results" -ItemType Directory -Force).FullName
if ($Newer) { $Newer = (Resolve-Path $Newer).Path } else { $Newer = $Programs }
docker build -q -t blimko-linux-test "$PSScriptRoot/linux" | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'The image for the tests could not be created.' }

# Mounting is for the control groups of systemd and for the AppImage, and tracing for the search in memory.
$options = '--rm', '--cap-add', 'SYS_ADMIN', '--cap-add', 'SYS_PTRACE', '--security-opt', 'seccomp=unconfined', '--security-opt', 'apparmor=unconfined', '--cgroupns', 'private', '--device', '/dev/fuse',
    '--tmpfs', '/run', '--shm-size', '256m', '-v', "$PSScriptRoot/linux:/tests:ro", '-v', "${Programs}:/blimko:ro", '-v', "${Newer}:/newer:ro", '-v', "${results}:/results"
$jobs = $Tests | ForEach-Object {
    Start-Job -Name $_ -ArgumentList $_, $options { param($Name, $Options) docker run @Options blimko-linux-test bash "/tests/$Name.sh" 2>&1 | ForEach-Object { "$_" }; if ($LASTEXITCODE -ne 0) { throw "$Name failed" } }
}
$failed = $false
foreach ($job in $jobs) {
    Wait-Job $job | Out-Null
    Write-Host "== $($job.Name)"
    Receive-Job $job -ErrorAction SilentlyContinue | Tee-Object "$results/$($job.Name).txt" | Out-Host
    if ($job.State -ne 'Completed') { $failed = $true }
}
Remove-Job $jobs
if ($failed) { throw 'Some tests failed.' }
exit 0
