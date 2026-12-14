# Build from the repository root: docker build -f NivBot/Dockerfile .
# The stage names (base, build, publish, final) are the ones Visual Studio's container tools expect.

# Runtime image. Visual Studio's fast mode (Debug) runs the app on this stage.
FROM mcr.microsoft.com/dotnet/runtime:10.0 AS base
# Non-root user built into the .NET images
USER $APP_UID
WORKDIR /app

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG BUILD_CONFIGURATION=Release
WORKDIR /src
# Restore first, from the project files only, so the package layer is cached until a dependency changes
COPY ["global.json", "Directory.Build.props", "Directory.Packages.props", "./"]
COPY ["NivBot/NivBot.csproj", "NivBot/"]
COPY ["NivBot.DataLayer/NivBot.DataLayer.csproj", "NivBot.DataLayer/"]
RUN dotnet restore "NivBot/NivBot.csproj"
COPY ["NivBot/", "NivBot/"]
COPY ["NivBot.DataLayer/", "NivBot.DataLayer/"]

FROM build AS publish
ARG BUILD_CONFIGURATION=Release
RUN dotnet publish "NivBot/NivBot.csproj" -c $BUILD_CONFIGURATION -o /app/publish --no-restore /p:UseAppHost=false

# The image that runs in production. Settings come from environment variables (see compose.yaml).
FROM base AS final
WORKDIR /app
COPY --from=publish /app/publish .
ENV DOTNET_ENVIRONMENT=Production
ENTRYPOINT ["dotnet", "NivBot.dll"]
