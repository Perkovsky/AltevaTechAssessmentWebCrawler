# syntax=docker/dockerfile:1
# One multi-stage file, three deployable targets: `api`, `worker` and `renderer`.
#   docker build --target api      -t crawler-api      backend
#   docker build --target worker   -t crawler-worker   backend
#   docker build --target renderer -t crawler-renderer backend

ARG DOTNET_VERSION=10.0

# ---------- restore (cached unless project files change) ----------
FROM mcr.microsoft.com/dotnet/sdk:${DOTNET_VERSION} AS restore
WORKDIR /src
COPY global.json Directory.Build.props Directory.Packages.props .editorconfig ./
COPY src/Crawler.Domain/Crawler.Domain.csproj                 src/Crawler.Domain/
COPY src/Crawler.Application/Crawler.Application.csproj       src/Crawler.Application/
COPY src/Crawler.Infrastructure/Crawler.Infrastructure.csproj src/Crawler.Infrastructure/
COPY src/Crawler.ServiceDefaults/Crawler.ServiceDefaults.csproj src/Crawler.ServiceDefaults/
COPY src/Crawler.Api/Crawler.Api.csproj                       src/Crawler.Api/
COPY src/Crawler.Worker/Crawler.Worker.csproj                 src/Crawler.Worker/
COPY src/Crawler.Renderer/Crawler.Renderer.csproj             src/Crawler.Renderer/
RUN --mount=type=cache,id=nuget,target=/root/.nuget/packages \
    dotnet restore src/Crawler.Api/Crawler.Api.csproj && \
    dotnet restore src/Crawler.Worker/Crawler.Worker.csproj && \
    dotnet restore src/Crawler.Renderer/Crawler.Renderer.csproj

# ---------- publish ----------
FROM restore AS publish
COPY src/ src/
RUN --mount=type=cache,id=nuget,target=/root/.nuget/packages \
    dotnet publish src/Crawler.Api/Crawler.Api.csproj -c Release --no-restore -o /out/api /p:UseAppHost=false && \
    dotnet publish src/Crawler.Worker/Crawler.Worker.csproj -c Release --no-restore -o /out/worker /p:UseAppHost=false && \
    dotnet publish src/Crawler.Renderer/Crawler.Renderer.csproj -c Release --no-restore -o /out/renderer /p:UseAppHost=false

# ---------- runtime base: chiseled (distroless) Ubuntu, non-root, no shell ----------
FROM mcr.microsoft.com/dotnet/aspnet:${DOTNET_VERSION}-noble-chiseled AS runtime
ENV ASPNETCORE_HTTP_PORTS=8080 \
    DOTNET_gcServer=1 \
    DOTNET_GCHeapAffinitizeMask=0
EXPOSE 8080
USER $APP_UID
WORKDIR /app

FROM runtime AS api
COPY --from=publish /out/api .
ENTRYPOINT ["dotnet", "Crawler.Api.dll"]

FROM runtime AS worker
COPY --from=publish /out/worker .
ENTRYPOINT ["dotnet", "Crawler.Worker.dll"]

# ---------- renderer: needs Chromium and its system libraries, so a regular (non-chiseled) Ubuntu base ----------
FROM mcr.microsoft.com/dotnet/aspnet:${DOTNET_VERSION}-noble AS renderer
ENV ASPNETCORE_HTTP_PORTS=8080 \
    DOTNET_gcServer=0 \
    PLAYWRIGHT_BROWSERS_PATH=/ms-playwright \
    PLAYWRIGHT_SKIP_BROWSER_GC=1
WORKDIR /app
COPY --from=publish /out/renderer .
# Install the headless Chromium shell matching the Playwright version, plus its OS dependencies, with the
# Playwright driver that ships in the publish output (no Node.js or PowerShell needed in the image).
# The driver runs as the non-root app user, so it must be executable by everyone.
RUN apt-get update \
    && apt-get install -y --no-install-recommends libatomic1 \
    && chmod -R a+rX ./.playwright && chmod a+x ./.playwright/node/*/node \
    && ./.playwright/node/*/node ./.playwright/package/cli.js install --with-deps --only-shell chromium \
    && rm -rf /var/lib/apt/lists/* \
    && chmod -R a+rX /ms-playwright
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "Crawler.Renderer.dll"]
