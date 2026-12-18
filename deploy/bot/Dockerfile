# The Multiball Discord bot. Build context: the repository root (docker-compose.yml builds it straight from GitHub).
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Directory.Build.props ./
COPY src/Multiball.Core/ src/Multiball.Core/
COPY src/Multiball.Bot/ src/Multiball.Bot/
RUN dotnet publish src/Multiball.Bot/Multiball.Bot.csproj -c Release -o /app /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
# runs as the image's unprivileged "app" user; its state (bot-state.json) goes on the /data volume
ENV ASPNETCORE_URLS=http://+:8080 Bot__StateFile=/data/bot-state.json
EXPOSE 8080
HEALTHCHECK --interval=60s --timeout=5s --start-period=20s CMD ["dotnet", "Multiball.Bot.dll", "--healthcheck"]
ENTRYPOINT ["dotnet", "Multiball.Bot.dll"]
