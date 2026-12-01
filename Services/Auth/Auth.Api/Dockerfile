# Auth Service залежить від спільних бібліотек із кореня репозиторію (ServiceDefaults, Security),
# тому контекст збірки — корінь репозиторію:
#   docker build -f Services/Auth/Auth.Api/Dockerfile -t qpq-auth-api .
#   docker run -p 8080:8080 -e ConnectionStrings__IdentityDb="Server=...;Database=QPQ_Identity;..." \
#              -e Jwt__SecretKey="<мінімум 32 символи>" qpq-auth-api
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Спершу лише csproj: шар із restore кешується, поки не змінилися залежності.
COPY Platform.ServiceDefaults/Platform.ServiceDefaults.csproj Platform.ServiceDefaults/
COPY Platform.Security/Platform.Security.csproj Platform.Security/
COPY Services/Auth/Auth.Api/Auth.Api.csproj Services/Auth/Auth.Api/
RUN dotnet restore Services/Auth/Auth.Api/Auth.Api.csproj

COPY Platform.ServiceDefaults/ Platform.ServiceDefaults/
COPY Platform.Security/ Platform.Security/
COPY Services/Auth/Auth.Api/ Services/Auth/Auth.Api/
RUN dotnet publish Services/Auth/Auth.Api/Auth.Api.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
COPY --from=build /app/publish .

# Production: демо-користувачі не сіються, ендпоінт /auth/dev/outbox вимкнений.
ENV ASPNETCORE_ENVIRONMENT=Production
EXPOSE 8080
ENTRYPOINT ["dotnet", "Auth.Api.dll"]
