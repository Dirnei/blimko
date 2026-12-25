# Builds all programs into .\publish. Needs the .NET 10 SDK, the C++ build tools of Visual Studio and Docker.
#   -Version      The version of all programs, 0.1.0 without it.
#   -LinuxHelper  An already built blimko-wsl, so that Docker is not needed.
#   -Package      Also makes the setup program and the update package in .\publish\package.
#   -PackageId    Another name lets a test install the package next to the real Blimko.
param([string]$Output = "$PSScriptRoot\publish", [string]$Version = '0.1.0', [string]$LinuxHelper, [switch]$Package, [string]$PackageId = 'Blimko')
$ErrorActionPreference = 'Stop'
if ($Version -notmatch '^\d+\.\d+\.\d+(-[a-z0-9.]+)?$') { throw "Not a version: $Version" }

# The native compiler looks for vswhere on the PATH, but Visual Studio does not put it there.
$env:PATH += ";${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer"

function Invoke-Checked([scriptblock]$Command) {
    & $Command
    if ($LASTEXITCODE -ne 0) { throw "Failed: $Command" }
}

if (Test-Path $Output) { Remove-Item $Output -Recurse -Force }
$Output = (New-Item $Output -ItemType Directory -Force).FullName
New-Item "$Output\bin" -ItemType Directory -Force | Out-Null

if ($LinuxHelper) { Copy-Item $LinuxHelper "$Output\bin\blimko-wsl" }
else {
    # This runs next to the Windows builds.
    $linux = Start-Job -ArgumentList $PSScriptRoot, "$Output\bin", $Version { param($Root, $Target, $Version) & "$Root\build-linux.ps1" -Output $Target -Version $Version }
}

Push-Location $PSScriptRoot
try {
    Invoke-Checked { dotnet msbuild publish.proj -t:Restore -v:q -nologo "-p:Version=$Version" }
    Invoke-Checked { dotnet msbuild publish.proj -t:Publish -m -v:m -nologo "-p:Version=$Version" "-p:Into=$Output/bin/" }
    # The name of the program decides what it does, see Blimko.Desktop.
    Rename-Item "$Output\bin\Blimko.Cli.exe" blimko.exe
    Rename-Item "$Output\bin\Blimko.Desktop.exe" blimko-bridge.exe
    Copy-Item "$Output\bin\blimko-bridge.exe" "$Output\bin\blimko-pin.exe"
    Invoke-Checked { dotnet publish src\Blimko.App -c Release -r win-x64 --self-contained -o "$Output\app" "-p:Version=$Version" }

    if ($linux) { Receive-Job $linux -Wait -AutoRemoveJob }
    if (-not (Test-Path "$Output\bin\blimko-wsl")) { throw 'The WSL helper is missing.' }

    Get-ChildItem $Output -Recurse -Include *.pdb, *.dbg | Remove-Item
    $dotnet = Split-Path (Get-Command dotnet).Source
    foreach ($folder in "$Output\bin", "$Output\app") {
        Copy-Item LICENSE "$folder\LICENSE.txt"
        Copy-Item THIRD-PARTY-NOTICES.txt $folder
        Copy-Item "$dotnet\ThirdPartyNotices.txt" "$folder\DOTNET-THIRD-PARTY-NOTICES.txt"
    }

    if ($Package) {
        # The package is the app, with the other programs in a folder of their own.
        Copy-Item "$Output\app" "$Output\content" -Recurse
        Copy-Item "$Output\bin" "$Output\content\bin" -Recurse
        Invoke-Checked { dotnet tool restore }
        Invoke-Checked {
            dotnet vpk pack --packId $PackageId --packVersion $Version --packDir "$Output\content" --mainExe BlimkoApp.exe --packTitle $PackageId --packAuthors Dirnei `
                --icon src\Blimko.App\Icons\blimko.ico --shortcuts StartMenuRoot --delta None --noPortable --outputDir "$Output\package"
        }
        Remove-Item "$Output\content" -Recurse
    }
}
finally { Pop-Location }
Write-Host "Done: $Output"
