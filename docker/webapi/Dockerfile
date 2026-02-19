# 1) Base runtime
FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS base
WORKDIR /app
EXPOSE 8080

ENV ASPNETCORE_URLS=http://0.0.0.0:8080
ENV ASPNETCORE_ENVIRONMENT=Development

# 2) Build stage - runs NATIVELY on host architecture (arm64 on Apple Silicon)
#    Cross-compiles to target architecture (amd64 for GKE)
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:8.0 AS build
ARG TARGETARCH
ARG configuration=Release
WORKDIR /src

# Copy csproj files, then restore
COPY webapi/CopilotChatWebApi.csproj webapi/
COPY webapi/nuget.config webapi/
COPY shared/CopilotChatShared.csproj shared/
COPY Directory.Build.props .
COPY Directory.Packages.props .

# Create a custom NuGet.config that enables preview packages
RUN echo '<?xml version="1.0" encoding="utf-8"?><configuration><packageSources><clear /><add key="nuget.org" value="https://api.nuget.org/v3/index.json" /></packageSources><packageSourceMapping><packageSource key="nuget.org"><package pattern="*" /></packageSource></packageSourceMapping><config><add key="globalPackagesFolder" value="/src/nuget-packages" /><add key="includePrerelease" value="true" /></config><packageRestore><add key="enabled" value="True" /><add key="automatic" value="True" /></packageRestore></configuration>' > /src/NuGet.config

RUN dotnet restore webapi/CopilotChatWebApi.csproj --configfile "/src/NuGet.config" -a $TARGETARCH

# Copy the rest of your source code
COPY webapi/ webapi/
COPY shared/ shared/

WORKDIR /src/webapi
RUN dotnet build CopilotChatWebApi.csproj -c $configuration -o /app/build -a $TARGETARCH

# 3) Publish stage
FROM build AS publish
ARG TARGETARCH
ARG configuration=Release
RUN dotnet publish CopilotChatWebApi.csproj -c $configuration -o /app/publish /p:UseAppHost=false -a $TARGETARCH

# 4) Final runtime image
FROM base AS final
ENV Kestrel__Endpoints__Http__Url=http://0.0.0.0:8080
WORKDIR /app
COPY --from=publish /app/publish .
# No need to copy HTTPS certificates
# COPY --from=publish /root/.dotnet/corefx/cryptography/x509stores/my/* /root/.dotnet/corefx/cryptography/x509stores/my/

# Create a directory for the GCP service account key
RUN mkdir -p /app/secrets

# Define the default path for the GCP service account key
# This can be overridden when running the container by setting GCP__ServiceAccountKeyPath
ENV GCP__ServiceAccountKeyPath=/app/secrets/gcp-sa-key.json

ENTRYPOINT ["dotnet", "CopilotChatWebApi.dll"]