# syntax=docker/dockerfile:1
# Build: docker build -f src/API/Dockerfile backend/   (contexto = pasta backend)
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY Directory.Build.props .editorconfig ./
COPY src/Domain/*.csproj src/Domain/
COPY src/Application/*.csproj src/Application/
COPY src/Infrastructure/*.csproj src/Infrastructure/
COPY src/API/*.csproj src/API/
RUN dotnet restore src/API/AnaliseDocumentos.Api.csproj
COPY src/ src/
RUN dotnet publish src/API/AnaliseDocumentos.Api.csproj -c Release -o /app --no-restore /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_HTTP_PORTS=8080 \
    DOTNET_RUNNING_IN_CONTAINER=true
EXPOSE 8080
# Usuário sem privilégios que já existe na imagem oficial.
USER $APP_UID
# Sem curl/wget na imagem (menos superfície de ataque): o bash da imagem faz a requisição HTTP.
HEALTHCHECK --interval=15s --timeout=3s --start-period=30s --retries=3 \
  CMD ["bash", "-c", "exec 3<>/dev/tcp/127.0.0.1/8080 && printf 'GET /health/live HTTP/1.0\\r\\nHost: localhost\\r\\n\\r\\n' >&3 && head -n1 <&3 | grep -q ' 200 '"]
ENTRYPOINT ["dotnet", "AnaliseDocumentos.Api.dll"]
