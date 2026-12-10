# Contexto de build: ./src (para incluir BuildingBlocks/Contracts)
FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
WORKDIR /src

COPY Directory.Build.props Directory.Packages.props ./
COPY BuildingBlocks/EventPlatform.Contracts/EventPlatform.Contracts.csproj BuildingBlocks/EventPlatform.Contracts/
COPY EventService/EventService.Domain/EventService.Domain.csproj EventService/EventService.Domain/
COPY EventService/EventService.Application/EventService.Application.csproj EventService/EventService.Application/
COPY EventService/EventService.Infrastructure/EventService.Infrastructure.csproj EventService/EventService.Infrastructure/
COPY EventService/EventService.Api/EventService.Api.csproj EventService/EventService.Api/
RUN dotnet restore EventService/EventService.Api/EventService.Api.csproj

COPY BuildingBlocks/ BuildingBlocks/
COPY EventService/ EventService/
RUN dotnet publish EventService/EventService.Api/EventService.Api.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:9.0 AS runtime
WORKDIR /app
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
COPY --from=build /app/publish .
# Usuario sin privilegios incluido en la imagen oficial
USER $APP_UID
ENTRYPOINT ["dotnet", "EventService.Api.dll"]
