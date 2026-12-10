# Trekky backend images. Build context: backend/. Run on the home host (ADR-0015) and, unchanged, on Azure Container Apps.
# Two targets: `api` (the default, the last stage) and `mcp`, the MCP server (TREK-50, ADR-0039).
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS source
WORKDIR /src
COPY global.json Directory.Build.props Directory.Packages.props Trekky.slnx ./
COPY src/ src/

FROM source AS build-api
RUN dotnet restore src/Trekky.Api/Trekky.Api.csproj
RUN dotnet publish src/Trekky.Api/Trekky.Api.csproj --no-restore -c Release -o /app /p:UseAppHost=false

FROM source AS build-mcp
RUN dotnet restore src/Trekky.Mcp/Trekky.Mcp.csproj
RUN dotnet publish src/Trekky.Mcp/Trekky.Mcp.csproj --no-restore -c Release -o /app /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS mcp
WORKDIR /app
COPY --from=build-mcp /app ./
# The base image runs as the non-root `app` user and listens on 8080. Nothing is written to disk.
USER app
ENTRYPOINT ["dotnet", "Trekky.Mcp.dll"]

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS api
WORKDIR /app
COPY --from=build-api /app ./
# Owned by `app`, so the data-protection volume mounted here (deploy/docker-compose.yml) is writable.
RUN mkdir -p /home/app/.aspnet/DataProtection-Keys && chown -R app:app /home/app/.aspnet
# The base image runs as the non-root `app` user and listens on 8080.
USER app
ENTRYPOINT ["dotnet", "Trekky.Api.dll"]
