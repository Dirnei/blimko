# Returns the notes of one version from CHANGELOG.md, which release-please writes. A test version has the notes of its stable version.
param([Parameter(Mandatory)][string]$Version)
$ErrorActionPreference = 'Stop'
$stable = $Version -replace '-.*'
$text = [IO.File]::ReadAllText("$PSScriptRoot\CHANGELOG.md") -replace "`r"
if ($text -notmatch "(?ms)^## \[?$([regex]::Escape($stable))\b(?!\.)[^\n]*\n(.*?)(?=^## |\z)" -or -not $Matches[1].Trim()) { throw "The release notes are missing in CHANGELOG.md: $stable" }
# The app shows links as text, so links to commits go away, and of other links only the words stay.
$Matches[1].Trim() -replace ',? \(\[[^\]]+\]\([^)]+\)\)' -replace '\[([^\]]+)\]\([^)]+\)', '$1' -replace '\n{3,}', "`n`n"
