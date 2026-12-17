# One all-in-one runtime image (ARCH-080): API + web front end in one host.
FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src
COPY global.json Directory.Build.props Directory.Build.rsp Directory.Packages.props ./
COPY proto/ proto/
COPY src/Mise.Contracts/Mise.Contracts.csproj src/Mise.Contracts/
COPY src/Mise.Server/Mise.Server.csproj src/Mise.Server/
RUN dotnet restore src/Mise.Server/Mise.Server.csproj
COPY src/Mise.Contracts/ src/Mise.Contracts/
COPY src/Mise.Server/ src/Mise.Server/
ARG MISE_VERSION=0.0.0-local
RUN dotnet publish src/Mise.Server/Mise.Server.csproj -c Release -o /app --no-restore -p:InformationalVersion=$MISE_VERSION

FROM mcr.microsoft.com/dotnet/aspnet:11.0
WORKDIR /app
RUN mkdir -p /var/lib/mise/keys && chown -R app:app /var/lib/mise
COPY --from=build /app .
USER app
ENV ASPNETCORE_HTTP_PORTS=8080 \
    ASPNETCORE_ENVIRONMENT=Production \
    DataProtection__KeysPath=/var/lib/mise/keys
EXPOSE 8080
ENTRYPOINT ["dotnet", "Mise.Server.dll"]
