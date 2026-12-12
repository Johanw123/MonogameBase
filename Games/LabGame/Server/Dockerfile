# LabGame relay. Build from Games/LabGame, since the relay needs Net/ as well:
#   docker build -f Server/Dockerfile -t labgame-relay .
#   docker run --rm -p 8080:8080 labgame-relay
# Plain HTTP/WebSocket inside; TLS (wss://) belongs to whatever fronts it (Server/README.md).
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Net/LabGame.Net.csproj Net/
COPY Server/LabGame.Relay.csproj Server/
RUN dotnet restore Server/LabGame.Relay.csproj
COPY Net/ Net/
COPY Server/ Server/
RUN dotnet publish Server/LabGame.Relay.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
ENV PORT=8080
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "LabGame.Relay.dll"]
