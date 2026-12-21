# Stage 1: Build ASP.NET Core 8.0 application
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

COPY src/NetworkMonitoring.Web/NetworkMonitoring.Web.csproj src/NetworkMonitoring.Web/
RUN dotnet restore src/NetworkMonitoring.Web/NetworkMonitoring.Web.csproj

COPY src/NetworkMonitoring.Web/ src/NetworkMonitoring.Web/
RUN dotnet publish src/NetworkMonitoring.Web/NetworkMonitoring.Web.csproj -c Release -o /app/publish /p:UseAppHost=false

# Stage 2: Runtime image configured for Render.com / Cloud Docker (non-root user, dynamic PORT)
FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
WORKDIR /app

# Create non-root user with write access to /app/data
RUN useradd -m -u 1000 user \
    && mkdir -p /app/data \
    && chown -R 1000:1000 /app

COPY --from=build --chown=1000:1000 /app/publish ./

USER user

ENV PORT=10000 \
    ASPNETCORE_HTTP_PORTS="" \
    CLOUD_MODE=true \
    ASPNETCORE_ENVIRONMENT=Production \
    DOTNET_EnableDiagnostics=0

EXPOSE 10000

ENTRYPOINT ["dotnet", "NetworkMonitoring.Web.dll"]
