. "$(dirname "$0")/lib.sh"
key ''
t "printf 'alias a=b' > .zshrc; cp .bashrc /tmp/bashrc; cp .zshrc /tmp/zshrc"

ok 'without systemd it says so' sh -c "runuser -u tester -- env -i HOME=/home/tester PATH=/usr/bin:/bin $B/bin/blimko install --instance lt | grep -i systemd"
ok '... and changes nothing' sh -c "! test -e $P/bin && cmp /tmp/bashrc /home/tester/.bashrc"
ok 'install' t "$B/bin/blimko install --instance lt < /dev/null"
ok 'serves the keys of gpg-agent' serves
ok 'the same answer as gpg-agent' t "cmp <(SSH_AUTH_SOCK=$SOCK ssh-add -L) <(SSH_AUTH_SOCK=$RUN/gnupg/S.gpg-agent.ssh ssh-add -L)"
ok 'new shells use it' t "bash -ic 'echo \$SSH_AUTH_SOCK' 2>/dev/null | grep -qx $SOCK && zsh -ic 'echo \$SSH_AUTH_SOCK' | grep -qx $SOCK"
ok 'with one line in each shell file' sh -c 'for f in bashrc zshrc; do [ $(grep -c . /home/tester/.$f) = $(($(grep -c . /tmp/$f) + 1)) ] || exit 1; done; tail -n 1 /home/tester/.zshrc'
t "mv $P/env.sh /tmp/env.sh"
ok 'the line does nothing without its file' t "[ \"\$(bash -ic 'echo \$?:\$SSH_AUTH_SOCK' 2>/dev/null)\" = 0: ] && [ \"\$(zsh -ic 'echo \$?:\$SSH_AUTH_SOCK' 2>&1)\" = 0: ]"
t "mv /tmp/env.sh $P/env.sh"
ok 'a shell from another PC does not' t "! SSH_CONNECTION=x bash -ic 'echo \$SSH_AUTH_SOCK' 2>/dev/null | grep -qx $SOCK"
ok 'login' login
ok 'the activity names program, server and user' sh -c "tail -n 1 $P/data/activity* | tee /tmp/a | grep ssh && grep localhost /tmp/a && grep tester /tmp/a"
ok 'another user cannot connect' sh -c "runuser -u other -- python3 -c 'import socket; socket.socket(socket.AF_UNIX).connect(\"$SOCK\")' 2>&1 | grep Permission"
ok 'a second bridge does not start' t "timeout 5 $P/bin/blimko-bridge --instance lt; [ \$? != 124 ]"
ok 'the first one still serves' serves

ok 'status' t "SSH_AUTH_SOCK=$SOCK $P/bin/blimko status --instance lt"
t "SSH_AUTH_SOCK=$SOCK $P/bin/blimko doctor --instance lt" > /tmp/doctor; cat /tmp/doctor
ok 'doctor finds no problem' grep 'No problems found' /tmp/doctor
ok 'doctor does not mention Windows' sh -c '! grep -iE "windows|putty|wsl|\.exe|gpg4win" /tmp/doctor'

ok 'stop' t "$P/bin/blimko stop --instance lt"
sleep 5
ok 'stays stopped' not running
ok 'start' t "$P/bin/blimko start --instance lt"
ok 'serves again' within 5 serves
t "$P/bin/blimko stop --instance lt" > /dev/null
pkill -u tester -f 'systemd --user'; within 10 sh -c '! pgrep -u tester systemd > /dev/null'; rm -rf $RUN/*
start_systemd
ok 'back after signing in again' within 10 serves

ok 'uninstall' t "$P/bin/blimko uninstall --instance lt"
ok 'the shell files are as before' sh -c 'cmp /tmp/bashrc /home/tester/.bashrc && cmp /tmp/zshrc /home/tester/.zshrc'
ok 'nothing is left' sh -c "! find /home/tester $RUN -iname '*blimko*' | grep . && ! pgrep -u tester blimko"
ok 'install next to another agent' sh -c "runuser -u tester -- env HOME=/home/tester XDG_RUNTIME_DIR=$RUN SSH_AUTH_SOCK=/tmp/other $B/bin/blimko install --instance lt < /dev/null | grep 'stays as it is'"
ok '... which stays' cmp /tmp/bashrc /home/tester/.bashrc
ok 'uninstall again' t "$P/bin/blimko uninstall --instance lt"
exit $failed
