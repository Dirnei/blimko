# Runs release.ps1 with a pretended GitHub API and cosign, repositories in a temporary folder and throwaway keys.
# Nothing is pushed.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$dir = (New-Item (Join-Path ([IO.Path]::GetTempPath()) "blimko-rt-$([guid]::NewGuid().ToString('N'))") -ItemType Directory).FullName
$keygen = "$env:SystemRoot\System32\OpenSSH\ssh-keygen.exe"
$failed = 0

# Two addresses: the API, and the server with the files, which must not see the token.
function New-Listener {
    for ($i = 0; ; $i++) {
        $l = New-Object Net.HttpListener; $port = Get-Random -Minimum 20000 -Maximum 60000
        $l.Prefixes.Add("http://localhost:$port/")
        try { $l.Start(); return $l } catch { if ($i -gt 20) { throw } }
    }
}
$server = {
    param($listener, $gh)
    while ($listener.IsListening) {
        try { $c = $listener.GetContext() } catch { return }
        $path = $c.Request.Url.PathAndQuery -replace '^/repos/Dirnei/blimko/'; $method = $c.Request.HttpMethod; $auth = $c.Request.Headers['Authorization']
        $body = New-Object IO.MemoryStream; $c.Request.InputStream.CopyTo($body)
        $code = 200; $answer = '{}'
        if ($path -like '/files/*') { if ($auth) { $gh.Leaked = $true }; $answer = $gh.Files[$path.Substring(7)] }
        elseif ($auth -ne 'Bearer good-token') { $code = 401 }
        elseif ($path -like 'git/ref/tags/*') { if (-not $gh.HasTag) { $code = 404 } }
        elseif ($path -like 'git/commits/*') { if (-not $gh.HasCommit) { $code = 404 } }
        elseif ($path -like 'actions/runs*') {
            $status = if ($gh.Waits-- -gt 0) { 'in_progress' } else { 'completed' }
            $answer = @{ workflow_runs = @(
                @{ path = '.github/workflows/test.yml'; head_branch = 'main'; status = 'completed'; conclusion = 'failure' },
                @{ path = '.github/workflows/release.yml'; head_branch = $gh.Tag; status = $status; conclusion = $gh.Conclusion; html_url = 'http://run' }) } | ConvertTo-Json -Depth 5
        }
        elseif ($path.StartsWith('releases?')) {
            $assets = @($gh.Files.Keys | Sort-Object | ForEach-Object { @{ id = $_; name = $_; digest = $gh.Digests[$_] } })
            $release = @{ id = 7; tag_name = $gh.Tag; draft = $gh.Draft; assets = $assets; upload_url = "$($gh.Api)/repos/Dirnei/blimko/upload{?name,label}" }
            $answer = ConvertTo-Json @(@{ id = 6; tag_name = 'v1.2.0'; draft = $false; assets = @() }, $release) -Depth 5
        }
        elseif ($path -like 'releases/assets/*' -and $method -eq 'GET') { $code = 302; $c.Response.RedirectLocation = "$($gh.FileServer)/files/$($path.Substring(16))" }
        else {
            [void]$gh.Changes.Add("$method $path")
            if ($path -like 'upload*') { $gh.Signature = $body.ToArray() }
            if ($method -eq 'PATCH') { $gh.Patch = [Text.Encoding]::UTF8.GetString($body.ToArray()); $answer = '{"html_url":"http://published"}' }
        }
        $c.Response.StatusCode = $code; $c.Response.ContentType = 'application/json'
        $bytes = [Text.Encoding]::UTF8.GetBytes("$answer"); $c.Response.OutputStream.Write($bytes, 0, $bytes.Length); $c.Response.Close()
    }
}
$gh = [hashtable]::Synchronized(@{})
$listeners = @((New-Listener), (New-Listener))
$gh.Api, $gh.FileServer = $listeners | ForEach-Object { ([string]@($_.Prefixes)[0]).TrimEnd('/') }
$shells = $listeners | ForEach-Object { $p = [PowerShell]::Create().AddScript($server).AddArgument($_).AddArgument($gh); [void]$p.BeginInvoke(); $p }

try {
    New-Item "$dir\repo", "$dir\package" -ItemType Directory | Out-Null
    Copy-Item "$root\release.ps1", "$root\release-notes.ps1", "$root\checksums.ps1" "$dir\repo"
    # The format of release-please, with a letter that is not ASCII
    [IO.File]::WriteAllText("$dir\repo\CHANGELOG.md", @"
# Changelog

## [1.3.0](https://github.com/Dirnei/blimko/compare/v1.2.0...v1.3.0) (2026-12-28)


### Features

* show the name of M$([char]0xfc)ller ([9c63541](https://github.com/Dirnei/blimko/commit/9c63541)), closes [#7](https://github.com/Dirnei/blimko/issues/7)


### Bug Fixes

* open the window (again) ([5409bf0](https://github.com/Dirnei/blimko/commit/5409bf0))

## 1.2.0

- First notes
"@)
    '{".":"1.3.0"}' | Set-Content "$dir\repo\.release-please-manifest.json" -Encoding ascii
    function Test-Notes([string]$Name, [string]$Version, [string]$Expected) {
        $said = try { & "$dir\repo\release-notes.ps1" $Version } catch { "$_" }
        $ok = $said -ceq ($Expected -replace "`r")
        Write-Host "$(if ($ok) { 'ok    ' } else { 'FAILED' }) $Name"
        if (-not $ok) { $script:failed++; Write-Host $said }
    }
    $notes = "### Features`n`n* show the name of M$([char]0xfc)ller, closes #7`n`n### Bug Fixes`n`n* open the window (again)"
    Test-Notes 'Notes of the newest version' '1.3.0' $notes
    Test-Notes 'Notes of a test version' '1.3.0-test.1' $notes
    Test-Notes 'Notes of the oldest version' '1.2.0' '- First notes'
    Test-Notes 'Notes that are missing' '1.3' 'The release notes are missing in CHANGELOG.md: 1.3'
    'Blimko-win-Setup.exe', 'Blimko-1.3.0-full.nupkg', 'Blimko.AppImage', 'Blimko-1.3.0-linux-full.nupkg', 'Blimko-osx-Setup.pkg', 'Blimko-1.3.0-osx-full.nupkg' | ForEach-Object { 'x' | Set-Content "$dir\package\$_" }
    & "$dir\repo\checksums.ps1" -Package "$dir\package" -Version '1.3.0' -Output "$dir\release" | Out-Null
    $hash = (Get-FileHash "$dir\release\notes.md").Hash.ToLowerInvariant()
    $ok = [IO.File]::ReadAllText("$dir\release\notes.md") -ceq "$notes`n" -and (Get-Content "$dir\release\checksums.txt") -ccontains "$hash  notes.md"
    Write-Host "$(if ($ok) { 'ok    ' } else { 'FAILED' }) Notes in the checksums"
    if (-not $ok) { $failed++ }

    foreach ($k in 'key', 'wrong') { cmd /d /c "`"$keygen`" -q -t ecdsa -b 256 -N `"`" -f `"$dir\$k`"" }
    "release@blimko namespaces=`"blimko-release`" $(Get-Content "$dir\key.pub")" | Set-Content "$dir\repo\release-keys" -Encoding ascii
    git -C "$dir\repo" init -q; git -C "$dir\repo" config core.autocrlf false; git -C "$dir\repo" add .
    git -C "$dir\repo" -c user.name=t -c user.email=t@example.invalid -c commit.gpgsign=false commit -q -m 'Test commit'
    $commit = git -C "$dir\repo" rev-parse HEAD

    "@echo off`r`necho %*> `"$dir\asked`"`r`nif exist `"$dir\no-proof`" exit /b 1`r`nexit /b 0" | Set-Content "$dir\cosign.cmd" -Encoding ascii
    @"
function git {
    if (`$args -contains 'push') { "`$args" | Set-Content '$dir\pushed'; `$global:LASTEXITCODE = 0 } else { git.exe @args }
}
function op { if ("`$args" -eq 'read op://My vault/GitHub/token') { 'good-token'; `$global:LASTEXITCODE = 0 } else { `$global:LASTEXITCODE = 1 } }
"@ | Set-Content "$dir\git.ps1"

    # Published: signed and published. Pushed: the tag was created.
    function Test-Release([string]$Name, [scriptblock]$Break, [string]$Expected, [string]$Answer = 'y', [string]$Key = 'key', [string]$Token = 'good-token', [string]$Reference, [string]$Tag = 'v1.3.0', [string]$Full = 'v1.3.0', [switch]$Published, [switch]$Pushed) {
        Remove-Item "$dir\pushed", "$dir\asked", "$dir\no-proof", "$dir\repo\new", "$dir\repo\.env" -ErrorAction Ignore
        git -C "$dir\repo" -c tag.gpgsign=false tag -f v1.3.0 | Out-Null
        $gh.Files = @{ 'proof.json' = '{}'; 'notes.md' = 'notes'; 'Blimko-1.3.0-full.nupkg' = 'package' }
        $gh.Digests = @{ 'notes.md' = 'sha256:' + 'b' * 64; 'Blimko-1.3.0-full.nupkg' = 'sha256:' + 'a' * 64 }
        $gh.Files['checksums.txt'] = "Blimko $($Full.Substring(1))`n$('a' * 64)  Blimko-1.3.0-full.nupkg`n$('b' * 64)  notes.md`n"
        $gh.Tag = $Full; $gh.HasTag = $gh.HasCommit = $gh.Draft = $true; $gh.Waits = 0; $gh.Conclusion = 'success'
        $gh.Changes = [Collections.ArrayList]::Synchronized((New-Object Collections.ArrayList)); $gh.Leaked = $false; $gh.Patch = ''
        if ($Reference) { "# for release.ps1`r`nBLIMKO_RELEASE_TOKEN=$Reference" | Set-Content "$dir\repo\.env" }
        & $Break
        $sums = $gh.Files['checksums.txt']
        $ErrorActionPreference = 'Continue'
        $out = powershell -NoProfile -ExecutionPolicy Bypass -Command ". '$dir\git.ps1'; function Read-Host([string]`$Prompt, [switch]`$AsSecureString) { Write-Host `$Prompt; if (`$AsSecureString) { ConvertTo-SecureString '$Token' -AsPlainText -Force } else { '$Answer' } }; & '$dir\repo\release.ps1' $Tag -Key '$dir\$Key' -Cosign '$dir\cosign.cmd' -Api '$($gh.Api)' -WaitSeconds 0" 2>&1 | Out-String
        $ErrorActionPreference = 'Stop'
        $flat = $out -replace '\s+', ' '
        $ok = $flat.Contains($Expected) -and ($gh.Changes.Count -gt 0) -eq $Published -and (Test-Path "$dir\pushed") -eq $Pushed -and (-not $Pushed -or $flat.Contains("Build it as ${Full}? [y/n]")) -and -not $gh.Leaked -and -not $flat.Contains('good-token')
        if ($ok -and $Published) {
            [IO.File]::WriteAllBytes("$dir\sig", $gh.Signature); [IO.File]::WriteAllText("$dir\sums", $sums)
            cmd /d /c "`"$keygen`" -Y verify -f `"$dir\repo\release-keys`" -I release@blimko -n blimko-release -s `"$dir\sig`" < `"$dir\sums`"" | Out-Null
            $asked = Get-Content "$dir\asked"
            $ok = $LASTEXITCODE -eq 0 -and $asked.Contains($commit) -and $asked.Contains("/release.yml@refs/tags/$Full ") -and
                $gh.Changes[-1] -eq 'PATCH releases/7' -and $gh.Changes[-2] -eq 'POST upload?name=checksums.txt.sig' -and ($gh.Patch | ConvertFrom-Json).draft -eq $false
        }
        Write-Host "$(if ($ok) { 'ok    ' } else { 'FAILED' }) $Name"
        if (-not $ok) { $script:failed++; Write-Host $out $gh.Changes }
    }
    $new = { $gh.HasTag = $false; git -C "$dir\repo" tag -d v1.3.0 | Out-Null }

    Test-Release 'New release: tag, build, signature' { & $new; $gh.Waits = 3 } 'Published: http://published' -Published -Pushed
    Test-Release 'Version from release-please' $new 'Published: http://published' -Tag '' -Published -Pushed
    Test-Release 'Version from release-please is already published' { $gh.Draft = $false } 'v1.3.0 is already published' -Tag ''
    Test-Release 'Test version from its suffix' $new 'Published: http://published' -Tag '-Pre test.1' -Full 'v1.3.0-test.1' -Published -Pushed
    Test-Release 'Test version from its tag' { & $new; git -C "$dir\repo" tag -d v1.3.0-test.1 | Out-Null } 'Published: http://published' -Tag 'v1.3.0-test.1' -Full 'v1.3.0-test.1' -Published -Pushed
    Test-Release 'Test version after the stable one' {} 'v1.3.0 is already on GitHub' -Tag '-Pre test.2' -Full 'v1.3.0-test.2'
    Test-Release 'Not a suffix' {} 'Not a version tag: v1.3.0-Test_1' -Tag '-Pre Test_1'
    Test-Release 'Tag and suffix' {} 'Use the tag or -Pre, not both.' -Tag 'v1.3.0 -Pre test.1'
    Test-Release 'Not a version' {} 'Not a version tag: 1.3' -Tag '1.3'
    Test-Release 'Started again after the build' {} 'Published: http://published' -Published
    Test-Release 'Started again after the upload' { $gh.Files['checksums.txt.sig'] = 'old' } 'Published: http://published' -Published
    Test-Release 'No tag wanted' $new 'Nothing was changed.' -Answer 'n'
    Test-Release 'No notes' { & $new; '# Changelog' | Set-Content "$dir\repo\CHANGELOG.md" } 'The release notes are missing in CHANGELOG.md: 1.3.0'
    git -C "$dir\repo" checkout -q CHANGELOG.md
    Test-Release 'Changes not committed' { & $new; 'x' | Set-Content "$dir\repo\new" } 'not committed'
    Test-Release 'Commit not pushed' { & $new; $gh.HasCommit = $false } 'is not on GitHub yet'
    Test-Release 'Wrong token' {} 'refuses the token' -Token 'bad-token'
    Test-Release 'Token from 1Password' {} 'Published: http://published' -Token 'bad-token' -Reference '"op://My vault/GitHub/token"' -Published
    Test-Release '1Password refuses' {} '1Password did not give the token' -Reference 'op://My vault/GitHub/other'
    Test-Release 'Token instead of a reference' {} 'must be a 1Password reference' -Reference 'github_pat_x'
    Test-Release 'Build failed' { $gh.Conclusion = 'failure' } 'The build ended with: failure'
    Test-Release 'Already published' { $gh.Draft = $false } 'is already published'
    Test-Release 'Changed file' { $gh.Digests['notes.md'] = 'sha256:' + 'c' * 64 } 'notes.md does not match its checksum'
    Test-Release 'Added file' { $gh.Files['more.exe'] = 'x' } 'more.exe is not in checksums.txt'
    Test-Release 'Missing file' { $gh.Files.Remove('notes.md') } 'Missing in the release: notes.md'
    Test-Release 'Another version' { $gh.Files['checksums.txt'] = "Blimko 1.2.0`n" } 'is for another version'
    Test-Release 'Built somewhere else' { New-Item "$dir\no-proof" | Out-Null } 'was not made by the release workflow'
    Test-Release 'Not signed' {} 'Nothing was changed.' -Answer 'n'
    Test-Release 'Key that is not built in' {} 'does not fit the keys' -Key 'wrong'
}
finally {
    $listeners | ForEach-Object { $_.Stop() }; $shells | ForEach-Object { $_.Dispose() }
    Remove-Item $dir -Recurse -Force
}
if ($failed) { throw "$failed failed" }
exit 0 # otherwise GitHub takes the exit code of the last program that ran
