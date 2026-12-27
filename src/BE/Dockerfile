# syntax=docker/dockerfile:1

# ==============================================================================
# Stage 1: build (restore with layer caching, then publish Api & Migrator)
# Build context: ./src/BE
# ==============================================================================
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

# Copy build configuration and project files first for Docker layer caching.
# Test projects are excluded via .dockerignore and not required for Api/Migrator.
COPY Directory.Build.props global.json ./
COPY src/DatingWeb.Domain/DatingWeb.Domain.csproj src/DatingWeb.Domain/
COPY src/DatingWeb.Contracts/DatingWeb.Contracts.csproj src/DatingWeb.Contracts/
COPY src/DatingWeb.Application/DatingWeb.Application.csproj src/DatingWeb.Application/
COPY src/DatingWeb.Infrastructure/DatingWeb.Infrastructure.csproj src/DatingWeb.Infrastructure/
COPY src/DatingWeb.Api/DatingWeb.Api.csproj src/DatingWeb.Api/
COPY src/DatingWeb.Migrator/DatingWeb.Migrator.csproj src/DatingWeb.Migrator/

RUN dotnet restore src/DatingWeb.Api/DatingWeb.Api.csproj \
    && dotnet restore src/DatingWeb.Migrator/DatingWeb.Migrator.csproj

# Copy remaining source files (src/, docs/DB/, .editorconfig, etc.)
COPY . .

# Publish both runnable projects in Release configuration (no apphost needed)
RUN dotnet publish src/DatingWeb.Api/DatingWeb.Api.csproj \
        -c Release \
        -o /app/publish/api \
        --no-restore \
        /p:UseAppHost=false \
    && dotnet publish src/DatingWeb.Migrator/DatingWeb.Migrator.csproj \
        -c Release \
        -o /app/publish/migrator \
        --no-restore \
        /p:UseAppHost=false

# ==============================================================================
# Stage 2: runtime-api (ASP.NET Core 8 runtime, non-root user `app` / UID 1654)
# ==============================================================================
FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime-api
WORKDIR /app

# mcr.microsoft.com/dotnet/aspnet:8.0 (Debian 12) does not ship curl or wget.
# Install curl minimally for HEALTHCHECK (and optional compose /api/health/ready override).
USER root
RUN apt-get update \
    && apt-get install -y --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/* \
    && mkdir -p /app/App_Data/Uploads /app/App_Data/DataProtectionKeys /app/db-scripts \
    && chown -R app:app /app/App_Data /app/db-scripts

# Keep application binaries read-only to `app`; only /app/App_Data/* is writable at runtime
COPY --from=build /app/publish/api ./
COPY --from=build --chown=app:app /src/docs/DB /app/db-scripts

# Built-in non-root .NET 8 user `app` (UID 1654, GID 1654)
USER app

ENV ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_URLS=http://+:8080

EXPOSE 8080

# Liveness probe by default (no DB/disk touch). Compose can override with /api/health/ready.
HEALTHCHECK --interval=30s --timeout=5s --start-period=20s --retries=3 \
    CMD curl -fsS http://localhost:8080/api/health || exit 1

ENTRYPOINT ["dotnet", "DatingWeb.Api.dll"]

# ==============================================================================
# Stage 3: runtime-migrator (standalone SQL migration CLI, non-root `app` / UID 1654)
# ==============================================================================
FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime-migrator
WORKDIR /app

COPY --from=build /app/publish/migrator ./
COPY --from=build --chown=app:app /src/docs/DB /app/db-scripts

# Built-in non-root .NET 8 user `app` (UID 1654, GID 1654)
USER app

ENTRYPOINT ["dotnet", "DatingWeb.Migrator.dll"]
CMD ["--mode", "apply", "--scripts-path", "/app/db-scripts", "--create-db-if-missing"]
