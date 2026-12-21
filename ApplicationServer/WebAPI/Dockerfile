# syntax=docker/dockerfile:1
# Build from the repo root:  docker build -f ApplicationServer/WebAPI/Dockerfile .
# Targets: runtime (default, the API) and migrator (EF Core migration bundle).

# ---------- build: SDK image (~900 MB), never shipped ----------
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Repo-wide settings live at the root, so they must be in the image too.
COPY global.json Directory.Build.props ./
COPY .config/dotnet-tools.json .config/
COPY ApplicationServer/WebAPI/Directory.Build.props ApplicationServer/WebAPI/
COPY ApplicationServer/WebAPI/WebAPI/WebAPI.csproj ApplicationServer/WebAPI/WebAPI/
COPY Tools/LoggingService/Directory.Build.props Tools/LoggingService/
COPY Tools/LoggingService/LoggingService/LoggingService.csproj Tools/LoggingService/LoggingService/

# Restore in its own layer: it reruns only when the .csproj changes, not on every code edit.
RUN dotnet restore ApplicationServer/WebAPI/WebAPI/WebAPI.csproj

COPY ApplicationServer/WebAPI/WebAPI/ ApplicationServer/WebAPI/WebAPI/
COPY Tools/LoggingService/LoggingService/ Tools/LoggingService/LoggingService/
RUN dotnet publish ApplicationServer/WebAPI/WebAPI/WebAPI.csproj -c Release --no-restore -o /app

# ---------- bundle: compile the migrations into one executable ----------
FROM build AS bundle
RUN dotnet tool restore
# shortcut: linux-x64 only; add a TARGETARCH switch if you ever build on ARM (e.g. Apple Silicon).
RUN dotnet ef migrations bundle --project ApplicationServer/WebAPI/WebAPI --configuration Release \
    --self-contained -r linux-x64 -o /bundle/efbundle

# ---------- migrator: runs pending migrations once, then exits ----------
# runtime-deps has no .NET runtime (the bundle carries its own), so it is tiny.
FROM mcr.microsoft.com/dotnet/runtime-deps:10.0 AS migrator
WORKDIR /app
COPY --from=bundle /bundle/efbundle .
USER $APP_UID
# Connection string comes from ConnectionStrings__Default, the same setting the API reads.
ENTRYPOINT ["./efbundle"]

# ---------- runtime: the API (last stage = default target) ----------
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app .
# The base image defines a non-root "app" user; never run the API as root.
USER $APP_UID
# Listens on 8080, the .NET container default (ASPNETCORE_HTTP_PORTS).
ENTRYPOINT ["dotnet", "WebAPI.dll"]
