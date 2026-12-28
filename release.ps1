# Makes a release:   .\release.ps1
# Merge the pull request of release-please and pull first. It has the version and the notes.
# For a test version, add its suffix:   .\release.ps1 -Pre test.1
# Pushes the tag, waits for the draft that the workflow builds, checks it, signs it and publishes it. It can be stopped
# and started again at any time. Needs the release key and a token for this repository with "Contents: read and write".
# The token is asked for, or comes from 1Password when .env has a line BLIMKO_RELEASE_TOKEN=op://... with its secret reference.
param(
    [string]$Tag, # only to name another version than the next one
    [string]$Pre,
    [string]$Key = "$env:USERPROFILE\.ssh\blimko-release",
    [string]$Cosign, [string]$Api = 'https://api.github.com', [int]$WaitSeconds = 20) # the last three are for the test
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
Add-Type -AssemblyName System.Net.Http
$name = 'Dirnei/blimko'
$keygen = "$env:SystemRoot\System32\OpenSSH\ssh-keygen.exe"
$cosignVersion = 'v3.1.7'
$cosignHash = 'be12bfd0f59136ea1c044edbca976a15b448a931239c58e020edc90dd6721695'

# Sigstore's own program checks where a file was built. It needs no GitHub account.
function Get-Cosign {
    $file = "$env:LOCALAPPDATA\BlimkoRelease\cosign-$cosignVersion.exe"
    if (-not (Test-Path $file)) {
        Write-Host "Downloading cosign $cosignVersion (about 190 MB, only once)"
        New-Item (Split-Path $file) -ItemType Directory -Force | Out-Null
        Invoke-WebRequest "https://github.com/sigstore/cosign/releases/download/$cosignVersion/cosign-windows-amd64.exe" -OutFile "$file.part" -UseBasicParsing
        Move-Item "$file.part" $file
    }
    if ((Get-FileHash $file -Algorithm SHA256).Hash -ne $cosignHash) { throw "$file is not the expected program. Delete it and try again." }
    $file
}

# Returns nothing when GitHub does not have it.
function Invoke-GitHub([string]$Path, [string]$Method = 'GET', $Body, [string]$File) {
    $uri = if ($Path -like 'http*') { $Path } else { "$Api/repos/$name/$Path" }
    $more = @{}
    if ($Body) { $more = @{ Body = ConvertTo-Json $Body; ContentType = 'application/json' } }
    if ($File) { $more = @{ InFile = $File; ContentType = 'application/octet-stream' } }
    try { Invoke-RestMethod $uri -Method $Method -Headers $headers -UserAgent 'blimko-release' @more }
    catch [Net.WebException] {
        $status = if ($_.Exception.Response) { [int]$_.Exception.Response.StatusCode }
        if ($status -eq 404 -and $Method -eq 'GET') { return }
        if ($status -in 401, 403) { throw "GitHub refuses the token ($status). It needs `"Contents: read and write`" for $name." }
        throw "GitHub: $($_.Exception.Message) ($Method $Path)"
    }
}

# The file itself is on another server, which must not get the token.
function Save-Asset($Asset, [string]$File) {
    $handler = New-Object Net.Http.HttpClientHandler -Property @{ AllowAutoRedirect = $false }
    $client = New-Object Net.Http.HttpClient $handler
    try {
        $request = New-Object Net.Http.HttpRequestMessage 'GET', "$Api/repos/$name/releases/assets/$($Asset.id)"
        foreach ($h in @{ Authorization = $headers.Authorization; Accept = 'application/octet-stream'; 'User-Agent' = 'blimko-release' }.GetEnumerator()) {
            [void]$request.Headers.TryAddWithoutValidation($h.Key, $h.Value)
        }
        $answer = $client.SendAsync($request).Result
        if ($answer.Headers.Location) { $answer = $client.GetAsync($answer.Headers.Location).Result }
        if (-not $answer.IsSuccessStatusCode) { throw "$($Asset.name) could not be downloaded ($([int]$answer.StatusCode))" }
        [IO.File]::WriteAllBytes($File, $answer.Content.ReadAsByteArrayAsync().Result)
    }
    finally { $client.Dispose() }
}

if ($Tag -and $Pre) { throw 'Use the tag or -Pre, not both.' }
if (-not $Tag) { $Tag = 'v' + (Get-Content "$PSScriptRoot\.release-please-manifest.json" -Raw | ConvertFrom-Json).'.' }
if ($Pre) { $Tag += "-$Pre" }
if ($Tag -cnotmatch '^v\d+\.\d+\.\d+(-[a-z0-9.]+)?$') { throw "Not a version tag: $Tag" }
$version = $Tag.Substring(1)
if (-not (Test-Path $Key)) { throw "The release key is missing: $Key" }
& "$PSScriptRoot\release-notes.ps1" $version | Out-Null # stops if there are no notes

$tokenReference = if (Test-Path "$PSScriptRoot\.env") {
    Get-Content "$PSScriptRoot\.env" | Where-Object { $_ -match '^\s*BLIMKO_RELEASE_TOKEN\s*=\s*(.+?)\s*$' } | ForEach-Object { $Matches[1].Trim('"', "'") } | Select-Object -Last 1
}
if ($tokenReference) {
    if ($tokenReference -notlike 'op://*') { throw 'BLIMKO_RELEASE_TOKEN must be a 1Password reference (op://...), not the token itself.' }
    $token = op read $tokenReference
    if ($LASTEXITCODE -ne 0 -or -not $token) { throw '1Password did not give the token.' }
}
else { $token = (New-Object Net.NetworkCredential '', (Read-Host 'GitHub token' -AsSecureString)).Password }
$headers = @{ Authorization = "Bearer $token"; Accept = 'application/vnd.github+json' }

$stable = $Tag -replace '-.*'
if ($Tag -ne $stable -and (Invoke-GitHub "git/ref/tags/$stable")) { throw "$stable is already on GitHub, so it needs no test version. For the next version, merge the pull request of release-please and pull." }

# The commit comes from this PC and not from GitHub, where a stolen account could move the tag.
$commit = git -C $PSScriptRoot rev-parse --verify --quiet "refs/tags/$Tag^{commit}"
$isNew = $LASTEXITCODE -ne 0
if ($isNew) { $commit = git -C $PSScriptRoot rev-parse HEAD }
if (-not (Invoke-GitHub "git/ref/tags/$Tag")) {
    if ($isNew -and (git -C $PSScriptRoot status --porcelain)) { throw 'There are changes that are not committed.' }
    if (-not (Invoke-GitHub "git/commits/$commit")) { throw "Commit $commit is not on GitHub yet. Push it first." }
    Write-Host "`nCommit   $(git -C $PSScriptRoot log -1 --format='%H %ad %s' --date=short $commit)"
    if ((Read-Host "Build it as ${Tag}? [y/n]") -ne 'y') { Write-Host 'Nothing was changed.'; return }
    if ($isNew) { git -C $PSScriptRoot -c tag.gpgsign=false tag $Tag $commit }
    git -C $PSScriptRoot push --quiet origin "refs/tags/$Tag"
    if ($LASTEXITCODE -ne 0) { throw "The tag $Tag could not be pushed." }
}
elseif ($isNew) { throw "The tag $Tag is on GitHub but not on this PC." }

$shown = ''
for ($until = (Get-Date).AddMinutes(90); ; Start-Sleep $WaitSeconds) {
    $run = @((Invoke-GitHub "actions/runs?event=push&head_sha=$commit").workflow_runs) |
        Where-Object { $_.path -eq '.github/workflows/release.yml' -and $_.head_branch -eq $Tag } | Select-Object -First 1
    $state = if ($run) { $run.status } else { 'not started' }
    if ($state -ne $shown) { Write-Host "Build    $state  $($run.html_url)"; $shown = $state }
    if ($state -eq 'completed') { break }
    if ((Get-Date) -gt $until) { throw 'The build takes too long. Look at it on GitHub and start this again.' }
}
if ($run.conclusion -ne 'success') { throw "The build ended with: $($run.conclusion)" }

$all = Invoke-GitHub 'releases?per_page=100'
$release = @($all | Where-Object tag_name -eq $Tag)
if ($release.Count -ne 1) { throw "There are $($release.Count) releases for $Tag." }
$release = $release[0]
if (-not $release.draft) { throw "$Tag is already published. For the next version, merge the pull request of release-please and pull." }

$folder = Join-Path ([IO.Path]::GetTempPath()) "blimko-release-$([guid]::NewGuid().ToString('N'))"
New-Item $folder -ItemType Directory | Out-Null
try {
    foreach ($file in 'checksums.txt', 'proof.json') {
        $asset = $release.assets | Where-Object name -eq $file
        if (-not $asset) { throw "Missing in the release: $file" }
        Save-Asset $asset "$folder\$file"
    }

    $lines = [IO.File]::ReadAllText("$folder\checksums.txt").TrimEnd("`n").Split("`n")
    if ($lines[0] -cne "Blimko $version") { throw "checksums.txt is for another version: $($lines[0])" }

    if (-not $Cosign) { $Cosign = Get-Cosign }
    $ErrorActionPreference = 'Continue' # cosign also writes good news to the error output
    $answer = & $Cosign verify-blob-attestation --bundle "$folder\proof.json" --type slsaprovenance1 `
        --certificate-oidc-issuer https://token.actions.githubusercontent.com `
        --certificate-identity "https://github.com/$name/.github/workflows/release.yml@refs/tags/$Tag" `
        --certificate-github-workflow-sha $commit "$folder\checksums.txt" 2>&1
    $proven = $LASTEXITCODE -eq 0
    $ErrorActionPreference = 'Stop'
    if (-not $proven) { throw "checksums.txt was not made by the release workflow from commit $commit`n$answer" }

    $named = @{}
    foreach ($line in $lines | Select-Object -Skip 1) {
        if ($line -cnotmatch '^([0-9a-f]{64})  ([A-Za-z0-9._-]+)$') { throw "checksums.txt has a wrong line: $line" }
        $named[$Matches[2]] = $Matches[1]
    }
    foreach ($asset in $release.assets | Where-Object name -notin 'checksums.txt', 'checksums.txt.sig', 'proof.json') {
        if (-not $named.ContainsKey($asset.name)) { throw "$($asset.name) is not in checksums.txt" }
        if ($asset.digest -ne "sha256:$($named[$asset.name])") { throw "$($asset.name) does not match its checksum" }
        $named.Remove($asset.name)
    }
    if ($named.Count) { throw "Missing in the release: $($named.Keys -join ', ')" }

    Write-Host "`nRelease  $Tag"
    Write-Host "Commit   $(git -C $PSScriptRoot log -1 --format='%H %ad %s' --date=short $commit)"
    $lines | Select-Object -Skip 1 | ForEach-Object { Write-Host "         $_" }
    if ((Read-Host "`nSign and publish? [y/n]") -ne 'y') { Write-Host 'Nothing was changed.'; return }

    & $keygen -Y sign -f $Key -n blimko-release "$folder\checksums.txt"
    if ($LASTEXITCODE -ne 0) { throw 'Signing failed.' }
    # Checked against the keys that are built into Blimko, so that no release goes out that nobody can install.
    cmd /d /c "`"$keygen`" -Y verify -f `"$PSScriptRoot\release-keys`" -I release@blimko -n blimko-release -s `"$folder\checksums.txt.sig`" < `"$folder\checksums.txt`""
    if ($LASTEXITCODE -ne 0) { throw 'The signature does not fit the keys in release-keys.' }

    $old = $release.assets | Where-Object name -eq 'checksums.txt.sig' # from an earlier try
    if ($old) { Invoke-GitHub "releases/assets/$($old.id)" DELETE | Out-Null }
    Invoke-GitHub "$($release.upload_url -replace '\{.*')?name=checksums.txt.sig" POST -File "$folder\checksums.txt.sig" | Out-Null
    $published = Invoke-GitHub "releases/$($release.id)" PATCH @{ draft = $false }
    Write-Host "Published: $($published.html_url)"
}
finally { Remove-Item $folder -Recurse -Force }
