# Build from the repository root:  docker compose build   (or: docker build -f src/ZenShop.Web/Dockerfile .)
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Restore first, so package downloads are cached until a project file changes.
COPY src/ZenShop.Data/ZenShop.Data.csproj src/ZenShop.Data/
COPY src/ZenShop.Sitemaps.Common/ZenShop.Sitemaps.Common.csproj src/ZenShop.Sitemaps.Common/
COPY src/ZenShop.Web/ZenShop.Web.csproj src/ZenShop.Web/
RUN dotnet restore src/ZenShop.Web/ZenShop.Web.csproj

COPY src/ZenShop.Data/ src/ZenShop.Data/
COPY src/ZenShop.Sitemaps.Common/ src/ZenShop.Sitemaps.Common/
COPY src/ZenShop.Web/ src/ZenShop.Web/
RUN dotnet publish src/ZenShop.Web/ZenShop.Web.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
# The aspnet image listens on port 8080 and runs as the non-root "app" user.
# wwwroot/sitemaps is mounted from the host by docker-compose.yml, so newly generated sitemaps appear without a rebuild.
EXPOSE 8080
ENTRYPOINT ["dotnet", "ZenShop.Web.dll"]
