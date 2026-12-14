namespace ContosoItAgent.Core.Configuration;

/// <summary>
/// Root configuration for the Contoso IT Helpdesk AI Agent supporting Local Simulator and Live Azure modes.
/// </summary>
public sealed class ContosoAgentOptions
{
    public const string SectionName = "ContosoAgent";

    public bool SimulationMode { get; set; } = true;
    public int DefaultStableWeight { get; set; } = 90;
    public int DefaultCanaryWeight { get; set; } = 10;
    public int DefaultTpmLimit { get; set; } = 20000;
    public int MaxReflectionLoops { get; set; } = 2;
    public int EpisodeTtlDays { get; set; } = 90;

    public AzureHostingOptions Azure { get; set; } = new();
}

/// <summary>
/// Connection endpoints and deployment aliases for live Azure AI Foundry direct hosting or full APIM + Search + Cosmos hosting.
/// </summary>
public sealed class AzureHostingOptions
{
    public string FoundryProjectEndpoint { get; set; } = string.Empty;
    public string FoundryAgentName { get; set; } = "contoso-it-helpdesk-agent";
    public string FoundryAgentVersion { get; set; } = "3";
    public string FoundryCanaryAgentVersion { get; set; } = "4";
    public string FoundryMemoryStoreName { get; set; } = "contoso-it-episodic-memory";
    public string FoundryGuardrailPolicy { get; set; } = "contoso-it-security-guardrail";

    public string ApimGatewayEndpoint { get; set; } = string.Empty;
    public string? ApimSubscriptionKey { get; set; }
    public string PrimaryDeploymentAlias { get; set; } = "it-agent-primary";
    public string UtilityDeploymentAlias { get; set; } = "it-agent-utility";
    public string EmbeddingDeployment { get; set; } = "text-embedding-3-large";
    public string OpenAiApiVersion { get; set; } = "2024-10-21";

    public string SearchEndpoint { get; set; } = string.Empty;
    public string SearchIndexName { get; set; } = "it-runbooks-idx";
    public string? SearchApiKey { get; set; }

    public string CosmosEndpoint { get; set; } = string.Empty;
    public string CosmosDatabaseName { get; set; } = "contoso-it-agent";
    public string CosmosEpisodesContainer { get; set; } = "episodes";
    public string? CosmosAccountKey { get; set; }

    public string? ApplicationInsightsConnectionString { get; set; }

    public bool IsFoundryDirectMode =>
        !string.IsNullOrWhiteSpace(FoundryProjectEndpoint)
        && string.IsNullOrWhiteSpace(ApimGatewayEndpoint);

    /// <summary>
    /// Validates required Azure endpoints when running with SimulationMode = false.
    /// </summary>
    public IReadOnlyList<string> ValidateForLiveMode()
    {
        var errors = new List<string>();
        if (IsFoundryDirectMode)
        {
            ValidateHttpsUri(FoundryProjectEndpoint, "ContosoAgent:Azure:FoundryProjectEndpoint", errors);
            if (string.IsNullOrWhiteSpace(FoundryAgentName))
            {
                errors.Add("ContosoAgent:Azure:FoundryAgentName is required in Foundry Direct mode.");
            }
            if (string.IsNullOrWhiteSpace(FoundryMemoryStoreName))
            {
                errors.Add("ContosoAgent:Azure:FoundryMemoryStoreName is required in Foundry Direct mode.");
            }
            return errors;
        }

        ValidateHttpsUri(ApimGatewayEndpoint, "ContosoAgent:Azure:ApimGatewayEndpoint (AZURE_APIM_ENDPOINT)", errors);
        ValidateHttpsUri(SearchEndpoint, "ContosoAgent:Azure:SearchEndpoint (AZURE_SEARCH_ENDPOINT)", errors);
        ValidateHttpsUri(CosmosEndpoint, "ContosoAgent:Azure:CosmosEndpoint (AZURE_COSMOS_ENDPOINT)", errors);

        if (string.IsNullOrWhiteSpace(PrimaryDeploymentAlias))
        {
            errors.Add("ContosoAgent:Azure:PrimaryDeploymentAlias is required.");
        }
        if (string.IsNullOrWhiteSpace(UtilityDeploymentAlias))
        {
            errors.Add("ContosoAgent:Azure:UtilityDeploymentAlias is required.");
        }
        if (string.IsNullOrWhiteSpace(SearchIndexName))
        {
            errors.Add("ContosoAgent:Azure:SearchIndexName is required.");
        }
        if (string.IsNullOrWhiteSpace(CosmosDatabaseName) || string.IsNullOrWhiteSpace(CosmosEpisodesContainer))
        {
            errors.Add("ContosoAgent:Azure:CosmosDatabaseName and CosmosEpisodesContainer are required.");
        }

        return errors;
    }

    private static void ValidateHttpsUri(string value, string name, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            errors.Add($"{name} is required when ContosoAgent:SimulationMode is false.");
            return;
        }

        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
            !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            errors.Add($"{name} must be a valid https:// URI (received '{value}').");
        }
    }
}
