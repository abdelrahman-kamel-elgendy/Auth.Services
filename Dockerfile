FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

COPY AuthService.Core/AuthService.Core.csproj AuthService.Core/
COPY AuthService.Infrastructure/AuthService.Infrastructure.csproj AuthService.Infrastructure/
COPY AuthService.API/AuthService.API.csproj AuthService.API/
RUN dotnet restore AuthService.API/AuthService.API.csproj

COPY AuthService.Core/ AuthService.Core/
COPY AuthService.Infrastructure/ AuthService.Infrastructure/
COPY AuthService.API/ AuthService.API/
RUN dotnet publish AuthService.API/AuthService.API.csproj \
    --configuration Release \
    --no-restore \
    --output /app/publish

FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
RUN apt-get update \
    && apt-get install --no-install-recommends --yes curl \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /app/publish .
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
USER $APP_UID
HEALTHCHECK --interval=30s --timeout=5s --start-period=45s --retries=3 \
    CMD curl --fail --silent http://localhost:8080/health/ready || exit 1
ENTRYPOINT ["dotnet", "AuthService.API.dll"]
