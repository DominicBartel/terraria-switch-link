# Downloads the official server from terraria.org and patches it while building. No game files are kept in this repo.
FROM debian:12-slim AS download
ARG VERSION=1462
RUN apt-get update && apt-get install -y --no-install-recommends ca-certificates curl unzip \
 && curl -fsSL -o /tmp/t.zip https://terraria.org/api/download/pc-dedicated-server/terraria-server-${VERSION}.zip \
 && unzip -q /tmp/t.zip -d /tmp/t && mv /tmp/t/${VERSION}/Linux /terraria && chmod 755 /terraria/TerrariaServer*

FROM mcr.microsoft.com/dotnet/sdk:9.0 AS patch
COPY patcher /patcher
COPY --from=download /terraria /terraria
RUN dotnet run --project /patcher -- /terraria/TerrariaServer.exe /patched.exe

FROM debian:12-slim
COPY --from=download /terraria /opt/terraria
COPY --from=patch /patched.exe /opt/terraria/TerrariaServer.exe
COPY run.sh /run.sh
RUN chmod 755 /run.sh /opt/terraria/TerrariaServer.exe
WORKDIR /opt/terraria
ENTRYPOINT ["/run.sh"]
