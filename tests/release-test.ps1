# Runs release.ps1 against a pretended GitHub, a repository in a temporary folder and throwaway keys.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$dir = (New-Item (Join-Path ([IO.Path]::GetTempPath()) "blimko-rt-$([guid]::NewGuid().ToString('N'))") -ItemType Directory).FullName
$keygen = "$env:SystemRoot\System32\OpenSSH\ssh-keygen.exe"
$failed = 0
try {
    New-Item "$dir\repo", "$dir\online", "$dir\bin" -ItemType Directory | Out-Null
    Copy-Item "$root\release.ps1" "$dir\repo"
    foreach ($k in 'key', 'wrong') { cmd /d /c "`"$keygen`" -q -t ecdsa -b 256 -N `"`" -f `"$dir\$k`"" }
    "release@blimko namespaces=`"blimko-release`" $(Get-Content "$dir\key.pub")" | Set-Content "$dir\repo\release-keys" -Encoding ascii
    git -C "$dir\repo" init -q; git -C "$dir\repo" add .
    git -C "$dir\repo" -c user.name=t -c user.email=t@example.invalid -c commit.gpgsign=false commit -q -m 'Test commit'
    git -C "$dir\repo" -c tag.gpgsign=false tag v1.3.0

    # The pretended GitHub CLI notes what changes something, and answers the rest.
    @'
param()
$a = $args -join ' '
if ($a -like 'release view*') { '{"isDraft":true,"name":"x"}' }
elseif ($a -like 'release download*') { Copy-Item "$PSScriptRoot\..\online\*" $args[[array]::IndexOf($args, '--dir') + 1] }
elseif ($a -like 'attestation verify*') { if (Test-Path "$PSScriptRoot\..\no-proof") { exit 1 } }
else { Add-Content "$PSScriptRoot\..\changes" $a }
exit 0
'@ | Set-Content "$dir\bin\gh.ps1"
    '@powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0gh.ps1" %*' | Set-Content "$dir\bin\gh.cmd" -Encoding ascii
    $env:PATH = "$dir\bin;$env:PATH"

    function Test-Release([string]$Name, [scriptblock]$Break, [string]$Expected, [string]$Answer = 'y', [string]$Key = 'key', [bool]$Published = $false) {
        Remove-Item "$dir\online\*", "$dir\changes", "$dir\no-proof" -ErrorAction Ignore
        [IO.File]::WriteAllText("$dir\online\Blimko-1.3.0-full.nupkg", 'package')
        [IO.File]::WriteAllText("$dir\online\notes.md", 'notes')
        $sums = Get-ChildItem "$dir\online" | ForEach-Object { (Get-FileHash $_.FullName).Hash.ToLowerInvariant() + '  ' + $_.Name }
        [IO.File]::WriteAllText("$dir\online\checksums.txt", "Blimko 1.3.0`n" + ($sums -join "`n") + "`n")
        & $Break
        $ErrorActionPreference = 'Continue'
        $out = $Answer | powershell -NoProfile -ExecutionPolicy Bypass -Command "function Read-Host { '$Answer' }; & '$dir\repo\release.ps1' v1.3.0 -Key '$dir\$Key'" 2>&1 | Out-String
        $ErrorActionPreference = 'Stop'
        $flat = $out -replace '\s+', ' '
        $ok = $flat.Contains($Expected) -and ((Test-Path "$dir\changes") -eq $Published)
        Write-Host "$(if ($ok) { 'ok    ' } else { 'FAILED' }) $Name"
        if (-not $ok) { $script:failed++; Write-Host $out }
    }

    Test-Release 'Good release is signed and published' {} 'Published: https' -Published $true
    Test-Release 'Changed file' { [IO.File]::WriteAllText("$dir\online\Blimko-1.3.0-full.nupkg", 'packagE') } 'does not match its checksum'
    Test-Release 'Added file' { [IO.File]::WriteAllText("$dir\online\more.exe", 'x') } 'more.exe is not in checksums.txt'
    Test-Release 'Missing file' { Remove-Item "$dir\online\notes.md" } 'Missing in the release: notes.md'
    Test-Release 'Another version' { [IO.File]::WriteAllText("$dir\online\checksums.txt", "Blimko 1.2.0`n") } 'is for another version'
    Test-Release 'Built somewhere else' { New-Item "$dir\no-proof" | Out-Null } 'was not built by the release workflow'
    Test-Release 'Declined' {} 'Nothing was changed.' -Answer 'n'
    Test-Release 'Key that is not built in' {} 'does not fit the keys' -Key 'wrong'
}
finally { Remove-Item $dir -Recurse -Force }
if ($failed) { throw "$failed failed" }
