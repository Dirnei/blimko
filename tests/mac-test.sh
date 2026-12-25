#!/bin/sh
# Installs a build next to a real Blimko as the instance "lt", signs in with a key of software and uninstalls it again.
# Uses an own GPG folder. Needs GnuPG.
#   mac-test.sh PROGRAMS [NEWER]    Two outputs of build-unix.sh. With NEWER, both need the package ID Blimko-lt, and the
#                                   packages are tested too: the first start and the update.
set -u
B=$(cd "$1" && pwd) P="$HOME/Library/Application Support/Blimko-lt" failed=0
SOCK="$P/run/ssh.sock" cli="$P/bin/blimko"
[ ! -e "$P" ] || { echo "$P is left from another run. Look at it and remove it first."; exit 1; }
GNUPGHOME=$(mktemp -d /tmp/blimko-gpg.XXXXXX); export GNUPGHOME
ok() { name=$1; shift; if "$@" > /tmp/blimko-last 2>&1; then echo "ok     $name"; else echo "FAILED $name"; sed 's/^/         /' /tmp/blimko-last; failed=1; fi; }
within() { n=$(($1 * 5)); shift; until "$@"; do n=$((n - 1)); [ $n -gt 0 ] || return 1; sleep 0.2; done; }
asks() { SSH_AUTH_SOCK=$1 ssh-add -l | grep -q ED25519; }
running() { pgrep -f "$P/bin/blimko-bridge" > /dev/null; }
gone() { ! running && [ ! -e "$P" ] && ! ls "$HOME/Library/LaunchAgents" | grep -q blimko-lt; }
ends() { ! running; }

cp "$HOME/.zshrc" /tmp/blimko-zshrc 2> /dev/null
echo enable-ssh-support > "$GNUPGHOME/gpg-agent.conf"
gpg --quiet --batch --pinentry-mode loopback --passphrase '' --quick-gen-key test@example.invalid ed25519 sign never
gpg --list-secret-keys --with-colons --with-keygrip | sed -n 's/^grp:*\([0-9A-F]*\):/\1/p' > "$GNUPGHOME/sshcontrol"
launchctl setenv GNUPGHOME "$GNUPGHOME" # for the bridge, which launchd starts

# There may be no YubiKey. Test instances look into this folder instead.
usb() { (umask 077; mkdir -p "$P/data/test-usb/1-1"; echo 1050 > "$P/data/test-usb/1-1/idVendor"); }
usb

ok 'gpg-agent offers the key' asks "$(gpgconf --list-dirs agent-ssh-socket)"
ok 'install' sh -c "SSH_AUTH_SOCK= '$B/bin/blimko' install --instance lt < /dev/null"
ok 'serves the keys of gpg-agent' within 10 asks "$SOCK"
ok 'status' "$cli" status --instance lt
SSH_AUTH_SOCK=$SOCK "$cli" doctor --instance lt
pkill -9 -f "$P/bin/blimko-bridge"
ok 'back after it was killed' within 15 asks "$SOCK"
screencapture -x "$B/screen.png"
ok 'the app runs' within 10 pgrep -x BlimkoApp
ok 'stop' "$cli" stop --instance lt
sleep 5
ok 'stays stopped' ends
ok 'start' "$cli" start --instance lt
ok 'serves again' within 5 asks "$SOCK"
ok 'self-test of the PIN program' sh -c "printf 'GETPIN\nBYE\n' | '$P/bin/blimko-pin' --self-test | grep 83886179"
cat "$P/data/blimko.log"
ok 'uninstall' "$cli" uninstall --instance lt
ok 'nothing is left' within 5 gone
if [ -e /tmp/blimko-zshrc ]; then ok '.zshrc is as before' cmp /tmp/blimko-zshrc "$HOME/.zshrc"; else ok 'no .zshrc as before' test ! -e "$HOME/.zshrc"; fi

if [ $# -gt 1 ]; then
  N=$(cd "$2" && pwd) work=$(cd "$(mktemp -d /tmp/blimko-package.XXXXXX)" && pwd -P) # /tmp is a link
  app="$work/Blimko-lt.app"
  file() { ls "$1"/package/*-osx-full.nupkg; }
  version() { basename "$(file "$1")" | sed 's/.*-\([0-9.]*\)-osx.*/\1/'; }
  old=$(version "$B") new=$(version "$N")
  # Not installed, because the installer would start the app as the user's real Blimko.
  ok 'the installer contains the app' sh -c "pkgutil --expand-full '$B/package/Blimko-lt-osx-Setup.pkg' '$work/pkg' && mv \"\$(find '$work/pkg' -name Blimko-lt.app | head -n 1)\" '$app'"

  # The new version is published in a folder that only test instances look at, signed with a throwaway key.
  usb
  cat > "$work/publish.sh" <<F
set -e
umask 077
mkdir "$P/data/test-release"
cd "$P/data/test-release"
cp "$(file "$N")" .
echo '## Test' > notes.md
(echo "Blimko $new"; shasum -a 256 *.nupkg notes.md) > "$work/sums"
mv "$work/sums" checksums.txt
ssh-keygen -q -t ecdsa -b 256 -N '' -f "$work/key"
echo "release@blimko namespaces=\\"blimko-release\\" \$(cat "$work/key.pub")" > release-keys
ssh-keygen -q -Y sign -f "$work/key" -n blimko-release checksums.txt
echo '{"lookForUpdates":true,"notifications":false}' > ../settings.json
F
  ok 'publish a new version' sh "$work/publish.sh"
  is() { grep -qx "$1" "$P/bin/version"; }

  open -n -a "$app" --args --instance lt
  ok 'the first start installs the bridge' within 30 asks "$SOCK"
  ok "it is $old" is "$old"
  ok 'the app starts at sign-in' grep -q "$app/Contents/MacOS/BlimkoApp" "$HOME/Library/LaunchAgents/io.github.dirnei.blimko-lt.app.plist"
  sleep 1
  printf 'update\n' | nc -U "$P/run/app.sock" # the user presses "Update now"
  ok "the bridge is $new" within 90 is "$new"
  ok 'it serves' within 10 asks "$SOCK"
  ok 'the package is the new one' grep -qx "$new" "$app/Contents/MacOS/bin/version"
  ok 'the new app runs' within 15 pgrep -f "$app/Contents/MacOS/BlimkoApp"
  ok 'the settings were kept' grep '"notifications": *false' "$P/data/settings.json"
  cat "$P/data/blimko.log"
  ok 'uninstall names the package' sh -c "'$cli' uninstall --instance lt | grep '$app'"
  ok 'nothing but the package is left' within 5 gone
  rm -rf "$work"
fi

launchctl unsetenv GNUPGHOME
gpgconf --kill gpg-agent
rm -rf "$GNUPGHOME" /tmp/blimko-zshrc /tmp/blimko-last
exit $failed
