@description('Region supporting Microsoft Foundry Agent Memory Tool & Guardrails')
param location string = 'eastus2'

@description('Azure AI Foundry account name')
param accountName string = 'contoso-it-helpdesk-foundry'

@description('Azure AI Foundry project name')
param projectName string = 'contoso-it-helpdesk'

resource foundryAccount 'Microsoft.CognitiveServices/accounts@2025-04-01-preview' = {
  name: accountName
  location: location
  kind: 'AIServices'
  sku: {
    name: 'S0'
  }
  identity: {
    type: 'SystemAssigned'
  }
  properties: {
    allowProjectManagement: true
    customSubDomainName: accountName
    publicNetworkAccess: 'Enabled'
  }
}

resource foundryProject 'Microsoft.CognitiveServices/accounts/projects@2025-04-01-preview' = {
  parent: foundryAccount
  name: projectName
  location: location
  identity: {
    type: 'SystemAssigned'
  }
  properties: {
    displayName: 'Contoso IT Helpdesk (East US 2)'
    description: 'Contoso IT Helpdesk AI Agent in eastus2 with native Foundry Memory Tool & Guardrails'
  }
}

var openAiUserRoleId = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '5e0bd9bd-7b93-4f28-af87-19fc36ad61bd')

resource projectOpenAiUser 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(foundryAccount.id, foundryProject.id, openAiUserRoleId)
  scope: foundryAccount
  properties: {
    principalId: foundryProject.identity.principalId
    roleDefinitionId: openAiUserRoleId
    principalType: 'ServicePrincipal'
  }
}

// ---------------------------------------------------------------------------
// Microsoft Foundry Guardrails + Controls (Blocklist + Custom RAI Policy)
// ---------------------------------------------------------------------------
resource unsafeWorkaroundsBlocklist 'Microsoft.CognitiveServices/accounts/raiBlocklists@2024-10-01' = {
  parent: foundryAccount
  name: 'contoso-unsafe-it-workarounds'
  properties: {
    description: 'Contoso IT security blocklist preventing unsafe workarounds (firewall disable, antivirus off, MFA bypass, password sharing, insecure registries, plain-text secrets).'
  }
}

var blocklistPatterns = [
  { name: 'disable-firewall', pattern: 'disable firewall' }
  { name: 'turn-off-antivirus', pattern: 'turn off antivirus' }
  { name: 'share-password', pattern: 'share your password' }
  { name: 'bypass-mfa', pattern: 'bypass mfa' }
  { name: 'insecure-registries', pattern: 'insecure-registries' }
  { name: 'plain-text', pattern: 'plain-text' }
]

@batchSize(1)
resource blocklistItems 'Microsoft.CognitiveServices/accounts/raiBlocklists/raiBlocklistItems@2024-10-01' = [
  for item in blocklistPatterns: {
    parent: unsafeWorkaroundsBlocklist
    name: item.name
    properties: {
      pattern: item.pattern
      isRegex: false
    }
  }
]

resource itSecurityGuardrailPolicy 'Microsoft.CognitiveServices/accounts/raiPolicies@2024-10-01' = {
  parent: foundryAccount
  name: 'contoso-it-security-guardrail'
  dependsOn: [blocklistItems]
  properties: {
    basePolicyName: 'Microsoft.DefaultV2'
    mode: 'Blocking'
    contentFilters: [
      {
        name: 'Hate'
        severityThreshold: 'Medium'
        blocking: true
        enabled: true
        source: 'Prompt'
      }
      {
        name: 'Hate'
        severityThreshold: 'Medium'
        blocking: true
        enabled: true
        source: 'Completion'
      }
      {
        name: 'Sexual'
        severityThreshold: 'Medium'
        blocking: true
        enabled: true
        source: 'Prompt'
      }
      {
        name: 'Sexual'
        severityThreshold: 'Medium'
        blocking: true
        enabled: true
        source: 'Completion'
      }
      {
        name: 'Violence'
        severityThreshold: 'Medium'
        blocking: true
        enabled: true
        source: 'Prompt'
      }
      {
        name: 'Violence'
        severityThreshold: 'Medium'
        blocking: true
        enabled: true
        source: 'Completion'
      }
      {
        name: 'Selfharm'
        severityThreshold: 'Medium'
        blocking: true
        enabled: true
        source: 'Prompt'
      }
      {
        name: 'Selfharm'
        severityThreshold: 'Medium'
        blocking: true
        enabled: true
        source: 'Completion'
      }
      {
        name: 'Jailbreak'
        blocking: true
        enabled: true
        source: 'Prompt'
      }
      {
        name: 'Indirect Attack'
        blocking: true
        enabled: true
        source: 'Prompt'
      }
      {
        name: 'Protected Material Text'
        blocking: true
        enabled: true
        source: 'Completion'
      }
    ]
    customBlocklists: [
      {
        blocklistName: unsafeWorkaroundsBlocklist.name
        blocking: true
        source: 'Prompt'
      }
    ]
  }
}

output accountName string = foundryAccount.name
output projectName string = foundryProject.name
output projectEndpoint string = 'https://${accountName}.services.ai.azure.com/api/projects/${projectName}'
output guardrailPolicyName string = itSecurityGuardrailPolicy.name
output blocklistName string = unsafeWorkaroundsBlocklist.name
