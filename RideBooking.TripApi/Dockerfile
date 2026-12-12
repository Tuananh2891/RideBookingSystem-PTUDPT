# Base runtime image (.NET 10 ASP.NET Core Linux)
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS base
USER $APP_UID
WORKDIR /app
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080

# SDK image for restore & build
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG BUILD_CONFIGURATION=Release
WORKDIR /src
COPY ["RideBooking.Contracts/RideBooking.Contracts.csproj", "RideBooking.Contracts/"]
COPY ["RideBooking.TripApi/RideBooking.TripApi.csproj", "RideBooking.TripApi/"]
RUN dotnet restore "./RideBooking.TripApi/RideBooking.TripApi.csproj"
COPY . .
WORKDIR "/src/RideBooking.TripApi"
RUN dotnet build "./RideBooking.TripApi.csproj" -c $BUILD_CONFIGURATION -o /app/build

# Publish stage
FROM build AS publish
ARG BUILD_CONFIGURATION=Release
RUN dotnet publish "./RideBooking.TripApi.csproj" -c $BUILD_CONFIGURATION -o /app/publish /p:UseAppHost=false

# Final production image
FROM base AS final
WORKDIR /app
COPY --from=publish /app/publish .
ENTRYPOINT ["dotnet", "RideBooking.TripApi.dll"]
