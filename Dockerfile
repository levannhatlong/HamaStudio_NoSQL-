# Stage 1: Build & Publish ASP.NET Core 8
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

COPY HamaStudio.Web/HamaStudio.Web.csproj HamaStudio.Web/
RUN dotnet restore HamaStudio.Web/HamaStudio.Web.csproj

COPY HamaStudio.Web/ HamaStudio.Web/
WORKDIR /src/HamaStudio.Web
RUN dotnet publish HamaStudio.Web.csproj -c Release -o /app/publish /p:UseAppHost=false --no-restore

# Stage 2: Runtime (Linux)
FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
WORKDIR /app

# Cài curl phục vụ healthcheck và ICU đầy đủ cho CultureInfo("vi-VN")
RUN apt-get update \
    && apt-get install -y --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/*

ENV ASPNETCORE_URLS=http://+:8080 \
    ASPNETCORE_ENVIRONMENT=Production \
    DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=false \
    TZ=Asia/Ho_Chi_Minh \
    DATA_PROTECTION_PATH=/app/App_Data/keys

COPY --from=build /app/publish ./

RUN mkdir -p /app/App_Data/keys /app/wwwroot/Content/Uploads/Portfolio /app/wwwroot/Content/Uploads/DichVu /app/wwwroot/Content/Uploads/Chat \
    && chown -R app:app /app

USER app
EXPOSE 8080

HEALTHCHECK --interval=20s --timeout=5s --start-period=15s --retries=3 \
    CMD curl -fsS http://localhost:8080/health || exit 1

ENTRYPOINT ["dotnet", "HamaStudio.dll"]
