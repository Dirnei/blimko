# Makes the setup program and the update package from the programs that build.ps1 made.
#   -PackageId  Another name lets a test install the package next to the real Blimko.
param([Parameter(Mandatory)][string]$Programs, [Parameter(Mandatory)][string]$Version, [Parameter(Mandatory)][string]$Output, [string]$PackageId = 'Blimko')
$ErrorActionPreference = 'Stop'

# The package is the app, with the other programs in a folder of their own.
$content = Join-Path ([IO.Path]::GetTempPath()) "blimko-pack-$([guid]::NewGuid().ToString('N'))"
Push-Location $PSScriptRoot
try {
    Copy-Item "$Programs\app" $content -Recurse
    Copy-Item "$Programs\bin" "$content\bin" -Recurse
    dotnet tool restore
    if ($LASTEXITCODE -ne 0) { throw 'The tools could not be restored.' }
    dotnet vpk pack --packId $PackageId --packVersion $Version --packDir $content --mainExe BlimkoApp.exe --packTitle $PackageId --packAuthors Dirnei `
        --icon src\Blimko.Desktop\Icons\blimko.ico --shortcuts StartMenuRoot --delta None --noPortable --outputDir $Output
    if ($LASTEXITCODE -ne 0) { throw 'The package could not be made.' }
}
finally {
    Pop-Location
    Remove-Item $content -Recurse -Force -ErrorAction Ignore
}
