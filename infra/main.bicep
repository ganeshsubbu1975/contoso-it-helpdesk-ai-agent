@description('Deployment region for Contoso IT Helpdesk AI Agent')
param location string = 'eastus2'

@description('Secondary failover region for Azure OpenAI')
param failoverLocation string = 'swedencentral'

@description('Environment prefix (dev, staging, prod)')
param env string = 'prod'

resource appInsights 'Microsoft.Insights/components@2020-02-02' = {
  name: 'appi-contoso-it-agent-${env}'
  location: location
  kind: 'web'
  properties: {
    Application_Type: 'web'
  }
}

resource aiSearch 'Microsoft.Search/searchServices@2023-11-01' = {
  name: 'srch-contoso-it-${env}'
  location: location
  sku: { name: 'standard' }
  properties: {
    replicaCount: 2
    partitionCount: 1
    semanticSearch: 'standard'
  }
}

resource cosmosAccount 'Microsoft.DocumentDB/databaseAccounts@2024-05-15' = {
  name: 'cosmos-contoso-epmem-${env}'
  location: location
  kind: 'GlobalDocumentDB'
  properties: {
    databaseAccountOfferType: 'Standard'
    capabilities: [
      { name: 'EnableNoSQLVectorSearch' }
    ]
    locations: [
      { locationName: location, failoverPriority: 0, isZoneRedundant: true }
      { locationName: failoverLocation, failoverPriority: 1, isZoneRedundant: false }
    ]
  }
}

resource apim 'Microsoft.ApiManagement/service@2023-09-01-preview' = {
  name: 'apim-contoso-aigw-${env}'
  location: location
  sku: {
    name: 'StandardV2'
    capacity: 1
  }
  identity: {
    type: 'SystemAssigned'
  }
  properties: {
    publisherEmail: 'ai-platform@contoso.com'
    publisherName: 'Contoso AI Platform Engineering'
  }
}

output apimGatewayUrl string = apim.properties.gatewayUrl
output searchEndpoint string = 'https://${aiSearch.name}.search.windows.net'
output cosmosEndpoint string = cosmosAccount.properties.documentEndpoint
output appInsightsKey string = appInsights.properties.InstrumentationKey
