# syntax=docker/dockerfile:1
# Build from the repo root:  docker build -f WebServer/HealthPortal/Dockerfile .
# Same pattern as ApplicationServer/WebAPI/Dockerfile, minus the migration bundle.

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY global.json Directory.Build.props ./
COPY WebServer/HealthPortal/Directory.Build.props WebServer/HealthPortal/
COPY WebServer/HealthPortal/HealthPortal/HealthPortal.csproj WebServer/HealthPortal/HealthPortal/
COPY Tools/LoggingService/Directory.Build.props Tools/LoggingService/
COPY Tools/LoggingService/LoggingService/LoggingService.csproj Tools/LoggingService/LoggingService/
# Restore in its own layer: it reruns only when the .csproj changes.
RUN dotnet restore WebServer/HealthPortal/HealthPortal/HealthPortal.csproj
COPY WebServer/HealthPortal/HealthPortal/ WebServer/HealthPortal/HealthPortal/
COPY Tools/LoggingService/LoggingService/ Tools/LoggingService/LoggingService/
RUN dotnet publish WebServer/HealthPortal/HealthPortal/HealthPortal.csproj -c Release --no-restore -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app .
# Data Protection keys (which decrypt the cookies) go here; compose.yaml mounts a named volume on it.
# Created as root and handed to the app user, so the volume starts out writable by the non-root process.
RUN mkdir /keys && chown $APP_UID /keys
USER $APP_UID
# Listens on 8080; Api__BaseUrl must point at the WebAPI (set in compose.yaml).
ENTRYPOINT ["dotnet", "HealthPortal.dll"]
