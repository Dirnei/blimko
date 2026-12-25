# Builds everything for Linux in Docker, on an old Linux, so that it runs on newer ones too. Also runs on Linux itself.
# "bin" in the output has the programs and "app" the app.
#   -HelperOnly  Builds only blimko-wsl, the helper for WSL.
#   -Package     Also makes the AppImage and the update package in "package", and the same for tests in "test-old" and "test-new".
param([Parameter(Mandatory)][string]$Output, [string]$Version = '0.1.0', [switch]$HelperOnly, [switch]$Package)
$ErrorActionPreference = 'Stop'
if ($Version -notmatch '^\d+\.\d+\.\d+(-[a-z0-9.]+)?$') { throw "Not a version: $Version" }
$Output = (New-Item $Output -ItemType Directory -Force).FullName

docker build -q -t blimko-linux-build "$PSScriptRoot/src/Blimko.Cli"
if ($LASTEXITCODE -ne 0) { throw 'The Linux build image could not be created.' }
$script = 'mkdir /b && cd /repo && tar c --exclude=bin --exclude=obj Directory.Build.props dotnet-tools.json publish.proj build-unix.sh LICENSE THIRD-PARTY-NOTICES.txt release-keys assets src | tar x -C /b && cd /b && ' +
    $(if ($HelperOnly) { "dotnet publish src/Blimko.Cli -c Release -r linux-x64 -p:Version=$Version -o /tmp/out && cp /tmp/out/Blimko.Cli /out/blimko-wsl" }
      else { "sh build-unix.sh /tmp/out $Version $(if ($Package) { 'packages' }) && cp -r /tmp/out/* /out/" })
docker run --rm -v "${PSScriptRoot}:/repo:ro" -v "${Output}:/out" -v blimko-nuget:/root/.nuget blimko-linux-build sh -c $script
if ($LASTEXITCODE -ne 0) { throw 'The Linux programs could not be built.' }
exit 0
