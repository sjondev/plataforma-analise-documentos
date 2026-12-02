# syntax=docker/dockerfile:1
# Build: docker build -f src/Workers/Dockerfile backend/   (contexto = pasta backend)
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY Directory.Build.props .editorconfig ./
COPY src/Domain/*.csproj src/Domain/
COPY src/Application/*.csproj src/Application/
COPY src/Infrastructure/*.csproj src/Infrastructure/
COPY src/Workers/*.csproj src/Workers/
RUN dotnet restore src/Workers/AnaliseDocumentos.Workers.csproj
COPY src/ src/
RUN dotnet publish src/Workers/AnaliseDocumentos.Workers.csproj -c Release -o /app --no-restore /p:UseAppHost=false

# aspnet (e não runtime) porque a Infrastructure usa o ASP.NET Core Identity.
FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
# OCR em português (Tesseract). Só o binário e o idioma, sem recomendados.
RUN apt-get update \
    && apt-get install -y --no-install-recommends tesseract-ocr tesseract-ocr-por \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /app .
ENV DOTNET_RUNNING_IN_CONTAINER=true
USER $APP_UID
ENTRYPOINT ["dotnet", "AnaliseDocumentos.Workers.dll"]
