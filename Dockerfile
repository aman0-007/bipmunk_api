# syntax=docker/dockerfile:1.7

########################################
# Build stage (shared for API & Migrator)
########################################
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Copy project manifests first for optimal Docker layer caching
COPY ScanAndGo.slnx ./
COPY src/ScanAndGo.Domain/ScanAndGo.Domain.csproj src/ScanAndGo.Domain/
COPY src/ScanAndGo.Application/ScanAndGo.Application.csproj src/ScanAndGo.Application/
COPY src/ScanAndGo.Infrastructure/ScanAndGo.Infrastructure.csproj src/ScanAndGo.Infrastructure/
COPY src/ScanAndGo.API/ScanAndGo.API.csproj src/ScanAndGo.API/
COPY src/ScanAndGo.Migrator/ScanAndGo.Migrator.csproj src/ScanAndGo.Migrator/

RUN dotnet restore src/ScanAndGo.API/ScanAndGo.API.csproj \
    && dotnet restore src/ScanAndGo.Migrator/ScanAndGo.Migrator.csproj

# Copy remaining source files and publish Release outputs
COPY src/ src/

RUN dotnet publish src/ScanAndGo.API/ScanAndGo.API.csproj \
    -c Release \
    --no-restore \
    -o /app/publish/api \
    /p:UseAppHost=false

RUN dotnet publish src/ScanAndGo.Migrator/ScanAndGo.Migrator.csproj \
    -c Release \
    --no-restore \
    -o /app/publish/migrator \
    /p:UseAppHost=false

########################################
# Runtime stage: ScanAndGo.API
########################################
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS api
WORKDIR /app

# Install curl only for container health checks
RUN apt-get update \
    && apt-get install -y --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/*

ENV ASPNETCORE_URLS=http://+:8080 \
    DOTNET_EnableDiagnostics=0 \
    ASPNETCORE_ENVIRONMENT=Production

COPY --from=build --chown=$APP_UID:$APP_UID /app/publish/api ./

USER $APP_UID
EXPOSE 8080

HEALTHCHECK --interval=30s --timeout=5s --start-period=15s --retries=3 \
    CMD curl -fsS http://127.0.0.1:8080/health/ready || exit 1

ENTRYPOINT ["dotnet", "ScanAndGo.API.dll"]

########################################
# Runtime stage: ScanAndGo.Migrator
########################################
FROM mcr.microsoft.com/dotnet/runtime:10.0 AS migrator
WORKDIR /app

ENV DOTNET_EnableDiagnostics=0 \
    DOTNET_ENVIRONMENT=Production

COPY --from=build --chown=$APP_UID:$APP_UID /app/publish/migrator ./

USER $APP_UID
ENTRYPOINT ["dotnet", "ScanAndGo.Migrator.dll"]
