using Azure.Core;
using Azure.Identity;
using ContosoItAgent.Core.Abstractions;

namespace ContosoItAgent.Core.Azure;

/// <summary>
/// Acquires Microsoft Entra ID tokens via <see cref="DefaultAzureCredential"/> for Azure Managed Identity authentication.
/// </summary>
public sealed class ManagedIdentityTokenProvider : IAzureTokenProvider
{
    private readonly TokenCredential _credential;

    public ManagedIdentityTokenProvider(TokenCredential? credential = null)
    {
        _credential = credential ?? new DefaultAzureCredential();
    }

    public async Task<string> GetTokenAsync(string scope, CancellationToken ct = default)
    {
        var token = await _credential.GetTokenAsync(new TokenRequestContext([scope]), ct).ConfigureAwait(false);
        return token.Token;
    }
}
