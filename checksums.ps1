# Collects the files of a release and writes checksums.txt. The workflow uses it, and the update test.
param([Parameter(Mandatory)][string]$Package, [Parameter(Mandatory)][string]$Version, [Parameter(Mandatory)][string]$Output)
$ErrorActionPreference = 'Stop'
$Output = (New-Item $Output -ItemType Directory -Force).FullName

$notes = "$PSScriptRoot\docs\releases\$($Version -replace '-.*').md"
if (-not (Test-Path $notes)) { throw "The release notes are missing: $notes" }
$files = @(Get-ChildItem $Package -File | Where-Object Name -Match '(-full\.nupkg|-Setup\.exe)$')
if ($files.Count -ne 2) { throw "Expected the setup program and one package in $Package" }
$files | Copy-Item -Destination $Output
Copy-Item $notes "$Output\notes.md"

$lines = @("Blimko $Version") + @(Get-ChildItem $Output -File | Where-Object Name -NotLike 'checksums.txt*' | Sort-Object Name | ForEach-Object {
    (Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant() + '  ' + $_.Name
})
[IO.File]::WriteAllText("$Output\checksums.txt", ($lines -join "`n") + "`n")
Get-Content "$Output\checksums.txt"
