# Base runtime image (.NET 10 Runtime Linux for Worker Service)
FROM mcr.microsoft.com/dotnet/runtime:10.0 AS base
USER $APP_UID
WORKDIR /app

# SDK image for restore & build
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG BUILD_CONFIGURATION=Release
WORKDIR /src
COPY ["RideBooking.Contracts/RideBooking.Contracts.csproj", "RideBooking.Contracts/"]
COPY ["RideBooking.MatchingWorker/RideBooking.MatchingWorker.csproj", "RideBooking.MatchingWorker/"]
RUN dotnet restore "./RideBooking.MatchingWorker/RideBooking.MatchingWorker.csproj"
COPY . .
WORKDIR "/src/RideBooking.MatchingWorker"
RUN dotnet build "./RideBooking.MatchingWorker.csproj" -c $BUILD_CONFIGURATION -o /app/build

# Publish stage
FROM build AS publish
ARG BUILD_CONFIGURATION=Release
RUN dotnet publish "./RideBooking.MatchingWorker.csproj" -c $BUILD_CONFIGURATION -o /app/publish /p:UseAppHost=false

# Final production image
FROM base AS final
WORKDIR /app
COPY --from=publish /app/publish .
ENTRYPOINT ["dotnet", "RideBooking.MatchingWorker.dll"]
