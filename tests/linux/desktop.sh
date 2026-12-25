. "$(dirname "$0")/lib.sh"
SECRET=Correct-Horse-7
key $SECRET
t "gpgconf --kill gpg-agent; gpg-connect-agent /bye" > /dev/null  # started before the desktop, and knows no password
start_desktop
DESKTOP="$DESKTOP GNUPGHOME=/home/tester/.gnupg"  # a test instance only changes GnuPG's settings when the folder is named
picture() { sleep 0.7; t "import -window root /tmp/$1.png" && cp /tmp/$1.png /results/; }
window() { t "xdotool search --onlyvisible --name '^$1\$'" 2> /dev/null | tail -n 1 | grep .; }
pin_window() { t "xdotool search --onlyvisible --class '^blimko-pin\$'" 2> /dev/null | grep .; }
press() { t "xdotool $*"; }

ok 'install' t "$B/bin/blimko install --instance lt < /dev/null"
ok 'the app runs' within 10 app
sleep 2
ok 'without a window' not window 'Blimko'
t "$P/app/BlimkoApp --instance lt > /tmp/second 2>&1" & second=$!
ok 'a second start shows it' within 10 window 'Blimko'
ok '... and ends' within 5 not kill -0 $second
picture status
ok 'only one app' sh -c '[ $(pgrep -u tester -x BlimkoApp | wc -l) = 1 ]'

page() { press search --name "'^Blimko\$'" windowactivate --sync mousemove --window %1 $1 24 click 1; sleep 0.5; }
pin_switch() { press search --name "'^Blimko\$'" windowactivate --sync mousemove --window %1 609 186 click 1; }
page 235
picture settings
t "echo '# mine' > .gnupg/gpg-agent.conf"
pin_switch
ok 'the setting names the PIN program' within 10 grep -qx "pinentry-program $P/bin/blimko-pin" /home/tester/.gnupg/gpg-agent.conf
page 40
login 30 & login=$!
ok 'the PIN window opens' within 15 pin_window
picture pin
press type --delay 40 $SECRET
picture pin-typed
press key Return
ok 'login with the password' wait $login
page 143
picture activity
t "gpgconf --reload gpg-agent"
login 30 & login=$!
within 15 pin_window > /dev/null
press key Escape
ok 'no login after Cancel' not wait $login

# The original program answers when Blimko has no window.
cat > /usr/local/bin/fake-pinentry <<F
#!/bin/sh
echo OK; while read -r c rest; do case \$c in GETPIN) echo "D $SECRET"; echo OK; touch /tmp/original ;; BYE) echo OK; exit ;; *) echo OK ;; esac; done
F
chmod +x /usr/local/bin/fake-pinentry; ln -sf /usr/local/bin/fake-pinentry /usr/bin/pinentry
ok 'self-test of the PIN program' t "timeout 10 $P/bin/blimko-pin --self-test <<< \$'GETPIN\nBYE' | grep 'ERR 83886179'"
ok 'the original without a display' t "env -u DISPLAY timeout 10 $P/bin/blimko-pin <<< \$'GETPIN\nBYE' | grep $SECRET && test -e /tmp/original"
ok 'the original without a working display' t "DISPLAY=:99 timeout 10 $P/bin/blimko-pin <<< \$'GETPIN\nBYE' | grep $SECRET"

# Nothing of the password may stay in the memory of the PIN program.
t "mkfifo /tmp/in; $P/bin/blimko-pin < /tmp/in > /tmp/out & exec 3> /tmp/in; echo GETPIN >&3; sleep 8; echo BYE >&3" & talk=$!
within 5 pin_window > /dev/null
press type --delay 40 $SECRET; sleep 0.3
pid=$(pgrep -u tester -x blimko-pin)
python3 /tests/memory.py $pid $SECRET > /tmp/open
press key Return; sleep 1
ok 'gives the password to gpg-agent' grep $SECRET /tmp/out
python3 /tests/memory.py $pid $SECRET > /tmp/closed
ok 'the search finds it while the window is open' grep -v '^0 ' /tmp/open
ok 'nothing of it stays in memory' grep '^0 ' /tmp/closed
wait $talk

page 235; pin_switch
ok 'switched off, the file is as before' within 10 sh -c "[ \"\$(cat /home/tester/.gnupg/gpg-agent.conf)\" = '# mine' ]"

ok 'stop' t "$P/bin/blimko stop --instance lt"
ok 'the app ended' not app
ok 'uninstall' t "$P/bin/blimko uninstall --instance lt"
cp $P/data/*.log /results/ 2> /dev/null
exit $failed
