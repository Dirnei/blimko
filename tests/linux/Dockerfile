# A small Linux desktop without a screen: systemd, GnuPG, an SSH server and a window manager.
FROM debian:13
RUN apt-get update -qq && apt-get install -y -qq --no-install-recommends gnupg gpg-agent scdaemon pinentry-curses systemd dbus dbus-user-session \
    openssh-client openssh-server zsh python3 procps fuse3 libfuse2t64 xvfb xdotool x11-utils openbox imagemagick libnotify-bin fonts-dejavu-core fontconfig \
    libx11-6 libxext6 libxi6 libxrandr2 libxcursor1 libice6 libsm6 > /dev/null 2>&1 \
 && useradd -m -s /bin/bash tester && useradd -m other && rm -rf /var/lib/apt/lists/*
