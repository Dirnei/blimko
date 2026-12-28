# Installs a package, updates it to the next one through the app and uninstalls it, all as the instance "uptest" next to
# a real Blimko. Shows a tray icon for a moment.
#   -Built  The output of build.ps1. Without it, they are built. The version to update to is always built.
param([string]$Built, [string]$LinuxHelper)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$id = 'Blimko-uptest'
$app = "$env:LOCALAPPDATA\$id"; $programs = "$env:LOCALAPPDATA\Programs\$id"; $data = "$env:LOCALAPPDATA\BlimkoData-uptest"
$registry = "HKCU:\Software\$id"; $uninstall = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\$id"
$sid = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
$keygen = "$env:SystemRoot\System32\OpenSSH\ssh-keygen.exe"
$dir = (New-Item (Join-Path ([IO.Path]::GetTempPath()) "blimko-ut-$([guid]::NewGuid().ToString('N'))") -ItemType Directory).FullName

function Assert([bool]$Condition, [string]$What) {
    if (-not $Condition) { throw "FAILED $What" }
    Write-Host "ok     $What"
}
function Wait-For([scriptblock]$Condition, [int]$Seconds) {
    $watch = [Diagnostics.Stopwatch]::StartNew()
    while ($watch.Elapsed.TotalSeconds -lt $Seconds) { if (& $Condition) { return $true }; Start-Sleep -Milliseconds 200 }
    $false
}
function Get-Version([string]$File) { if (Test-Path $File) { (Get-Item $File).VersionInfo.ProductVersion } }
function Test-Task { cmd /d /c "schtasks /query /tn $id >nul 2>&1"; $LASTEXITCODE -eq 0 }

# "Who is asking", which the bridge answers itself, so the test never reaches the gpg-agent of this PC.
function Get-Field([string]$Text) { $b = [Text.Encoding]::UTF8.GetBytes($Text); [byte[]](0, 0, 0, $b.Length) + $b }
$body = [byte[]](, 27) + (Get-Field 'origin@blimko') + (Get-Field 'Test') + (Get-Field 'test') + (Get-Field '/')
$message = [byte[]](0, 0, 0, $body.Length) + $body
function Test-Agent {
    $pipe = New-Object IO.Pipes.NamedPipeClientStream '.', "blimko-ssh-uptest-$sid", 'InOut', 'Asynchronous'
    try {
        $pipe.Connect(100)
        $pipe.Write($message, 0, $message.Length)
        $reply = New-Object byte[] 5
        $read = $pipe.ReadAsync($reply, 0, 5)
        $read.Wait(1000) -and $read.Result -eq 5 -and $reply[4] -eq 6
    }
    catch { $false }
    finally { $pipe.Dispose() }
}

function Remove-Everything {
    if (Test-Path "$programs\bin\blimko.exe") { cmd /d /c "`"$programs\bin\blimko.exe`" uninstall --keep-app --instance uptest >nul 2>&1" }
    Get-Process blimko-bridge, BlimkoApp -ErrorAction Ignore | Where-Object { $_.Path -like "$app\*" -or $_.Path -like "$programs\*" } | Stop-Process -Force
    if (Test-Task) { cmd /d /c "schtasks /delete /tn $id /f >nul 2>&1" }
    if (Test-Path "$app\Update.exe") { Start-Process "$app\Update.exe" '--silent', 'uninstall' -Wait }
    Wait-For { Remove-Item $app, $programs, $data, $registry, $uninstall -Recurse -Force -ErrorAction Ignore; -not (Test-Path $app) -and -not (Test-Path $programs) -and -not (Test-Path $data) } 15 | Out-Null
}

foreach ($p in $app, $programs, $data, $registry) { if (Test-Path $p) { throw "$p is left from another run. Look at it and remove it first." } }
try {
    function Build([string]$Version) {
        $output = & "$root\build.ps1" -Output "$dir\$Version" -Version $Version -LinuxHelper $LinuxHelper
        if (-not (Test-Path "$dir\$Version\app\BlimkoApp.exe")) { throw "Building $Version failed: $($output | Select-Object -Last 20 | Out-String)" }
        "$dir\$Version"
    }
    if (-not $Built) { $Built = Build '0.1.0' }
    $Built = (Resolve-Path $Built).Path
    $first = Get-Version "$Built\app\BlimkoApp.exe"
    $versions = @($first, $(if ($first -like '*-*') { $first -replace '-.*' } else { '99.0.0' })) # a test version gets its stable version
    $Old = "$dir\old"; $New = "$dir\new"
    foreach ($p in @($Built, $versions[0], $Old), @((Build $versions[1]), $versions[1], $New)) {
        & "$root\pack.ps1" -Programs $p[0] -Version $p[1] -Output $p[2] -PackageId $id | Out-Null
    }

    # The new version is published in a folder that only test instances look at, signed with a throwaway key.
    $online = (New-Item "$data\test-release" -ItemType Directory -Force).FullName
    Get-ChildItem $New -Filter *-full.nupkg | Copy-Item -Destination $online
    [IO.File]::WriteAllText("$online\notes.md", "## Test")
    $lines = Get-ChildItem $online | ForEach-Object { (Get-FileHash $_.FullName).Hash.ToLowerInvariant() + '  ' + $_.Name }
    [IO.File]::WriteAllText("$online\checksums.txt", "Blimko $($versions[1])`n" + ($lines -join "`n") + "`n")
    cmd /d /c "`"$keygen`" -q -t ecdsa -b 256 -N `"`" -f `"$dir\key`""
    [IO.File]::WriteAllText("$online\release-keys", "release@blimko namespaces=`"blimko-release`" $(Get-Content "$dir\key.pub")`n")
    cmd /d /c "`"$keygen`" -Y sign -f `"$dir\key`" -n blimko-release `"$online\checksums.txt`" 2>nul"
    [IO.File]::WriteAllText("$data\settings.json", '{"lookForUpdates":false,"notifications":false}')
    New-Item "$registry\Environment" -Force | Out-Null
    Set-ItemProperty "$registry\Environment" SSH_AUTH_SOCK 'someone-else'

    # Silent setup
    $setup = Start-Process (Get-ChildItem $Old -Filter *-Setup.exe).FullName '--silent' -PassThru
    if (-not $setup.WaitForExit(60000)) { throw 'The setup program does not end.' }
    Assert ($setup.ExitCode -eq 0) 'silent setup ends with 0'
    Assert (Wait-For { Test-Agent } 15) 'the bridge answers'
    Assert ((Get-Version "$programs\bin\blimko-bridge.exe") -eq $versions[0]) "the bridge is $($versions[0])"
    Assert (Test-Task) 'the task exists'
    Assert (Test-Path $uninstall) 'Windows lists it as an installed app'
    Assert ((Get-ItemProperty "$registry\Environment").SSH_AUTH_SOCK -eq 'someone-else') 'SSH_AUTH_SOCK is unchanged'
    foreach ($f in "$app\current\LICENSE.txt", "$programs\bin\LICENSE.txt", "$programs\bin\THIRD-PARTY-NOTICES.txt") { Assert (Test-Path $f) "$(Split-Path $f -Leaf) is installed" }
    $event = $null
    Assert (Wait-For { [Threading.EventWaitHandle]::TryOpenExisting('Local\BlimkoApp-uptest-update', [ref]$script:event) } 20) 'the app runs'

    # The user presses "Update now"
    # The first app must be gone before the settings change. Otherwise it can look for updates itself, and the next app does not look again on the same day.
    $script:event.Dispose()
    Get-Process BlimkoApp | Where-Object Path -like "$app\*" | Stop-Process -Force
    Assert (Wait-For { -not (Get-Process BlimkoApp -ErrorAction Ignore | Where-Object Path -like "$app\*") } 10) 'the first app ended'
    Set-Content "$data\settings.json" ((Get-Content "$data\settings.json" -Raw) -replace '"lookForUpdates":\s*false', '"lookForUpdates":true')
    Start-Process "$app\current\BlimkoApp.exe" '--background'
    Assert (Wait-For { $script:event = $null; (Get-Process BlimkoApp -ErrorAction Ignore | Where-Object Path -like "$app\*") -and [Threading.EventWaitHandle]::TryOpenExisting('Local\BlimkoApp-uptest-update', [ref]$script:event) } 20) 'the app runs again'
    Start-Sleep 2
    $script:event.Set() | Out-Null

    $watch = [Diagnostics.Stopwatch]::StartNew(); $last = $watch.ElapsedMilliseconds; $gap = 0; $done = $false
    while ($watch.Elapsed.TotalSeconds -lt 90) {
        if (Test-Agent) {
            $gap = [Math]::Max($gap, $watch.ElapsedMilliseconds - $last); $last = $watch.ElapsedMilliseconds
            if ($done) { break }
            $done = (Get-Version "$programs\bin\blimko-bridge.exe") -eq $versions[1]
        }
        Start-Sleep -Milliseconds 50
    }
    Assert $done "the bridge is $($versions[1])"
    Assert ($gap -lt 10000) "SSH was away for $gap ms"
    Assert ((Get-Version "$app\current\BlimkoApp.exe") -eq $versions[1]) "the app is $($versions[1])"
    Assert (Wait-For { Test-Task } 5) 'the task still exists'
    Assert ((Get-ItemProperty "$registry\Environment").SSH_AUTH_SOCK -eq 'someone-else') 'SSH_AUTH_SOCK is still unchanged'
    Assert (Wait-For { $h = Get-Content "$data\activity.jsonl" -Raw; $h.Contains("Version $($versions[0])`"") -and $h.Contains("Version $($versions[1])`"") } 5) 'the history was kept'
    Assert ((Get-Content "$data\settings.json" -Raw) -match '"notifications":\s*false') 'the settings were kept'

    # Uninstall as the Windows settings do
    $command = (Get-ItemProperty $uninstall).QuietUninstallString
    $p = Start-Process cmd "/d /s /c `"$command`"" -WindowStyle Hidden -PassThru
    if (-not $p.WaitForExit(60000)) { throw 'Uninstalling does not end.' }
    Assert (Wait-For { -not (Test-Path $programs) -and -not (Test-Path $data) -and -not (Test-Path $registry) -and -not (Test-Path "$app\current") } 20) 'programs, data and registry are gone'
    Assert (-not (Test-Task)) 'the task is gone'
    Assert (-not (Test-Path $uninstall)) 'Windows does not list it any more'
    Assert (-not (Get-Process BlimkoApp, blimko-bridge -ErrorAction Ignore | Where-Object { $_.Path -like "$app\*" -or $_.Path -like "$programs\*" })) 'nothing runs any more'
}
catch {
    if (Test-Path "$data\blimko.log") { Write-Host '--- blimko.log'; Get-Content "$data\blimko.log" -Tail 40 }
    if (Test-Path "$app\velopack.log") { Write-Host '--- velopack.log'; Get-Content "$app\velopack.log" -Tail 40 }
    throw
}
finally {
    Remove-Everything
    Remove-Item $dir -Recurse -Force -ErrorAction Ignore
}
exit 0 # otherwise GitHub takes the exit code of the last program that ran
