FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY . .
RUN dotnet restore src/RemoteArenaGame.Server/RemoteArenaGame.Server.csproj
RUN dotnet publish src/RemoteArenaGame.Server/RemoteArenaGame.Server.csproj \
    --configuration Release \
    --no-restore \
    --output /app/publish

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app/publish .
RUN mkdir -p /data && chown -R "$APP_UID" /data
ENV ASPNETCORE_URLS=http://+:8080
ENV ARENA_CONNECTION_STRING="Data Source=/data/remote-arena.db"
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "RemoteArenaGame.Server.dll"]
