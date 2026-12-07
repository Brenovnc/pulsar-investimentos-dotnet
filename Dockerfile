# One image recipe for every .NET service. Build with: --build-arg PROJECT=Api|Ingestor|CepWorker|Notifier
# Build context is the repository root.
FROM mcr.microsoft.com/dotnet/sdk:10.0-alpine AS build
ARG PROJECT
WORKDIR /repo
COPY Directory.Build.props ./
COPY src/ src/
# Embedded in the API (the code of the price Pulsar Function it deploys)
COPY pulsar_function/alert_function.py pulsar_function/
RUN dotnet publish src/${PROJECT}/${PROJECT}.csproj -c Release -o /out

# aspnet image contains the runtime for both web and worker projects
FROM mcr.microsoft.com/dotnet/aspnet:10.0-alpine
ARG PROJECT
WORKDIR /app
COPY --from=build /out .
ENV APP_DLL=${PROJECT}.dll
USER $APP_UID
ENTRYPOINT ["sh", "-c", "exec dotnet $APP_DLL"]
