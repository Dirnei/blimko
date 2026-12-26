. "$(dirname "$0")/lib.sh"
key ''
t "$B/bin/blimko install --instance lt < /dev/null" > /dev/null
ok 'login' login
pkill -9 -u tester -f $P/bin/blimko-bridge
ok 'back after it was killed' within 10 serves
t "gpgconf --kill gpg-agent"
ok 'login after gpg-agent was ended' login
pkill -STOP -u tester gpg-agent
ok 'says that gpg-agent is stuck' sh -c "runuser -u tester -- env SSH_AUTH_SOCK=$SOCK timeout 13 ssh-add -l > /dev/null; python3 /tests/ask.py $P/run/control.sock state | grep -i notanswering"
python3 /tests/ask.py $P/run/control.sock repair > /dev/null
ok 'login after "Restart GPG agent"' login
rm -r $P/data/test-usb/1-1
ok 'notices that the key was removed' within 6 sh -c "! runuser -u tester -- env HOME=/home/tester $P/bin/blimko status --instance lt | tee /tmp/last2 | grep -q 'plugged in'"
t "mkdir $P/data/test-usb/1-1 && echo 1050 > $P/data/test-usb/1-1/idVendor"

# Debian and Ubuntu do not install scdaemon together with GnuPG.
says() { t "$P/bin/blimko $1 --instance lt" | tee /tmp/last2 | grep "$2"; }
mv /usr/lib/gnupg/scdaemon /tmp/scdaemon
ok 'says that scdaemon is missing' within 10 says status 'Install the package scdaemon'
ok 'doctor says it too' says doctor 'Install the package scdaemon'
mv /tmp/scdaemon /usr/lib/gnupg/scdaemon
ok 'and notices when it is there' within 3 not says status scdaemon
ok 'login without a restart' login

cp $P/data/*.log /results/ 2> /dev/null
exit $failed
