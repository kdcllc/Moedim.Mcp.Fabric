# Moedim.Mcp.Fabric container image (HTTP transport with authentication).

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Restore in its own layer so source changes do not invalidate the package cache.
COPY Directory.Build.props Directory.Packages.props global.json ./
COPY src/Moedim.Mcp.Fabric/Moedim.Mcp.Fabric.csproj src/Moedim.Mcp.Fabric/
RUN dotnet restore src/Moedim.Mcp.Fabric/Moedim.Mcp.Fabric.csproj

COPY src/Moedim.Mcp.Fabric/ src/Moedim.Mcp.Fabric/
RUN dotnet publish src/Moedim.Mcp.Fabric/Moedim.Mcp.Fabric.csproj -c Release -o /app --no-self-contained -p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app .

# Non-root user provided by the .NET images.
USER $APP_UID

EXPOSE 8080

# No secrets here: supply Fabric, Authentication and Http settings at run time.
ENV PORT=8080 \
    Http__BindAddress=0.0.0.0 \
    Authentication__Enabled=true \
    DOTNET_RUNNING_IN_CONTAINER=true

# TLS terminates at the ingress.
ENTRYPOINT ["dotnet", "Moedim.Mcp.Fabric.dll", "--http", "--disable-https-redirect"]
