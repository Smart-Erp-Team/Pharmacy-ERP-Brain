# Stage 1: Restore NuGet dependencies (cached unless .csproj files change)
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS restore
WORKDIR /src

# Copy csproj files first to leverage Docker layer caching for NuGet restore
COPY apps/erp-backend/src/PharmacyERP.Api/PharmacyERP.Api.csproj apps/erp-backend/src/PharmacyERP.Api/
COPY apps/erp-backend/src/PharmacyERP.Application/PharmacyERP.Application.csproj apps/erp-backend/src/PharmacyERP.Application/
COPY apps/erp-backend/src/PharmacyERP.Domain/PharmacyERP.Domain.csproj apps/erp-backend/src/PharmacyERP.Domain/
COPY apps/erp-backend/src/PharmacyERP.Infrastructure/PharmacyERP.Infrastructure.csproj apps/erp-backend/src/PharmacyERP.Infrastructure/

# Restore NuGet packages
RUN dotnet restore apps/erp-backend/src/PharmacyERP.Api/PharmacyERP.Api.csproj

# Stage 2: Build and publish the API project
FROM restore AS build

# Copy shared contracts and backend source code
COPY contracts ./contracts
COPY apps/erp-backend/src ./apps/erp-backend/src

# Build and publish the API project in Release mode
WORKDIR /src/apps/erp-backend/src/PharmacyERP.Api
RUN dotnet publish PharmacyERP.Api.csproj -c Release -o /app/publish --no-restore

# Stage 3a: Install dotnet-ef BEFORE copying source files (cached across .cs edits)
FROM restore AS migrator-tools
RUN dotnet tool install --global dotnet-ef --version 10.*
ENV PATH="$PATH:/root/.dotnet/tools"

# Stage 3b: One-off EF Core Migrations runner
FROM migrator-tools AS migrator
COPY contracts ./contracts
COPY apps/erp-backend/src ./apps/erp-backend/src
WORKDIR /src/apps/erp-backend
ENTRYPOINT ["dotnet", "ef", "database", "update", "--project", "src/PharmacyERP.Infrastructure/PharmacyERP.Infrastructure.csproj", "--startup-project", "src/PharmacyERP.Api/PharmacyERP.Api.csproj"]

# Stage 4 (Default): Lightweight runtime image
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app

# Copy published binaries from the build stage
COPY --from=build /app/publish .

# ASP.NET Core default HTTP port inside containers is 8080
EXPOSE 8080

# Start the .NET API
ENTRYPOINT ["dotnet", "PharmacyERP.Api.dll"]
