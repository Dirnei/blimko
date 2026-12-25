#!/bin/sh
# Builds all programs for the system it runs on, Linux or macOS. Used by build-linux.ps1 in a container and by the release
# on a Mac. Needs the .NET 10 SDK and clang.
#   build-unix.sh OUTPUT VERSION [PACKAGE_ID]    With PACKAGE_ID it also makes the package in OUTPUT/package.
set -eu
out=$1 version=$2 id=${3:-}
cd "$(dirname "$0")"
case "$(uname -s)" in Darwin) runtime=osx-arm64 lib=dylib ;; *) runtime=linux-x64 lib=so ;; esac
rm -rf "$out/bin" "$out/app" "$out/package"
mkdir -p "$out/bin"

dotnet msbuild publish.proj -t:Restore -v:q -nologo "-p:Version=$version" -p:Runtime=$runtime
dotnet msbuild publish.proj -t:Publish -m -v:m -nologo "-p:Version=$version" -p:Runtime=$runtime "-p:Into=$out"

# The name of a program decides what it does. The PIN window needs the same libraries as the app.
mv "$out/bin/Blimko.Cli" "$out/bin/blimko"
cp "$out/bin/blimko" "$out/bin/blimko-bridge"
cp "$out/app/BlimkoApp" "$out/bin/blimko-pin"
cp "$out/app/"lib*.$lib "$out/bin/"
echo "$version" > "$out/bin/version"
find "$out/bin" "$out/app" \( -name '*.dbg' -o -name '*.pdb' -o -name '*.dSYM' \) -prune -exec rm -rf {} +
dotnet=$(dirname "$(readlink -f "$(command -v dotnet)")")
for folder in bin app; do
  cp LICENSE "$out/$folder/LICENSE.txt"
  cp THIRD-PARTY-NOTICES.txt "$out/$folder/"
  cp "$dotnet/ThirdPartyNotices.txt" "$out/$folder/DOTNET-THIRD-PARTY-NOTICES.txt"
done
[ -n "$id" ] || exit 0

# The package is the app, with the other programs in a folder of their own.
content=$out/content
rm -rf "$content"
cp -R "$out/app" "$content"
cp -R "$out/bin" "$content/bin"
dotnet tool restore
if [ $runtime = osx-arm64 ]; then set -- --icon "$out/blimko.icns" --bundleId "io.github.dirnei.$(echo "$id" | tr 'A-Z' 'a-z')"; else set -- --icon assets/logo/blimko-ready.svg --categories Utility; fi
if [ $runtime = osx-arm64 ]; then
  # The icon in all the sizes that macOS wants.
  mkdir -p "$out/blimko.iconset"
  sips -s format png src/Blimko.Desktop/Icons/blimko.ico --out "$out/blimko.png" > /dev/null
  for size in 16 32 128 256; do sips -z $size $size "$out/blimko.png" --out "$out/blimko.iconset/icon_${size}x${size}.png" > /dev/null; done
  iconutil -c icns "$out/blimko.iconset" -o "$out/blimko.icns"
  rm -r "$out/blimko.iconset" "$out/blimko.png"
fi
dotnet vpk pack --packId "$id" --packVersion "$version" --packDir "$content" --mainExe BlimkoApp --packTitle "$id" --packAuthors Dirnei --delta None --outputDir "$out/package" "$@"
rm -rf "$content" "$out/blimko.icns"
