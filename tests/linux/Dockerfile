# A small Linux desktop without a screen: systemd, GnuPG, an SSH server and a window manager.
# fusermount3 is moved because the AppArmor rules of an Ubuntu around the container apply to its usual path in here too.
FROM debian:13
RUN apt-get update -qq && apt-get install -y -qq --no-install-recommends gnupg gpg-agent scdaemon pinentry-curses systemd dbus dbus-user-session \
    openssh-client openssh-server zsh python3 procps fuse3 libfuse2t64 xvfb xdotool x11-utils openbox imagemagick libnotify-bin fonts-dejavu-core fontconfig \
    libx11-6 libxext6 libxi6 libxrandr2 libxcursor1 libice6 libsm6 > /dev/null 2>&1 \
 && mv /usr/bin/fusermount3 /usr/local/bin/ && ln -s /usr/local/bin/fusermount3 /usr/bin/fusermount3 \
 && useradd -m -s /bin/bash tester && useradd -m other && rm -rf /var/lib/apt/lists/*
