# Shared multi-stage build for the three .NET hosts.
#   --build-arg PROJECT=src/Hosts/FactoryLab.Api/FactoryLab.Api.csproj --build-arg ASSEMBLY=FactoryLab.Api --build-arg RUNTIME_IMAGE=aspnet
ARG RUNTIME_IMAGE=aspnet
FROM mcr.microsoft.com/dotnet/sdk:10.0.404 AS build
ARG PROJECT
WORKDIR /src
COPY global.json nuget.config Directory.Build.props Directory.Packages.props ./
COPY src/ src/
RUN dotnet restore "$PROJECT"
RUN dotnet publish "$PROJECT" -c Release --no-restore -o /app

FROM mcr.microsoft.com/dotnet/${RUNTIME_IMAGE}:10.0.15 AS final
ARG ASSEMBLY
ENV ASSEMBLY=${ASSEMBLY}
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
ENTRYPOINT ["sh", "-c", "exec dotnet \"$ASSEMBLY.dll\""]
