# Лаб. 10: багатоетапна збірка Gateway (YARP). Контекст — КОРІНЬ репозиторію:
#   docker build -t gateway:v1 -f Platform.ApiGateway/Dockerfile .
# Адреси сервісів у кластерах YARP (http://catalog-api тощо) поза Aspire задаються через ConfigMap:
#   services__<ім'я>__http__0 -> services:<ім'я>:http:0 (той самий формат, яким Aspire передавав адреси в Лаб. 05).
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Спершу лише .csproj: шар із restore кешується, поки не змінилися залежності.
COPY Platform.ServiceDefaults/Platform.ServiceDefaults.csproj Platform.ServiceDefaults/
COPY Platform.Security/Platform.Security.csproj Platform.Security/
COPY Platform.ApiGateway/Platform.ApiGateway.csproj Platform.ApiGateway/
RUN dotnet restore Platform.ApiGateway/Platform.ApiGateway.csproj

COPY Platform.ServiceDefaults/ Platform.ServiceDefaults/
COPY Platform.Security/ Platform.Security/
COPY Platform.ApiGateway/ Platform.ApiGateway/

FROM build AS publish
RUN dotnet publish Platform.ApiGateway/Platform.ApiGateway.csproj -c Release -o /app/publish --no-restore /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
COPY --from=publish /app/publish .
ENV ASPNETCORE_ENVIRONMENT=Production
EXPOSE 8080
ENTRYPOINT ["dotnet", "Platform.ApiGateway.dll"]
