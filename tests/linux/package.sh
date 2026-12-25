. "$(dirname "$0")/lib.sh"
key ''
version() { basename "$1"/*-full.nupkg | sed 's/.*-\([0-9.]*\)-linux.*/\1/'; }
old=$(version /blimko/test-old) new=$(version /blimko/test-new)
app=/home/tester/Downloads/Blimko.AppImage
t "mkdir Downloads && cp /blimko/test-old/*.AppImage $app && chmod +x $app && cp .bashrc /tmp/bashrc"
start_desktop
DESKTOP="$DESKTOP SSH_AUTH_SOCK=/tmp/other"

# The new version is published in a folder that only test instances look at, signed with a throwaway key.
cat > /tmp/publish.sh <<E
set -e
mkdir $P/data/test-release
cd $P/data/test-release
cp /blimko/test-new/*-full.nupkg .
echo '## Test' > notes.md
(echo "Blimko $new"; sha256sum *.nupkg notes.md) > /tmp/sums
mv /tmp/sums checksums.txt
ssh-keygen -q -t ecdsa -b 256 -N '' -f /tmp/key
echo "release@blimko namespaces=\"blimko-release\" \$(cat /tmp/key.pub)" > release-keys
ssh-keygen -q -Y sign -f /tmp/key -n blimko-release checksums.txt
echo '{"lookForUpdates":true,"notifications":false}' > ../settings.json
E
ok 'publish a new version' t 'bash /tmp/publish.sh'

t "setsid $app --instance lt > /tmp/app 2>&1 &"
ok 'the first start installs the bridge' within 20 serves
[ $failed = 0 ] || { echo 'The app says:'; ls -l /dev/fuse; head -n 40 /tmp/app; exit 1; }
ok "it is $old" grep -qx "$old" $P/bin/version
ok 'the app shows its window' within 10 t "xdotool search --onlyvisible --name '^Blimko\$' | grep ."
ok 'it starts at sign-in' t "systemctl --user is-enabled blimko-lt.service && grep $app .config/autostart/blimko-lt.desktop"
ok 'the other agent stays' cmp /tmp/bashrc /home/tester/.bashrc
ok 'login' login
sleep 1

# The user presses "Update now"
sha256sum < $app > /tmp/before
cat > /tmp/watch.sh <<E
while sleep 0.05; do SSH_AUTH_SOCK=$SOCK timeout 1 ssh-add -l > /dev/null 2>&1 && date +%s%3N; done
E
t 'bash /tmp/watch.sh' > /tmp/times &
runuser -u tester -- python3 -c "import socket; s = socket.socket(socket.AF_UNIX); s.connect('$P/run/app.sock'); s.sendall(b'update\n')"
ok "the bridge is $new" within 60 grep -qx "$new" $P/bin/version
ok 'it serves' within 10 serves
sleep 1; pkill -u tester -f watch.sh
gap=$(awk 'NR > 1 && $1 - l > m { m = $1 - l } { l = $1 } END { print m }' /tmp/times)
ok "SSH was away for $gap ms" test "$gap" -lt 10000
sha256sum < $app > /tmp/after
ok 'the AppImage was replaced' not cmp /tmp/before /tmp/after
ok 'the new app runs' within 10 app
ok 'the other agent still stays' cmp /tmp/bashrc /home/tester/.bashrc
ok 'the settings were kept' grep '"notifications": *false' $P/data/settings.json
cp $P/data/blimko.log /results/package.log; cp /tmp/app /results/package-app.log

ok 'uninstall names the package' t "$P/bin/blimko uninstall --instance lt | grep $app"
find /home/tester -iname '*blimko*' > /tmp/left
ok 'only the package is left' sh -c "cat /tmp/left; echo $app | cmp - /tmp/left && ! pgrep -u tester -i blimko"
exit $failed
