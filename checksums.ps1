# Collects the files of a release and writes checksums.txt. The workflow uses it.
#   -Package  A folder with the packages of all systems.
param([Parameter(Mandatory)][string]$Package, [Parameter(Mandatory)][string]$Version, [Parameter(Mandatory)][string]$Output)
$ErrorActionPreference = 'Stop'
$Output = (New-Item $Output -ItemType Directory -Force).FullName

$notes = "$PSScriptRoot\docs\releases\$($Version -replace '-.*').md"
if (-not (Test-Path $notes)) { throw "The release notes are missing: $notes" }
$names = 'Blimko-win-Setup.exe', "Blimko-$Version-full.nupkg", 'Blimko.AppImage', "Blimko-$Version-linux-full.nupkg", 'Blimko-osx-Setup.pkg', "Blimko-$Version-osx-full.nupkg"
$missing = $names | Where-Object { -not (Test-Path "$Package\$_") }
if ($missing) { throw "Missing in ${Package}: $($missing -join ', ')" }
$names | ForEach-Object { Get-Item "$Package\$_" } | Copy-Item -Destination $Output
Copy-Item $notes "$Output\notes.md"

$lines = @("Blimko $Version") + @(Get-ChildItem $Output -File | Where-Object Name -NotLike 'checksums.txt*' | Sort-Object Name | ForEach-Object {
    (Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant() + '  ' + $_.Name
})
[IO.File]::WriteAllText("$Output\checksums.txt", ($lines -join "`n") + "`n")
Get-Content "$Output\checksums.txt"
