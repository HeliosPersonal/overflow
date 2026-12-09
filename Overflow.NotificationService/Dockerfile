# Build stage
FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src

# Restore against project files only so the restore layer is cached until a csproj or CPM props change
COPY ["Directory.Build.props", "Directory.Packages.props", "./"]
COPY ["Overflow.NotificationService/Overflow.NotificationService.csproj", "Overflow.NotificationService/"]
COPY ["Overflow.Common/Overflow.Common.csproj", "Overflow.Common/"]
COPY ["Overflow.Contracts/Overflow.Contracts.csproj", "Overflow.Contracts/"]
COPY ["Overflow.ServiceDefaults/Overflow.ServiceDefaults.csproj", "Overflow.ServiceDefaults/"]
RUN dotnet restore "Overflow.NotificationService/Overflow.NotificationService.csproj"

# Copy sources and publish (publish compiles, so no separate build step)
COPY . .
RUN dotnet publish "Overflow.NotificationService/Overflow.NotificationService.csproj" -c Release -o /app/publish --no-restore /p:UseAppHost=false

# Runtime stage
FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS final
WORKDIR /app
EXPOSE 8080
COPY --from=build /app/publish .

# aspnet images ship a non-root "app" user; APP_UID is defined by the base image
USER $APP_UID
ENTRYPOINT ["dotnet", "Overflow.NotificationService.dll"]
