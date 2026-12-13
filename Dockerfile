# Multi-stage Dockerfile for Contoso IT Helpdesk AI Agent (.NET 10 / Blazor Server)
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY ContosoItAgent.sln ./
COPY src/ContosoItAgent.Core/ContosoItAgent.Core.csproj src/ContosoItAgent.Core/
COPY src/ContosoItAgent.Web/ContosoItAgent.Web.csproj src/ContosoItAgent.Web/
RUN dotnet restore src/ContosoItAgent.Web/ContosoItAgent.Web.csproj

COPY src/ src/
RUN dotnet publish src/ContosoItAgent.Web/ContosoItAgent.Web.csproj \
    -c Release \
    -o /app/publish \
    --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app

COPY --from=build /app/publish .
COPY data/runbooks.json ./data/runbooks.json
COPY evals/golden_dataset.jsonl ./evals/golden_dataset.jsonl
COPY infra/apim-ai-gateway-policy.xml ./infra/apim-ai-gateway-policy.xml

ENV ASPNETCORE_URLS=http://+:8080 \
    ASPNETCORE_ENVIRONMENT=Production \
    DOTNET_EnableDiagnostics=0

EXPOSE 8080
USER $APP_UID

HEALTHCHECK --interval=30s --timeout=5s --start-period=15s --retries=3 \
    CMD curl -f http://localhost:8080/healthz || exit 1

ENTRYPOINT ["dotnet", "ContosoItAgent.Web.dll"]
