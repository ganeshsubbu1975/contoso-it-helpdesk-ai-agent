#!/usr/bin/env bash
set -euo pipefail

RESOURCE_GROUP="${1:-rg-contoso-it-agent-prod}"
LOCATION="${2:-eastus2}"
ENV_NAME="${3:-prod}"
IMAGE_TAG="${4:-v1}"

echo "==> 1. Creating resource group '$RESOURCE_GROUP' in '$LOCATION'..."
az group create --name "$RESOURCE_GROUP" --location "$LOCATION" >/dev/null

echo "==> 2. Deploying Azure infrastructure via Bicep (infra/main.bicep)..."
DEPLOY_OUT=$(az deployment group create \
  --resource-group "$RESOURCE_GROUP" \
  --template-file infra/main.bicep \
  --parameters env="$ENV_NAME" location="$LOCATION" \
  --query "properties.outputs" -o json)

ACR_SERVER=$(echo "$DEPLOY_OUT" | grep -A2 '"acrLoginServer"' | tail -n1 | sed 's/.*"value": "\(.*\)".*/\1/' | tr -d '", ')
ACR_NAME="${ACR_SERVER%%.*}"
IMAGE_REF="${ACR_SERVER}/contoso-it-agent-web:${IMAGE_TAG}"

echo "==> 3. Building & pushing .NET 10 container image to ACR ($IMAGE_REF)..."
az acr build --registry "$ACR_NAME" --image "contoso-it-agent-web:${IMAGE_TAG}" .

echo "==> 4. Updating Azure Container App to run live image ($IMAGE_REF)..."
az containerapp update \
  --name "ca-contoso-it-agent-${ENV_NAME}" \
  --resource-group "$RESOURCE_GROUP" \
  --image "$IMAGE_REF" >/dev/null

APP_FQDN=$(az containerapp show \
  --name "ca-contoso-it-agent-${ENV_NAME}" \
  --resource-group "$RESOURCE_GROUP" \
  --query "properties.configuration.ingress.fqdn" -o tsv)

echo "==> 5. Verifying live health endpoint & ingesting 60 IT runbooks into Azure AI Search..."
curl -fsS "https://${APP_FQDN}/api/v1/health"
echo ""
curl -fsS -X POST "https://${APP_FQDN}/api/v1/admin/ingest-kbs"
echo ""
echo "==> Deployment complete! Live Blazor Command Center: https://${APP_FQDN}"
