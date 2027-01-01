# Stage 1: base (Debugger attaches here)
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS base
WORKDIR /app
EXPOSE 8080
# Install jellyfin-ffmpeg7 instead of Debian's stock ffmpeg. Jellyfin's
# build ships --enable-cuda-llvm + their tonemap_cuda filter, which
# does HDR→SDR tonemap directly on the GPU via plain CUDA — no Vulkan
# or OpenCL ICD needed. This works identically on Linux/Unraid AND
# WSL2/Docker Desktop because the WSL2 NVIDIA driver does pass CUDA
# (and NVENC/NVDEC) through to the container, it just doesn't pass
# Vulkan/OpenCL. The vanilla Debian ffmpeg has neither tonemap_cuda
# nor a working CUDA-LLVM build, so the HDR tonemap step was pinned
# to CPU on the old toolchain.
#
# We also keep libvulkan1 + ocl-icd-libopencl1 (and their ICD JSON
# files) so the existing libplacebo / tonemap_opencl filter chains
# still work IF anyone wants to use them on a host where Vulkan or
# OpenCL ARE exposed (bare-metal Linux + Unraid with capabilities
# [gpu, video, compute, graphics]). On WSL2 those loaders are present
# but find no platform — harmless, ffmpeg just doesn't pick them.
#
# The /usr/local/bin symlinks keep `Process.Start("ffmpeg", ...)` from
# C# working without any code change: the jellyfin binary sits at
# /usr/lib/jellyfin-ffmpeg/ffmpeg, the symlink puts it earlier on PATH.
# Step 1: runtime libraries Vora needs at all times. These are in the
# default repo of every Debian / Ubuntu base, so this layer never fails.
RUN apt-get update && apt-get install -y --no-install-recommends \
        libvulkan1 \
        ocl-icd-libopencl1 \
        gnupg \
        curl \
        gosu \
        libchromaprint-tools \
        ca-certificates \
        espeak-ng \
        tzdata \
        tzdata-legacy && \
    rm -rf /var/lib/apt/lists/*

# Step 2: comskip (optional). Lives in `contrib` on bookworm and isn't
# even packaged on some newer distros — install best-effort and keep
# going rather than failing the whole image build over a quality-of-
# life tool the API doesn't strictly need.
RUN apt-get update && \
    (apt-get install -y --no-install-recommends comskip || echo "comskip unavailable in this distro; continuing without it") && \
    rm -rf /var/lib/apt/lists/*

# Step 3: jellyfin-ffmpeg7. We source /etc/os-release so the same
# Dockerfile works whether the base image rolls forward from bookworm
# to trixie to noble — apt sources line is built from $ID and
# $VERSION_CODENAME instead of being pinned. Then we symlink the
# binaries into /usr/local/bin so existing `Process.Start("ffmpeg")`
# C# code resolves to the jellyfin build without any code change.
RUN . /etc/os-release && \
    mkdir -p /etc/apt/keyrings && \
    curl -fsSL https://repo.jellyfin.org/jellyfin_team.gpg.key | gpg --dearmor -o /etc/apt/keyrings/jellyfin.gpg && \
    echo "deb [signed-by=/etc/apt/keyrings/jellyfin.gpg] https://repo.jellyfin.org/${ID} ${VERSION_CODENAME} main" > /etc/apt/sources.list.d/jellyfin.list && \
    apt-get update && \
    apt-get install -y --no-install-recommends jellyfin-ffmpeg7 && \
    ln -sf /usr/lib/jellyfin-ffmpeg/ffmpeg /usr/local/bin/ffmpeg && \
    ln -sf /usr/lib/jellyfin-ffmpeg/ffprobe /usr/local/bin/ffprobe && \
    rm -rf /var/lib/apt/lists/*

# Step 3b: dovi_tool, which rewrites Dolby Vision profile 7 RPUs as
# profile 8.1 for players that show 8.1 but not 7. A static musl build,
# pinned by version and SHA-256 for each architecture the image is built for.
ARG TARGETARCH
ARG DOVI_TOOL_VERSION=2.3.4
RUN case "$TARGETARCH" in \
        amd64) arch=x86_64; sha=1844258e13c26607b32224bf1fa82b595d3b35949f5467405fda560daad32b3f ;; \
        arm64) arch=aarch64; sha=b4f22a7db56954efe4ed8d02276d0f991799e84602f3584711be6c9df950cb15 ;; \
        *) echo "No dovi_tool build for $TARGETARCH" >&2; exit 1 ;; \
    esac && \
    curl -fsSL -o /tmp/dovi_tool.tar.gz "https://github.com/quietvoid/dovi_tool/releases/download/${DOVI_TOOL_VERSION}/dovi_tool-${DOVI_TOOL_VERSION}-${arch}-unknown-linux-musl.tar.gz" && \
    echo "${sha}  /tmp/dovi_tool.tar.gz" | sha256sum -c - && \
    tar -xzf /tmp/dovi_tool.tar.gz -C /usr/local/bin ./dovi_tool && \
    mkdir -p /usr/share/doc/dovi_tool && \
    curl -fsSL -o /usr/share/doc/dovi_tool/LICENSE "https://raw.githubusercontent.com/quietvoid/dovi_tool/${DOVI_TOOL_VERSION}/LICENSE" && \
    rm /tmp/dovi_tool.tar.gz && \
    dovi_tool --version

# Step 4: ICD JSON files that point the OpenCL loader + Vulkan loader
# at the NVIDIA driver libraries. The libraries themselves
# (libnvidia-opencl.so.1, libGLX_nvidia.so.0) are mounted into the
# container by the NVIDIA Container Toolkit when the right
# capabilities are requested in compose ([gpu, video, compute,
# graphics]). On WSL2 those mounts don't happen, but the JSON files
# are harmless — ffmpeg's tonemap_cuda path doesn't use either ICD.
RUN mkdir -p /etc/OpenCL/vendors /etc/vulkan/icd.d /usr/share/vulkan/icd.d && \
    echo "libnvidia-opencl.so.1" > /etc/OpenCL/vendors/nvidia.icd && \
    printf '%s\n' \
        '{' \
        '    "file_format_version" : "1.0.0",' \
        '    "ICD": {' \
        '        "library_path": "libGLX_nvidia.so.0",' \
        '        "api_version" : "1.3.289"' \
        '    }' \
        '}' > /usr/share/vulkan/icd.d/nvidia_icd.json

# Stage 2: build (Compiles the C# code)
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS build
# The release tag and commit the image was built from. Defaulted in
# Directory.Build.props so a local `docker build` still works; the deploy
# workflows pass the real values so the running server can report them.
ARG VORA_VERSION=
ARG VORA_COMMIT=
# MSBuild reads environment variables as properties. Left empty, the
# conditioned defaults in Directory.Build.props win, so a plain
# `docker build` still produces a sensibly versioned image.
ENV Version=$VORA_VERSION
ENV SourceRevisionId=$VORA_COMMIT
WORKDIR /src
# Copy project files for caching
COPY ["src/Vora.Api/Vora.Api.csproj", "src/Vora.Api/"]
COPY ["src/Vora.Application/Vora.Application.csproj", "src/Vora.Application/"]
COPY ["src/Vora.Domain/Vora.Domain.csproj", "src/Vora.Domain/"]
COPY ["src/Vora.Infrastructure/Vora.Infrastructure.csproj", "src/Vora.Infrastructure/"]
COPY ["src/Vora.Transcoding/Vora.Transcoding.csproj", "src/Vora.Transcoding/"]
RUN dotnet restore "src/Vora.Api/Vora.Api.csproj"

# Copy the entire source tree
COPY . .
WORKDIR "/src/src/Vora.Api"
# ImageSharp checks its licence when compiling a Release build. The deploy
# workflows pass it as a build secret, mounted where Directory.Build.props
# looks, so it never lands in a layer; a local build uses a gitignored
# sixlabors.lic at the repo root instead.
RUN --mount=type=secret,id=sixlabors_license,target=/src/sixlabors.lic     dotnet build "Vora.Api.csproj" -c Release -o /app/build

# Stage 3: publish
FROM build AS publish
RUN --mount=type=secret,id=sixlabors_license,target=/src/sixlabors.lic     dotnet publish "Vora.Api.csproj" -c Release -o /app/publish /p:UseAppHost=false

# Stage 4: ui-build (React)
FROM --platform=$BUILDPLATFORM node:20 AS ui-build
WORKDIR /ui-src
COPY ["src/Vora.Web/package.json", "src/Vora.Web/package-lock.json*", "./"]
RUN npm install
COPY src/Vora.Web/ .
RUN npm run build

# The speech program, in both images: the server and a worker can listen.
FROM base AS speech
# whisper.cpp, which listens to an audiobook so its e-book can be read along.
# Only the program and its libraries, pinned like dovi_tool above. The speech
# model is downloaded by the server the first time it is needed.
ARG TARGETARCH
ARG WHISPER_VERSION=b5907
RUN case "$TARGETARCH" in \
        amd64) arch=x64; sha=a6199027fe5b4239c84171d2bca4c0ff44ec86a515494d5a39b237b212d429bd ;; \
        arm64) arch=arm64; sha=da2e86ac058e1db0281167355428665b82c0d92e4506d186a3894bec55ceefef ;; \
        *) echo "No whisper.cpp build for $TARGETARCH" >&2; exit 1 ;; \
    esac && \
    curl -fsSL -o /tmp/whisper.tar.gz "https://github.com/ggml-org/whisper.cpp/releases/download/${WHISPER_VERSION}/whisper-bin-ubuntu-${arch}.tar.gz" && \
    echo "${sha}  /tmp/whisper.tar.gz" | sha256sum -c - && \
    mkdir -p /usr/local/lib/whisper /usr/share/doc/whisper.cpp && \
    tar -xzf /tmp/whisper.tar.gz -C /usr/local/lib/whisper --strip-components=1 --no-same-owner --wildcards '*/whisper-cli' '*/libwhisper*' '*/libggml*' '*/LICENSE' && \
    mv /usr/local/lib/whisper/LICENSE /usr/share/doc/whisper.cpp/LICENSE && \
    ln -s /usr/local/lib/whisper/whisper-cli /usr/local/bin/whisper-cli && \
    rm /tmp/whisper.tar.gz && \
    whisper-cli --version

# Transcode worker: `docker build --target worker`. A plain build skips these
# two stages. The worker builds on its own from the four things it needs, so
# it never waits on the server's build stage or its ImageSharp licence.
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS worker-build
ARG VORA_VERSION=
ARG VORA_COMMIT=
ENV Version=$VORA_VERSION
ENV SourceRevisionId=$VORA_COMMIT
WORKDIR /src
COPY ["Directory.Build.props", "./"]
COPY ["src/Vora.Domain/Vora.Domain.csproj", "src/Vora.Domain/"]
COPY ["src/Vora.Transcoding/Vora.Transcoding.csproj", "src/Vora.Transcoding/"]
COPY ["src/Vora.Worker/Vora.Worker.csproj", "src/Vora.Worker/"]
RUN dotnet restore "src/Vora.Worker/Vora.Worker.csproj"
COPY ["src/Vora.Domain/", "src/Vora.Domain/"]
COPY ["src/Vora.Transcoding/", "src/Vora.Transcoding/"]
COPY ["src/Vora.Worker/", "src/Vora.Worker/"]
RUN dotnet publish "src/Vora.Worker/Vora.Worker.csproj" -c Release -o /app/publish --no-restore /p:UseAppHost=false

FROM speech AS worker
WORKDIR /app
COPY --from=worker-build /app/publish .
COPY src/Vora.Worker/worker-entrypoint.sh /usr/local/bin/worker-entrypoint.sh
RUN chmod +x /usr/local/bin/worker-entrypoint.sh
ENV PUID=99 PGID=100
ENV NVIDIA_VISIBLE_DEVICES=all
ENV NVIDIA_DRIVER_CAPABILITIES=all
USER root
ENTRYPOINT ["/usr/local/bin/worker-entrypoint.sh"]
CMD ["run"]

# Stage 5: final
FROM speech AS final
WORKDIR /app

COPY --from=publish /app/publish .
COPY --from=ui-build /ui-src/dist ./wwwroot
RUN mkdir -p /app/data /transcode
COPY src/Vora.Api/entrypoint.sh /usr/local/bin/entrypoint.sh
RUN chmod +x /usr/local/bin/entrypoint.sh
ENV PUID=99 PGID=100
ENV NVIDIA_VISIBLE_DEVICES=all
ENV NVIDIA_DRIVER_CAPABILITIES=all
USER root
ENTRYPOINT ["/usr/local/bin/entrypoint.sh"]