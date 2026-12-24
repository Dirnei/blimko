# Opens Blimko's PIN window with a GPG folder and a key that exist only for this test. Your own GnuPG, your
# YubiKey and an installed Blimko are not touched. The password of the test key is: test
#   .\tools\try-pin-window.ps1            as gpg asks for it, for example for a signed Git commit
#   .\tools\try-pin-window.ps1 -Way ssh   as with SSH, where a program in the background asks, which Windows
#                                         does not allow to bring a window to the front
#   -Wait 5                               gives you 5 seconds to go to another window
param(
    [ValidateSet('gpg', 'ssh')][string]$Way = 'gpg',
    [int]$Wait = 0,
    [string]$PinProgram = "$PSScriptRoot\..\publish\bin\blimko-pin.exe",
    [string]$Password = 'test'
)
$ErrorActionPreference = 'Stop'

$bin = "${env:ProgramFiles(x86)}\GnuPG\bin", "$env:ProgramFiles\GnuPG\bin" | Where-Object { Test-Path "$_\gpg-agent.exe" } | Select-Object -First 1
if (-not $bin) { throw 'GnuPG was not found.' }
if (-not (Test-Path $PinProgram)) { throw 'Run build.ps1 first.' }
$PinProgram = (Resolve-Path $PinProgram).ProviderPath

$folder = Join-Path ([IO.Path]::GetTempPath()) ('blimko-try-' + [Guid]::NewGuid().ToString('N').Substring(0, 6))
New-Item $folder -ItemType Directory | Out-Null

# Every call names the test folder, so nothing can reach your own gpg-agent.
function Invoke-Gpg([string]$Tool, [string[]]$Options) {
    $old = $ErrorActionPreference
    $ErrorActionPreference = 'Continue' # gpg writes normal messages to the error output
    try { & "$bin\$Tool.exe" --homedir $folder @Options 2>&1 | ForEach-Object { "$_" } }
    finally { $ErrorActionPreference = $old }
}

try {
    "disable-scdaemon`ndefault-cache-ttl 0`nmax-cache-ttl 0`npinentry-program $PinProgram`n" |
        Set-Content "$folder\gpg-agent.conf" -Encoding Ascii -NoNewline
    Invoke-Gpg gpg @('--batch', '--quiet', '--pinentry-mode', 'loopback', '--passphrase', $Password, '--quick-generate-key', 'Blimko test <test@example.invalid>', 'ed25519', 'sign', 'never') | Out-Null
    'invented text' | Set-Content "$folder\text.txt"

    Write-Host "The PIN window opens now. The password is: $Password"
    if ($Wait) { Write-Host "It opens in $Wait seconds. Go to another window."; Start-Sleep $Wait }

    $said = ''
    $options = '--output', "$folder\text.sig", '--detach-sign', "$folder\text.txt"
    if ($Way -eq 'gpg') { $said = Invoke-Gpg gpg $options }
    else {
        # Windows starts this one, so it has nothing to do with the terminal in front. Blimko's bridge is started like that too.
        $hidden = New-CimInstance -ClassName Win32_ProcessStartup -ClientOnly -Property @{ ShowWindow = [uint16]0 }
        $line = "`"$bin\gpg.exe`" --homedir `"$folder`" --batch " + (($options | ForEach-Object { "`"$_`"" }) -join ' ')
        $started = Invoke-CimMethod Win32_Process -MethodName Create -Arguments @{ CommandLine = $line; ProcessStartupInformation = $hidden }
        if ($started.ReturnValue -ne 0) { throw "gpg did not start: $($started.ReturnValue)" }
        Wait-Process -Id $started.ProcessId -Timeout 300 -ErrorAction SilentlyContinue
    }
    $ok = Test-Path "$folder\text.sig"
    if ($ok) { Write-Host 'The password arrived, and the test key signed.' } else { Write-Host "No signature. That is right if you cancelled. $said" }
}
finally {
    Invoke-Gpg gpgconf @('--kill', 'gpg-agent') | Out-Null
    for ($i = 0; $i -lt 20 -and (Test-Path $folder); $i++) {
        Start-Sleep -Milliseconds 300
        Remove-Item $folder -Recurse -Force -ErrorAction SilentlyContinue
    }
    if (Test-Path $folder) { Write-Host "Could not delete $folder" }
}
