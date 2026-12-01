# Лаб. 10: багатоетапна збірка Catalog.Api. Контекст — КОРІНЬ репозиторію (сервіс залежить від спільних Platform.*):
#   docker build -t catalog-api:v1 -f Services/Catalog/Catalog.Api/Dockerfile .
#   (або podman build — той самий синтаксис)
# Етап 1: образ SDK (~800 МБ) лише компілює; у фінальний образ aspnet (~200 МБ) копіюється результат публікації.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Спершу лише .csproj: шар із restore кешується, поки не змінилися залежності (зміна коду пакети не завантажує заново).
COPY Services/Catalog/Catalog.Domain/Catalog.Domain.csproj Services/Catalog/Catalog.Domain/
COPY Services/Catalog/Catalog.Dal/Catalog.Dal.csproj Services/Catalog/Catalog.Dal/
COPY Services/Catalog/Catalog.Bll/Catalog.Bll.csproj Services/Catalog/Catalog.Bll/
COPY Services/Catalog/Catalog.Api/Catalog.Api.csproj Services/Catalog/Catalog.Api/
COPY Platform.ServiceDefaults/Platform.ServiceDefaults.csproj Platform.ServiceDefaults/
COPY Platform.Security/Platform.Security.csproj Platform.Security/
COPY Platform.Caching/Platform.Caching.csproj Platform.Caching/
COPY Platform.EventBus/Platform.EventBus.csproj Platform.EventBus/
COPY Platform.Metrics/Platform.Metrics.csproj Platform.Metrics/
RUN dotnet restore Services/Catalog/Catalog.Api/Catalog.Api.csproj

COPY Services/Catalog/ Services/Catalog/
COPY Platform.ServiceDefaults/ Platform.ServiceDefaults/
COPY Platform.Security/ Platform.Security/
COPY Platform.Caching/ Platform.Caching/
COPY Platform.EventBus/ Platform.EventBus/
COPY Platform.Metrics/ Platform.Metrics/

# Етап 2: публікація
FROM build AS publish
RUN dotnet publish Services/Catalog/Catalog.Api/Catalog.Api.csproj -c Release -o /app/publish --no-restore /p:UseAppHost=false

# Етап 3: фінальний образ (образ aspnet запускається не від root; ASP.NET Core 8+ слухає порт 8080)
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
COPY --from=publish /app/publish .
ENV ASPNETCORE_ENVIRONMENT=Production
EXPOSE 8080
ENTRYPOINT ["dotnet", "Catalog.Api.dll"]
