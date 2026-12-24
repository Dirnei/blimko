# Builds all programs into .\publish. Needs the .NET 10 SDK, the C++ build tools of Visual Studio and Docker.
param([string]$Output = "$PSScriptRoot\publish")
$ErrorActionPreference = 'Stop'

# The native compiler looks for vswhere on the PATH, but Visual Studio does not put it there.
$env:PATH += ";${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer"

function Invoke-Checked([scriptblock]$Command) {
    & $Command
    if ($LASTEXITCODE -ne 0) { throw "Failed: $Command" }
}

if (Test-Path $Output) { Remove-Item $Output -Recurse -Force }

New-Item "$Output\bin" -ItemType Directory -Force | Out-Null

# The WSL helper is built on an old Linux, so that it runs on newer ones too. This runs next to the Windows builds.
$linux = Start-Job -ArgumentList $PSScriptRoot, $Output {
    param($Root, $Output)
    docker build -q -t blimko-linux-build "$Root\src\Blimko.Wsl" 2>&1
    if ($LASTEXITCODE -ne 0) { throw 'The Linux build image could not be created.' }
    $script = 'mkdir /b && cd /repo && tar c --exclude=bin --exclude=obj Directory.Build.props src | tar x -C /b && cd /b && dotnet publish src/Blimko.Wsl -c Release -r linux-x64 -o /tmp/out && cp /tmp/out/blimko-wsl /out/'
    docker run --rm -v "${Root}:/repo:ro" -v "$Output\bin:/out" -v blimko-nuget:/root/.nuget blimko-linux-build sh -c $script 2>&1
    if ($LASTEXITCODE -ne 0) { throw 'The WSL helper could not be built.' }
}

foreach ($p in 'Bridge', 'Cli', 'Pin') {
    Invoke-Checked { dotnet publish "$PSScriptRoot\src\Blimko.$p" -c Release -r win-x64 -o "$Output\bin" }
}
Invoke-Checked { dotnet publish "$PSScriptRoot\src\Blimko.App" -c Release -r win-x64 --self-contained -o "$Output\app" }

Receive-Job $linux -Wait -AutoRemoveJob
if (-not (Test-Path "$Output\bin\blimko-wsl")) { throw 'The WSL helper is missing.' }

Get-ChildItem $Output -Recurse -Include *.pdb, *.dbg | Remove-Item
Write-Host "Done: $Output"
