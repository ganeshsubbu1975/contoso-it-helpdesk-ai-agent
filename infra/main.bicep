@description('Primary deployment region for Contoso IT Helpdesk AI Agent')
param location string = 'eastus2'

@description('Secondary failover region for Azure OpenAI')
param failoverLocation string = 'swedencentral'

@description('Environment prefix (dev, staging, prod)')
param env string = 'prod'

@description('Container image reference for ContosoItAgent.Web (overridden by deploy.sh / azd)')
param containerImage string = 'mcr.microsoft.com/dotnet/samples:aspnetapp'

@description('Global canary percentage routed to GPT-4.1 via APIM AI Gateway (0-100)')
@minValue(0)
@maxValue(100)
param canaryWeight int = 10

var uniqueSuffix = uniqueString(resourceGroup().id, env)
var stableWeight = 100 - canaryWeight

// ---------------------------------------------------------------------------
// 1. Observability: Log Analytics & Application Insights (OTel Sink)
// ---------------------------------------------------------------------------
resource logAnalytics 'Microsoft.OperationalInsights/workspaces@2023-09-01' = {
  name: 'law-contoso-it-agent-${env}'
  location: location
  properties: {
    sku: { name: 'PerGB2018' }
    retentionInDays: 30
  }
}

resource appInsights 'Microsoft.Insights/components@2020-02-02' = {
  name: 'appi-contoso-it-agent-${env}'
  location: location
  kind: 'web'
  properties: {
    Application_Type: 'web'
    WorkspaceResourceId: logAnalytics.id
  }
}

// ---------------------------------------------------------------------------
// 2. Azure Container Registry & Key Vault
// ---------------------------------------------------------------------------
resource acr 'Microsoft.ContainerRegistry/registries@2023-07-01' = {
  name: 'acrcontosoit${env}${take(uniqueSuffix, 6)}'
  location: location
  sku: { name: 'Basic' }
  properties: {
    adminUserEnabled: false
  }
}

resource keyVault 'Microsoft.KeyVault/vaults@2023-07-01' = {
  name: 'kv-contoso-it-${env}-${take(uniqueSuffix, 5)}'
  location: location
  properties: {
    tenantId: subscription().tenantId
    enableRbacAuthorization: true
    enableSoftDelete: true
    sku: {
      family: 'A'
      name: 'standard'
    }
  }
}

// ---------------------------------------------------------------------------
// 3. Azure AI Services / Foundry Model Deployments (Primary + Failover)
// ---------------------------------------------------------------------------
resource aiServicesPrimary 'Microsoft.CognitiveServices/accounts@2024-10-01' = {
  name: 'ai-contoso-foundry-${env}-${take(uniqueSuffix, 5)}'
  location: location
  kind: 'AIServices'
  sku: { name: 'S0' }
  identity: {
    type: 'SystemAssigned'
  }
  properties: {
    customSubDomainName: 'ai-contoso-foundry-${env}-${take(uniqueSuffix, 5)}'
    publicNetworkAccess: 'Enabled'
  }
}

resource gpt4oDeployment 'Microsoft.CognitiveServices/accounts/deployments@2024-10-01' = {
  parent: aiServicesPrimary
  name: 'gpt-4o'
  sku: {
    name: 'GlobalStandard'
    capacity: 40
  }
  properties: {
    model: {
      format: 'OpenAI'
      name: 'gpt-4o'
      version: '2024-11-20'
    }
  }
}

resource gpt41Deployment 'Microsoft.CognitiveServices/accounts/deployments@2024-10-01' = {
  parent: aiServicesPrimary
  name: 'gpt-4.1'
  dependsOn: [gpt4oDeployment]
  sku: {
    name: 'GlobalStandard'
    capacity: 20
  }
  properties: {
    model: {
      format: 'OpenAI'
      name: 'gpt-4.1'
      version: '2025-04-14'
    }
  }
}

resource gpt4oMiniDeployment 'Microsoft.CognitiveServices/accounts/deployments@2024-10-01' = {
  parent: aiServicesPrimary
  name: 'gpt-4o-mini'
  dependsOn: [gpt41Deployment]
  sku: {
    name: 'GlobalStandard'
    capacity: 60
  }
  properties: {
    model: {
      format: 'OpenAI'
      name: 'gpt-4o-mini'
      version: '2024-07-18'
    }
  }
}

resource embedDeployment 'Microsoft.CognitiveServices/accounts/deployments@2024-10-01' = {
  parent: aiServicesPrimary
  name: 'text-embedding-3-large'
  dependsOn: [gpt4oMiniDeployment]
  sku: {
    name: 'Standard'
    capacity: 40
  }
  properties: {
    model: {
      format: 'OpenAI'
      name: 'text-embedding-3-large'
      version: '1'
    }
  }
}

resource aiServicesFailover 'Microsoft.CognitiveServices/accounts@2024-10-01' = {
  name: 'ai-contoso-failover-${env}-${take(uniqueSuffix, 5)}'
  location: failoverLocation
  kind: 'AIServices'
  sku: { name: 'S0' }
  properties: {
    customSubDomainName: 'ai-contoso-failover-${env}-${take(uniqueSuffix, 5)}'
    publicNetworkAccess: 'Enabled'
  }
}

// ---------------------------------------------------------------------------
// 4. Azure AI Search (Externalized IT Runbooks: it-runbooks-idx)
// ---------------------------------------------------------------------------
resource aiSearch 'Microsoft.Search/searchServices@2024-06-01-preview' = {
  name: 'srch-contoso-it-${env}-${take(uniqueSuffix, 5)}'
  location: location
  sku: { name: 'standard' }
  identity: {
    type: 'SystemAssigned'
  }
  properties: {
    replicaCount: 1
    partitionCount: 1
    semanticSearch: 'standard'
    authOptions: {
      aadOrApiKey: {
        aadAuthFailureMode: 'http401WithBearerChallenge'
      }
    }
  }
}

// ---------------------------------------------------------------------------
// 5. Azure Cosmos DB NoSQL (Scoped Episodic Memory: /user_id + 90-day TTL)
// ---------------------------------------------------------------------------
resource cosmosAccount 'Microsoft.DocumentDB/databaseAccounts@2024-05-15' = {
  name: 'cosmos-contoso-epmem-${env}-${take(uniqueSuffix, 5)}'
  location: location
  kind: 'GlobalDocumentDB'
  properties: {
    databaseAccountOfferType: 'Standard'
    capabilities: [
      { name: 'EnableNoSQLVectorSearch' }
    ]
    locations: [
      { locationName: location, failoverPriority: 0, isZoneRedundant: false }
      { locationName: failoverLocation, failoverPriority: 1, isZoneRedundant: false }
    ]
  }
}

resource cosmosDb 'Microsoft.DocumentDB/databaseAccounts/sqlDatabases@2024-05-15' = {
  parent: cosmosAccount
  name: 'contoso-it-agent'
  properties: {
    resource: {
      id: 'contoso-it-agent'
    }
  }
}

resource episodesContainer 'Microsoft.DocumentDB/databaseAccounts/sqlDatabases/containers@2024-05-15' = {
  parent: cosmosDb
  name: 'episodes'
  properties: {
    resource: {
      id: 'episodes'
      partitionKey: {
        paths: ['/user_id']
        kind: 'Hash'
      }
      defaultTtl: 7776000
    }
  }
}

// ---------------------------------------------------------------------------
// 6. Azure API Management (AI Gateway Canary Router)
// ---------------------------------------------------------------------------
resource apim 'Microsoft.ApiManagement/service@2023-09-01-preview' = {
  name: 'apim-contoso-aigw-${env}-${take(uniqueSuffix, 5)}'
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

resource apimStableBackend 'Microsoft.ApiManagement/service/backends@2023-09-01-preview' = {
  parent: apim
  name: 'aoai-gpt4o-stable'
  properties: {
    protocol: 'http'
    url: '${aiServicesPrimary.properties.endpoint}openai'
    circuitBreaker: {
      rules: [
        {
          name: 'canary-429-breaker'
          failureCondition: {
            count: 3
            interval: 'PT1M'
            statusCodeRanges: [
              { min: 429, max: 429 }
              { min: 500, max: 599 }
            ]
          }
          tripDuration: 'PT1M'
        }
      ]
    }
  }
}

resource apimCanaryBackend 'Microsoft.ApiManagement/service/backends@2023-09-01-preview' = {
  parent: apim
  name: 'aoai-gpt41-canary'
  properties: {
    protocol: 'http'
    url: '${aiServicesPrimary.properties.endpoint}openai'
  }
}

resource apimBackendPool 'Microsoft.ApiManagement/service/backends@2023-09-01-preview' = {
  parent: apim
  name: 'backend-pool-primary'
  properties: {
    type: 'Pool'
    pool: {
      services: [
        { id: apimStableBackend.id, weight: stableWeight, priority: 1 }
        { id: apimCanaryBackend.id, weight: canaryWeight, priority: 1 }
      ]
    }
  }
}

// ---------------------------------------------------------------------------
// 7. Azure Container Apps Host (ContosoItAgent.Web .NET 10 Runtime)
// ---------------------------------------------------------------------------
resource containerAppEnv 'Microsoft.App/managedEnvironments@2024-03-01' = {
  name: 'cae-contoso-it-agent-${env}'
  location: location
  properties: {
    appLogsConfiguration: {
      destination: 'log-analytics'
      logAnalyticsConfiguration: {
        customerId: logAnalytics.properties.customerId
        sharedKey: logAnalytics.listKeys().primarySharedKey
      }
    }
  }
}

resource webContainerApp 'Microsoft.App/containerApps@2024-03-01' = {
  name: 'ca-contoso-it-agent-${env}'
  location: location
  identity: {
    type: 'SystemAssigned'
  }
  properties: {
    managedEnvironmentId: containerAppEnv.id
    configuration: {
      ingress: {
        external: true
        targetPort: 8080
        transport: 'auto'
        allowInsecure: false
      }
      registries: [
        {
          server: acr.properties.loginServer
          identity: 'system'
        }
      ]
    }
    template: {
      containers: [
        {
          name: 'contoso-it-agent-web'
          image: containerImage
          resources: {
            cpu: json('1.0')
            memory: '2Gi'
          }
          env: [
            { name: 'ASPNETCORE_ENVIRONMENT', value: 'Production' }
            { name: 'ContosoAgent__SimulationMode', value: 'false' }
            { name: 'ContosoAgent__DefaultStableWeight', value: string(stableWeight) }
            { name: 'ContosoAgent__DefaultCanaryWeight', value: string(canaryWeight) }
            { name: 'ContosoAgent__Azure__FoundryProjectEndpoint', value: aiServicesPrimary.properties.endpoint }
            { name: 'ContosoAgent__Azure__ApimGatewayEndpoint', value: apim.properties.gatewayUrl }
            { name: 'ContosoAgent__Azure__PrimaryDeploymentAlias', value: 'it-agent-primary' }
            { name: 'ContosoAgent__Azure__UtilityDeploymentAlias', value: 'it-agent-utility' }
            { name: 'ContosoAgent__Azure__SearchEndpoint', value: 'https://${aiSearch.name}.search.windows.net' }
            { name: 'ContosoAgent__Azure__SearchIndexName', value: 'it-runbooks-idx' }
            { name: 'ContosoAgent__Azure__CosmosEndpoint', value: cosmosAccount.properties.documentEndpoint }
            { name: 'ContosoAgent__Azure__CosmosDatabaseName', value: 'contoso-it-agent' }
            { name: 'ContosoAgent__Azure__CosmosEpisodesContainer', value: 'episodes' }
            { name: 'ContosoAgent__Azure__ApplicationInsightsConnectionString', value: appInsights.properties.ConnectionString }
            { name: 'APPLICATIONINSIGHTS_CONNECTION_STRING', value: appInsights.properties.ConnectionString }
          ]
          probes: [
            {
              type: 'Liveness'
              httpGet: { path: '/healthz', port: 8080 }
              initialDelaySeconds: 10
              periodSeconds: 30
            }
            {
              type: 'Readiness'
              httpGet: { path: '/readyz', port: 8080 }
              initialDelaySeconds: 5
              periodSeconds: 10
            }
          ]
        }
      ]
      scale: {
        minReplicas: 1
        maxReplicas: 5
      }
    }
  }
}

// ---------------------------------------------------------------------------
// 8. Least-Privilege Managed Identity RBAC Assignments
// ---------------------------------------------------------------------------
var acrPullRoleId = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '7f951dda-4ed3-4680-a7ca-43fe172d538d')
var openaiUserRoleId = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '5e0bd9bd-7b93-4f28-af87-19fc36ad61bd')
var searchIndexDataContribRoleId = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '8ebe5a00-799e-43f5-93ac-243d3dce84a7')
var cosmosDataContribDefId = '${cosmosAccount.id}/sqlRoleDefinitions/00000000-0000-0000-0000-000000000002'

resource webAcrPull 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(acr.id, webContainerApp.id, acrPullRoleId)
  scope: acr
  properties: {
    principalId: webContainerApp.identity.principalId
    roleDefinitionId: acrPullRoleId
    principalType: 'ServicePrincipal'
  }
}

resource webOpenAiAccess 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(aiServicesPrimary.id, webContainerApp.id, openaiUserRoleId)
  scope: aiServicesPrimary
  properties: {
    principalId: webContainerApp.identity.principalId
    roleDefinitionId: openaiUserRoleId
    principalType: 'ServicePrincipal'
  }
}

resource apimOpenAiAccess 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(aiServicesPrimary.id, apim.id, openaiUserRoleId)
  scope: aiServicesPrimary
  properties: {
    principalId: apim.identity.principalId
    roleDefinitionId: openaiUserRoleId
    principalType: 'ServicePrincipal'
  }
}

resource webSearchAccess 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(aiSearch.id, webContainerApp.id, searchIndexDataContribRoleId)
  scope: aiSearch
  properties: {
    principalId: webContainerApp.identity.principalId
    roleDefinitionId: searchIndexDataContribRoleId
    principalType: 'ServicePrincipal'
  }
}

resource webCosmosAccess 'Microsoft.DocumentDB/databaseAccounts/sqlRoleAssignments@2024-05-15' = {
  parent: cosmosAccount
  name: guid(cosmosAccount.id, webContainerApp.id, '00000000-0000-0000-0000-000000000002')
  properties: {
    principalId: webContainerApp.identity.principalId
    roleDefinitionId: cosmosDataContribDefId
    scope: cosmosAccount.id
  }
}

output webAppUrl string = 'https://${webContainerApp.properties.configuration.ingress.fqdn}'
output acrLoginServer string = acr.properties.loginServer
output apimGatewayUrl string = apim.properties.gatewayUrl
output searchEndpoint string = 'https://${aiSearch.name}.search.windows.net'
output cosmosEndpoint string = cosmosAccount.properties.documentEndpoint
output foundryEndpoint string = aiServicesPrimary.properties.endpoint
output appInsightsConnectionString string = appInsights.properties.ConnectionString
