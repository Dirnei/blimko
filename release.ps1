# Signs and publishes a release that the workflow prepared as a draft:   .\release.ps1 v1.3.0
# Needs the GitHub CLI, signed in, and the release key. Nothing is uploaded before every check has passed and you agreed.
param([Parameter(Mandatory)][string]$Tag, [string]$Key = "$env:USERPROFILE\.ssh\blimko-release")
$ErrorActionPreference = 'Stop'
$repo = 'Dirnei/blimko'
$keygen = "$env:SystemRoot\System32\OpenSSH\ssh-keygen.exe"

function Invoke-Checked([scriptblock]$Command, [string]$Problem) {
    $result = & $Command
    if ($LASTEXITCODE -ne 0) { throw $Problem }
    $result
}

if ($Tag -cnotmatch '^v\d+\.\d+\.\d+(-[a-z0-9.]+)?$') { throw "Not a version tag: $Tag" }
if (-not (Test-Path $Key)) { throw "The release key is missing: $Key" }

# The commit comes from this PC and not from GitHub, where a stolen account could move the tag.
$commit = Invoke-Checked { git -C $PSScriptRoot rev-parse --verify --quiet "refs/tags/$Tag^{commit}" } "The tag $Tag does not exist on this PC."
$release = Invoke-Checked { gh release view $Tag --repo $repo --json 'isDraft,name' } "There is no release $Tag on GitHub." | ConvertFrom-Json
if (-not $release.isDraft) { throw "$Tag is already published." }

$folder = Join-Path ([IO.Path]::GetTempPath()) "blimko-release-$([guid]::NewGuid().ToString('N'))"
New-Item $folder -ItemType Directory | Out-Null
try {
    Invoke-Checked { gh release download $Tag --repo $repo --dir $folder } 'The download failed.'
    Remove-Item "$folder\checksums.txt.sig" -ErrorAction Ignore # from an earlier try

    $lines = [IO.File]::ReadAllText("$folder\checksums.txt").TrimEnd("`n").Split("`n")
    if ($lines[0] -cne "Blimko $($Tag.Substring(1))") { throw "checksums.txt is for another version: $($lines[0])" }
    $named = @{}
    foreach ($line in $lines | Select-Object -Skip 1) {
        if ($line -cnotmatch '^([0-9a-f]{64})  ([A-Za-z0-9._-]+)$') { throw "checksums.txt has a wrong line: $line" }
        $named[$Matches[2]] = $Matches[1]
    }
    foreach ($file in Get-ChildItem $folder -File | Where-Object Name -ne 'checksums.txt') {
        if (-not $named.ContainsKey($file.Name)) { throw "$($file.Name) is not in checksums.txt" }
        if ((Get-FileHash $file.FullName -Algorithm SHA256).Hash -ne $named[$file.Name]) { throw "$($file.Name) does not match its checksum" }
        $named.Remove($file.Name)
    }
    if ($named.Count) { throw "Missing in the release: $($named.Keys -join ', ')" }

    foreach ($file in Get-ChildItem $folder -File) {
        Invoke-Checked { gh attestation verify $file.FullName --repo $repo --signer-workflow "$repo/.github/workflows/release.yml" --source-ref "refs/tags/$Tag" --source-digest $commit } `
            "$($file.Name) was not built by the release workflow from commit $commit" | Out-Null
    }

    Write-Host "`nRelease  $Tag"
    Write-Host "Commit   $(git -C $PSScriptRoot log -1 --format='%H %ad %s' --date=short $commit)"
    $lines | Select-Object -Skip 1 | ForEach-Object { Write-Host "         $_" }
    if ((Read-Host "`nSign and publish? [y/n]") -ne 'y') { Write-Host 'Nothing was changed.'; return }

    Invoke-Checked { & $keygen -Y sign -f $Key -n blimko-release "$folder\checksums.txt" } 'Signing failed.'
    # Checked against the keys that are built into Blimko, so that no release goes out that nobody can install.
    cmd /d /c "`"$keygen`" -Y verify -f `"$PSScriptRoot\release-keys`" -I release@blimko -n blimko-release -s `"$folder\checksums.txt.sig`" < `"$folder\checksums.txt`""
    if ($LASTEXITCODE -ne 0) { throw 'The signature does not fit the keys in release-keys.' }

    Invoke-Checked { gh release upload $Tag "$folder\checksums.txt.sig" --repo $repo --clobber } 'The signature could not be uploaded.'
    Invoke-Checked { gh release edit $Tag --repo $repo --draft=false } 'The release could not be published.'
    Write-Host "Published: https://github.com/$repo/releases/tag/$Tag"
}
finally { Remove-Item $folder -Recurse -Force }
