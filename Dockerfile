# syntax=docker/dockerfile:1.7
# AlAmalBusiness API: production image for the VPS (built by .github/workflows/deploy-vps.yml).
#
# - Multi-stage: the SDK (~900 MB) never ships; the final image is the ASP.NET
#   runtime on Ubuntu, run as the non-root app user (1654).
# - Not "chiseled" since 2026-12-29: post templates are rendered by headless
#   Chromium (Microsoft.Playwright), which needs its system libraries, so the
#   final stage is the full noble image (it has ICU + tzdata, which Arabic text,
#   culture-aware formatting and ClosedXML need; never InvariantGlobalization).
#   Only Chromium's headless shell is installed, by the Playwright driver that
#   ships with the app, so its version always matches the package.
# - Restore is its own layer keyed only on the .csproj files, so a code-only
#   change rebuilds in seconds.

ARG DOTNET_VERSION=10.0

FROM mcr.microsoft.com/dotnet/sdk:${DOTNET_VERSION}-noble AS build
WORKDIR /src

COPY AlAmalBusiness.sln ./
COPY AlAmalBusiness.Api/AlAmalBusiness.Api.csproj AlAmalBusiness.Api/
COPY AlAmalBusiness.Application/AlAmalBusiness.Application.csproj AlAmalBusiness.Application/
COPY AlAmalBusiness.Domain/AlAmalBusiness.Domain.csproj AlAmalBusiness.Domain/
COPY AlAmalBusiness.Infrastructure/AlAmalBusiness.Infrastructure.csproj AlAmalBusiness.Infrastructure/
# NuGet packages live in the restore layer itself. No BuildKit cache mount: GitHub Actions
# keeps the layer cache but not cache mounts, so a cached restore layer left publish
# --no-restore without its packages (NETSDK1064, 2026-11-05).
RUN \
    dotnet restore AlAmalBusiness.Api/AlAmalBusiness.Api.csproj -r linux-x64 -p:PublishReadyToRun=true

COPY . .
# ReadyToRun: precompiled code, so the app starts and serves its first
# requests fast instead of JIT-compiling everything (tiered PGO still
# optimises the hot paths afterwards).
# Server GC + concurrent GC: the csproj pins Workstation/non-concurrent for the
# old 1 GB SmarterASP pool. On the VPS the container has its own CPUs and
# memory, so Server GC (with .NET's DATAS, which sizes the heap to the load)
# gives more throughput and shorter pauses. Overridden here only, so the
# SmarterASP build is unchanged.
RUN \
    dotnet publish AlAmalBusiness.Api/AlAmalBusiness.Api.csproj \
        -c Release -r linux-x64 --self-contained false --no-restore \
        -p:PublishReadyToRun=true \
        -p:UseAppHost=false \
        -p:ServerGarbageCollection=true \
        -p:ConcurrentGarbageCollection=true \
        -p:DebugType=none \
        -o /app \
 && rm -f /app/appsettings.Development.json \
 && chmod 755 /app/.playwright/node/linux-x64/node \
 && mkdir -p /dpkeys /appdata

FROM mcr.microsoft.com/dotnet/aspnet:${DOTNET_VERSION}-noble AS final
WORKDIR /app
ENV PLAYWRIGHT_BROWSERS_PATH=/ms-playwright
# Chromium's headless shell and the libraries it needs (apt runs inside the
# Playwright installer). The driver is the one published with the app; its
# Node binary itself needs libatomic1, which the runtime image lacks (without
# it the install step exits 127, 2026-12-29). NuGet unpacks it without its
# execute bit, so the build stage sets it (else Playwright can't start it).
COPY --from=build /app/.playwright /tmp/pw/.playwright
RUN apt-get update \
 && apt-get install -y --no-install-recommends libatomic1 \
 && /tmp/pw/.playwright/node/linux-x64/node /tmp/pw/.playwright/package/cli.js install --with-deps --only-shell chromium \
 && rm -rf /tmp/pw /var/lib/apt/lists/* \
 && chmod -R a+rX /ms-playwright
# Data Protection keys live on a volume so they survive restarts and are
# shared by the blue and green containers. The folder must exist (owned by the
# app user) in the image, so a new named volume inherits that owner.
COPY --from=build --chown=1654:1654 /dpkeys /home/app/.aspnet/DataProtection-Keys
# The app's data volume (DATA_DIR=/data in the VPS app.conf, also shared by
# blue and green): post templates live in /data/post-templates. Like the keys
# folder, it exists here owned by the app user so a new volume inherits that.
COPY --from=build --chown=1654:1654 /appdata /data
# App files stay root-owned and read-only to the app user.
COPY --from=build /app ./

ENV ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_HTTP_PORTS=8080 \
    DOTNET_EnableDiagnostics=0 \
    DOTNET_TieredPGO=1 \
    XDG_CONFIG_HOME=/tmp/.chromium \
    XDG_CACHE_HOME=/tmp/.chromium
# DOTNET_EnableDiagnostics=0: no debugger/profiler IPC sockets, which also lets
# the container run with a read-only root filesystem.
# XDG_*: the root filesystem is read-only, so Chromium keeps its config and
# caches in the container's /tmp (a tmpfs); it also uses /tmp instead of
# /dev/shm (--disable-dev-shm-usage in PlaywrightPostRenderer).

EXPOSE 8080
USER 1654
ENTRYPOINT ["dotnet", "AlAmalBusiness.Api.dll"]
