#!/bin/sh
# Installs a build next to a real Blimko as the instance "lt", signs in with a key of software and uninstalls it again.
# Uses an own GPG folder. Needs GnuPG.
#   mac-test.sh PROGRAMS    The output of build-unix.sh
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

launchctl unsetenv GNUPGHOME
gpgconf --kill gpg-agent
rm -rf "$GNUPGHOME" /tmp/blimko-zshrc /tmp/blimko-last
exit $failed
