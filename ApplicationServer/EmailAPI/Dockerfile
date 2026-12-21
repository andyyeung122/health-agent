# syntax=docker/dockerfile:1
# Build from the repo root:  docker build -f ApplicationServer/EmailAPI/Dockerfile .
# Same pattern as WebServer/HealthPortal/Dockerfile.

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY global.json Directory.Build.props ./
COPY ApplicationServer/EmailAPI/Directory.Build.props ApplicationServer/EmailAPI/
COPY ApplicationServer/EmailAPI/EmailAPI/EmailAPI.csproj ApplicationServer/EmailAPI/EmailAPI/
COPY Tools/LoggingService/Directory.Build.props Tools/LoggingService/
COPY Tools/LoggingService/LoggingService/LoggingService.csproj Tools/LoggingService/LoggingService/
# Restore in its own layer: it reruns only when the .csproj changes.
RUN dotnet restore ApplicationServer/EmailAPI/EmailAPI/EmailAPI.csproj
COPY ApplicationServer/EmailAPI/EmailAPI/ ApplicationServer/EmailAPI/EmailAPI/
COPY Tools/LoggingService/LoggingService/ Tools/LoggingService/LoggingService/
RUN dotnet publish ApplicationServer/EmailAPI/EmailAPI/EmailAPI.csproj -c Release --no-restore -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
# Listens on 8080; Smtp__Host / Smtp__Port come from compose.yaml. Never published to the host.
ENTRYPOINT ["dotnet", "EmailAPI.dll"]
