# Used by the tests in this folder, which run as root inside of the container. Everything Blimko does runs as "tester".
set -u
export LC_ALL=C.UTF-8
P=/home/tester/.local/share/blimko-lt RUN=/run/user/1000 DESKTOP=
SOCK=$P/run/ssh.sock
failed=0

t() { # as tester, in a session like after signing in
  runuser -u tester -- env -i HOME=/home/tester USER=tester LANG=C.UTF-8 PATH=/usr/local/bin:/usr/bin:/bin XDG_RUNTIME_DIR=$RUN DBUS_SESSION_BUS_ADDRESS=unix:path=$RUN/bus $DESKTOP bash -c "cd; $1"
}
ok() { # NAME COMMAND...
  local name=$1; shift
  if "$@" > /tmp/last 2>&1; then echo "ok     $name"; else echo "FAILED $name"; tail -n 15 /tmp/last | sed 's/^/         /'; failed=1; fi
}
within() { # SECONDS COMMAND...
  local end=$((SECONDS + $1)); shift
  until "$@"; do [ $SECONDS -ge $end ] && return 1; sleep 0.2; done
}
not() { ! "$@"; }
serves() { t "SSH_AUTH_SOCK=$SOCK timeout 5 ssh-add -l" | grep -q ED25519; }
login() { t "SSH_AUTH_SOCK=$SOCK timeout ${1:-20} ssh -o BatchMode=yes -o LogLevel=ERROR -o StrictHostKeyChecking=accept-new tester@localhost echo signed-in" | grep -q signed-in; }
running() { pgrep -u tester -f "$P/bin/blimko-bridge" > /dev/null; }
app() { pgrep -u tester -x BlimkoApp > /dev/null; }

start_systemd() {
  setsid runuser -u tester -- env -i HOME=/home/tester USER=tester LANG=C.UTF-8 PATH=/usr/local/bin:/usr/bin:/bin XDG_RUNTIME_DIR=$RUN DBUS_SESSION_BUS_ADDRESS=unix:path=$RUN/bus /usr/lib/systemd/systemd --user > /tmp/systemd.log 2>&1 &
  within 15 sh -c "[ -S $RUN/bus ] && [ -S $RUN/gnupg/S.gpg-agent.ssh ]"
}
start_desktop() {
  runuser -u tester -- Xvfb :7 -screen 0 1100x900x24 > /dev/null 2>&1 &
  within 10 test -S /tmp/.X11-unix/X7
  DESKTOP="DISPLAY=:7"
  t "openbox > /dev/null 2>&1 &"
}
key() { # makes a key of software with this password, or without one
  t "gpg --quiet --batch --pinentry-mode loopback --passphrase '$1' --quick-gen-key test@example.invalid ed25519 sign never" > /dev/null 2>&1
  t "gpg --list-secret-keys --with-colons --with-keygrip 2> /dev/null | sed -n 's/^grp:*\([0-9A-F]*\):/\1/p' > ~/.gnupg/sshcontrol; mkdir -p -m 700 ~/.ssh; SSH_AUTH_SOCK=$RUN/gnupg/S.gpg-agent.ssh ssh-add -L > ~/.ssh/authorized_keys"
}

chmod 666 /dev/fuse 2> /dev/null # as on a desktop, for the AppImage
# systemd wants control groups of its own.
mount -t cgroup2 none /sys/fs/cgroup 2> /dev/null
mkdir -p $RUN /run/systemd/system /run/sshd /sys/fs/cgroup/user/init
chown tester $RUN; chmod 700 $RUN
echo $$ > /sys/fs/cgroup/user/init/cgroup.procs
chown -R tester /sys/fs/cgroup/user
mkdir -p -m 700 /home/tester/.gnupg; chown tester /home/tester/.gnupg
ssh-keygen -A > /dev/null; /usr/sbin/sshd
start_systemd
# Looks like a YubiKey. The bridge of a test instance reads this folder and not the real one.
t "mkdir -p $P/data/test-usb/1-1 && echo 1050 > $P/data/test-usb/1-1/idVendor"
# The files come from another computer, where they may have lost the right to run.
mkdir /opt/blimko; cp -r /blimko/bin /blimko/app /opt/blimko/; chmod -R a+rX /opt/blimko; chmod +x /opt/blimko/bin/blimko* /opt/blimko/app/BlimkoApp 2> /dev/null
B=/opt/blimko
