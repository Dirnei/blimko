# Builds the WSL helper in Docker, on an old Linux, so that it runs on newer ones too. Also runs on Linux itself.
param([Parameter(Mandatory)][string]$Output, [string]$Version = '0.1.0')
$ErrorActionPreference = 'Stop'
if ($Version -notmatch '^\d+\.\d+\.\d+(-[a-z0-9.]+)?$') { throw "Not a version: $Version" }
$Output = (New-Item $Output -ItemType Directory -Force).FullName

docker build -q -t blimko-linux-build "$PSScriptRoot/src/Blimko.Cli"
if ($LASTEXITCODE -ne 0) { throw 'The Linux build image could not be created.' }
$script = 'mkdir /b && cd /repo && tar c --exclude=bin --exclude=obj Directory.Build.props release-keys src | tar x -C /b && cd /b && ' +
    "dotnet publish src/Blimko.Cli -c Release -r linux-x64 -p:Version=$Version -o /tmp/out && cp /tmp/out/Blimko.Cli /out/blimko-wsl"
docker run --rm -v "${PSScriptRoot}:/repo:ro" -v "${Output}:/out" -v blimko-nuget:/root/.nuget blimko-linux-build sh -c $script
if ($LASTEXITCODE -ne 0) { throw 'The WSL helper could not be built.' }
