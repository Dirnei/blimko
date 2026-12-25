# Ubuntu 20.04 has glibc 2.31 like Debian 11, so the result also runs on every newer system.
FROM ubuntu:20.04
RUN apt-get update && apt-get install -y --no-install-recommends ca-certificates curl clang zlib1g-dev libicu66 squashfs-tools \
 && rm -rf /var/lib/apt/lists/*
RUN curl -fsSL https://dot.net/v1/dotnet-install.sh -o /tmp/i.sh && bash /tmp/i.sh --channel 10.0 --install-dir /opt/dotnet
ENV PATH=/opt/dotnet:$PATH DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
