# BUILD STAGE
FROM mcr.microsoft.com/dotnet/sdk:6.0 AS build
WORKDIR /src

# Copy solution and project files for restore
COPY *.sln .
COPY testAngularAPI.Server/*.csproj testAngularAPI.Server/
COPY Messaging.Shared/*.csproj Messaging.Shared/
COPY classfiles/Application/*.csproj classfiles/Application/
COPY classfiles/Infrastructure/*.csproj classfiles/Infrastructure/
COPY classfiles/Domain/*.csproj classfiles/Domain/
COPY classfiles/MongoDBBackend/*.csproj classfiles/MongoDBBackend/
COPY classfiles/SampleData/*.csproj classfiles/SampleData/

# Restore dependencies
RUN dotnet restore testAngularAPI.Server/testAngularAPI.Server.csproj

# Copy everything else and build
COPY . .

# Publish the testAngularAPI.Server project to the /app/publish directory
WORKDIR /src/testAngularAPI.Server
ARG CACHEBUST=1
RUN dotnet publish -c Release -o /app/publish --no-restore
RUN echo '=== FILE LISTING OF /app/publish BELOW ===' && ls -la /app/publish && echo '=== END OF FILE LISTING ==='

# RUNTIME STAGE
FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
WORKDIR /app

# Copy published output from build stage
COPY --from=build /app/publish .

# Copy entrypoint script
COPY testAngularAPI.Server/entrypoint.sh /app/entrypoint.sh
RUN chmod +x /app/entrypoint.sh

# The hosting platform provides the PORT environment variable - we use it at runtime.
# History: this image was built for Railway, which is no longer used (the API now runs on Azure App Service).
ENV ASPNETCORE_ENVIRONMENT=Production
ENV Logging__Console__FormatterName=Simple
ENV Logging__LogLevel__Default=Information
ENV Logging__LogLevel__Microsoft=Information
ENV Logging__LogLevel__Microsoft.Hosting.Lifetime=Information

# Expose the port the platform routes to (the platform sets $PORT dynamically)
EXPOSE 8080

# Start the API using entrypoint script
ENTRYPOINT ["/app/entrypoint.sh"]
