# Build context: repository root
#   docker build -t sessions-api:v1 -f Services/Sessions/Sessions.Api/Dockerfile .

# Stage 1: build. Only the project files first, so restore is a separate layer that survives code changes.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY ["Services/Sessions/Sessions.Api/Sessions.Api.csproj", "Services/Sessions/Sessions.Api/"]
COPY ["Services/Sessions/Sessions.Bll/Sessions.Bll.csproj", "Services/Sessions/Sessions.Bll/"]
COPY ["Services/Sessions/Sessions.Dal/Sessions.Dal.csproj", "Services/Sessions/Sessions.Dal/"]
COPY ["Services/Sessions/Sessions.Domain/Sessions.Domain.csproj", "Services/Sessions/Sessions.Domain/"]
COPY ["Platform.ServiceDefaults/Platform.ServiceDefaults.csproj", "Platform.ServiceDefaults/"]
COPY ["Platform.EventBus/Platform.EventBus.csproj", "Platform.EventBus/"]
COPY ["Platform.Security/Platform.Security.csproj", "Platform.Security/"]
RUN dotnet restore "Services/Sessions/Sessions.Api/Sessions.Api.csproj"
COPY . .
WORKDIR "/src/Services/Sessions/Sessions.Api"
RUN dotnet build "Sessions.Api.csproj" -c Release -o /app/build --no-restore

# Stage 2: publish
FROM build AS publish
RUN dotnet publish "Sessions.Api.csproj" -c Release -o /app/publish --no-restore /p:UseAppHost=false

# Stage 3: runtime image only
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
COPY --from=publish /app/publish .
USER $APP_UID
ENTRYPOINT ["dotnet", "Sessions.Api.dll"]
