# The Multiball Discord bot. Built on GitHub (.github/workflows/bot-image.yml) from the repository root.
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Directory.Build.props ./
COPY src/Multiball.Core/ src/Multiball.Core/
COPY src/Multiball.Bot/ src/Multiball.Bot/
RUN dotnet publish src/Multiball.Bot/Multiball.Bot.csproj -c Release -o /app /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
# the bot's licence and the notices of what it contains
COPY LICENSE NOTICE.md ./
# /data holds the bot's state; owned by the unprivileged app user so a named volume starts out writable
USER root
RUN mkdir -p /data && chown $APP_UID /data
USER $APP_UID
# runs as the image's unprivileged "app" user; its state (bot-state.json) goes on the /data volume
ENV ASPNETCORE_URLS=http://+:8080 Bot__StateFile=/data/bot-state.json
EXPOSE 8080
HEALTHCHECK --interval=60s --timeout=5s --start-period=20s CMD ["dotnet", "Multiball.Bot.dll", "--healthcheck"]
ENTRYPOINT ["dotnet", "Multiball.Bot.dll"]
