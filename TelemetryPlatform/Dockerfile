# syntax=docker/dockerfile:1
# Build context: this folder (TelemetryPlatform/). Render: Root Directory = TelemetryPlatform.

# ── Build stage ───────────────────────────────────────────────────────────────
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

# Restore first (cached until a project file changes)
COPY src/TelemetryPlatform.Domain/TelemetryPlatform.Domain.csproj src/TelemetryPlatform.Domain/
COPY src/TelemetryPlatform.Application/TelemetryPlatform.Application.csproj src/TelemetryPlatform.Application/
COPY src/TelemetryPlatform.Infrastructure/TelemetryPlatform.Infrastructure.csproj src/TelemetryPlatform.Infrastructure/
COPY src/TelemetryPlatform.Api/TelemetryPlatform.Api.csproj src/TelemetryPlatform.Api/
RUN dotnet restore src/TelemetryPlatform.Api/TelemetryPlatform.Api.csproj

COPY src/ src/
RUN dotnet publish src/TelemetryPlatform.Api/TelemetryPlatform.Api.csproj \
    -c Release -o /app/publish --no-restore /p:UseAppHost=false

# ── Runtime stage ─────────────────────────────────────────────────────────────
FROM mcr.microsoft.com/dotnet/aspnet:8.0
WORKDIR /app

# Production defaults; Render injects PORT and the app listens on it (8080 if unset).
# Workstation GC keeps memory low on a 512 MB free instance.
ENV ASPNETCORE_ENVIRONMENT=Production \
    DOTNET_gcServer=0 \
    DOTNET_CLI_TELEMETRY_OPTOUT=1

COPY --from=build /app/publish .

# Run as the non-root user that ships with the .NET 8 images
USER $APP_UID

EXPOSE 8080
ENTRYPOINT ["dotnet", "TelemetryPlatform.Api.dll"]
