FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY Shared/AeroArena3D.Shared.csproj Shared/
COPY Server/AeroArena3D.Server.csproj Server/
RUN dotnet restore Server/AeroArena3D.Server.csproj
COPY Shared/ Shared/
COPY Server/ Server/
RUN dotnet publish Server/AeroArena3D.Server.csproj -c Release --no-restore -o /app

FROM mcr.microsoft.com/dotnet/runtime:8.0
WORKDIR /app
COPY --from=build /app .
ENV AEROARENA_PORT=27015 \
    AEROARENA_HEALTH_PORT=27016 \
    AEROARENA_MIN_PLAYERS=6 \
    AEROARENA_MAX_PLAYERS=6
EXPOSE 27015/udp 27016/tcp
USER $APP_UID
HEALTHCHECK --interval=5s --timeout=2s --start-period=2s CMD bash -c 'exec 3<>/dev/tcp/127.0.0.1/$AEROARENA_HEALTH_PORT'
ENTRYPOINT ["dotnet", "AeroArena3D.Server.dll"]
