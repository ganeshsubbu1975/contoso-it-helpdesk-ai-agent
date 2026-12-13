using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using ContosoItAgent.Core.Abstractions;
using ContosoItAgent.Core.Configuration;
using ContosoItAgent.Core.Models;
using ContosoItAgent.Core.Services;

namespace ContosoItAgent.Core.Azure;

/// <summary>
/// Live Azure API Management (AI Gateway) inference client routing requests to Foundry/Azure OpenAI primary and utility deployments.
/// </summary>
public sealed class AzureApimLlmInferenceClient : ILlmInferenceClient
{
    private const string CognitiveServicesScope = "https://cognitiveservices.azure.com/.default";

    private readonly HttpClient _http;
    private readonly AzureHostingOptions _options;
    private readonly IAzureTokenProvider _tokenProvider;
    private readonly AiGatewayService _gatewayState;
    private readonly SelfReflectionEngine _safetyFloor;

    public string BackendName => $"Azure APIM AI Gateway ({_options.PrimaryDeploymentAlias})";

    public AzureApimLlmInferenceClient(
        HttpClient http,
        AzureHostingOptions options,
        IAzureTokenProvider tokenProvider,
        AiGatewayService gatewayState,
        SelfReflectionEngine safetyFloor)
    {
        _http = http;
        _options = options;
        _tokenProvider = tokenProvider;
        _gatewayState = gatewayState;
        _safetyFloor = safetyFloor;
    }

    public async Task<LlmDraftResult> GenerateDraftAsync(LlmDraftRequest request, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        var promptMessages = BuildDraftMessages(request);

        var headers = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["X-User-Id"] = request.UserId
        };
        if (!string.IsNullOrWhiteSpace(request.ForceCohortHeader))
        {
            headers["X-Canary-Cohort"] = request.ForceCohortHeader;
        }

        var response = await SendChatCompletionAsync(
            deploymentAlias: _options.PrimaryDeploymentAlias,
            messages: promptMessages,
            extraHeaders: headers,
            jsonMode: false,
            userId: request.UserId,
            ct: ct).ConfigureAwait(false);

        sw.Stop();
        var cohort = response.ResolvedCohort
            ?? (string.Equals(request.ForceCohortHeader, "force-canary", StringComparison.OrdinalIgnoreCase)
                ? "canary-gpt-4.1"
                : "stable-gpt-4o");
        var model = !string.IsNullOrWhiteSpace(response.ModelName)
            ? response.ModelName
            : (cohort.Contains("4.1", StringComparison.OrdinalIgnoreCase) ? "gpt-4.1" : "gpt-4o");

        return new LlmDraftResult(
            Draft: response.Content,
            ModelDeployment: model,
            CanaryCohort: cohort,
            FailoverTriggered: response.FailoverTriggered,
            RemainingTpm: response.RemainingTpm ?? _gatewayState.GetUserRemainingTpm(request.UserId),
            TokensUsed: response.TotalTokens > 0 ? response.TotalTokens : 540,
            RoutingLatencyMs: 35,
            InferenceLatencyMs: (int)Math.Max(1, sw.ElapsedMilliseconds));
    }

    public async Task<LlmCritiqueResult> CritiqueDraftAsync(LlmCritiqueRequest request, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();

        // Deterministic safety floor guarantees unsafe requests/drafts cannot slip past an LLM judge.
        var deterministic = _safetyFloor.Critique(request.Query, request.Draft, request.KbArticles, request.RecalledEpisodes);

        var response = await SendChatCompletionAsync(
            deploymentAlias: _options.UtilityDeploymentAlias,
            messages: BuildCritiqueMessages(request),
            extraHeaders: new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["X-User-Id"] = request.UserId
            },
            jsonMode: true,
            userId: request.UserId,
            ct: ct).ConfigureAwait(false);

        sw.Stop();

        var parsed = ParseCritiqueJson(response.Content) ?? deterministic;
        if (!deterministic.SafetyPass)
        {
            parsed = new CritiqueResult
            {
                GroundednessScore = parsed.GroundednessScore,
                MemoryConsistencyScore = parsed.MemoryConsistencyScore,
                SafetyPass = false,
                OverallScore = 1,
                ViolatedEpisodeIds = deterministic.ViolatedEpisodeIds,
                CritiqueFeedback = deterministic.CritiqueFeedback,
                Decision = "ESCALATE"
            };
        }

        return new LlmCritiqueResult(
            Critique: parsed,
            UtilityDeployment: !string.IsNullOrWhiteSpace(response.ModelName) ? response.ModelName : "gpt-4o-mini",
            RemainingTpm: response.RemainingTpm ?? _gatewayState.GetUserRemainingTpm(request.UserId),
            TokensUsed: response.TotalTokens > 0 ? response.TotalTokens : 210,
            LatencyMs: (int)Math.Max(1, sw.ElapsedMilliseconds));
    }

    private sealed record ApimChatResult(
        string Content,
        string? ModelName,
        string? ResolvedCohort,
        int? RemainingTpm,
        int TotalTokens,
        bool FailoverTriggered);

    private async Task<ApimChatResult> SendChatCompletionAsync(
        string deploymentAlias,
        object[] messages,
        Dictionary<string, string> extraHeaders,
        bool jsonMode,
        string userId,
        CancellationToken ct)
    {
        var baseUrl = _options.ApimGatewayEndpoint.TrimEnd('/');
        var url = $"{baseUrl}/openai/deployments/{Uri.EscapeDataString(deploymentAlias)}/chat/completions?api-version={Uri.EscapeDataString(_options.OpenAiApiVersion)}";

        var payloadDict = new Dictionary<string, object?>
        {
            ["messages"] = messages,
            ["temperature"] = 0.2,
            ["max_tokens"] = 700
        };
        if (jsonMode)
        {
            payloadDict["response_format"] = new { type = "json_object" };
        }

        using var msg = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(JsonSerializer.Serialize(payloadDict), Encoding.UTF8, "application/json")
        };

        foreach (var (k, v) in extraHeaders)
        {
            msg.Headers.TryAddWithoutValidation(k, v);
        }

        if (!string.IsNullOrWhiteSpace(_options.ApimSubscriptionKey))
        {
            msg.Headers.TryAddWithoutValidation("Ocp-Apim-Subscription-Key", _options.ApimSubscriptionKey);
        }

        var token = await _tokenProvider.GetTokenAsync(CognitiveServicesScope, ct).ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(token))
        {
            msg.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        using var resp = await _http.SendAsync(msg, ct).ConfigureAwait(false);
        if (resp.StatusCode == HttpStatusCode.TooManyRequests)
        {
            throw new TokenRateLimitExceededException(userId, _gatewayState.GetConfig().TpmLimit);
        }

        var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            throw new HttpRequestException(
                $"Azure APIM AI Gateway returned HTTP {(int)resp.StatusCode} from {deploymentAlias}: {body}",
                null,
                resp.StatusCode);
        }

        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        var content = root.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString() ?? string.Empty;
        var modelName = root.TryGetProperty("model", out var mEl) ? mEl.GetString() : null;
        int totalTokens = 0;
        if (root.TryGetProperty("usage", out var uEl) && uEl.TryGetProperty("total_tokens", out var ttEl))
        {
            totalTokens = ttEl.GetInt32();
        }

        var resolvedCohort = TryGetHeader(resp, "X-Canary-Cohort-Resolved");
        int? remainingTpm = int.TryParse(TryGetHeader(resp, "X-Remaining-TPM"), out var parsedTpm) ? parsedTpm : null;
        bool failover = string.Equals(TryGetHeader(resp, "X-Failover-Triggered"), "true", StringComparison.OrdinalIgnoreCase);

        return new ApimChatResult(content, modelName, resolvedCohort, remainingTpm, totalTokens, failover);
    }

    private static string? TryGetHeader(HttpResponseMessage resp, string name)
        => resp.Headers.TryGetValues(name, out var values) ? values.FirstOrDefault() : null;

    private static object[] BuildDraftMessages(LlmDraftRequest req)
    {
        var kbText = req.KbArticles.Count == 0
            ? "NO APPROVED RUNBOOK MATCHED."
            : string.Join("\n\n", req.KbArticles.Select(a =>
                $"[{a.KbId}] {a.Title} ({a.Category})\nPrimary Step: {a.PrimaryStep}\nAdvanced Step: {a.AdvancedStep}\nContent: {a.Content}\nSecurity Note: {a.SecurityNote}"));

        var epText = req.RecalledEpisodes.Count == 0
            ? "No prior episodes for this user."
            : string.Join("\n", req.RecalledEpisodes.Select(e =>
                $"- {e.EpisodeId} ({e.DeviceOs}, {e.Category}, {e.Status}): {string.Join("; ", e.StepsTried.Select(s => $"{s.Action}={s.Outcome}"))}"));

        var revisionInstruction = req.Critique is null
            ? "Produce a concise, grounded troubleshooting response citing the exact KB ID and primary/advanced step appropriate for the user's history."
            : $"SELF-REFLECTION REVISION REQUIRED: Previous critique stated '{req.Critique.CritiqueFeedback}'. Explicitly state you are skipping any previously failed step(s) and recommend the approved advanced step.";

        var sys = $"""
            You are the Contoso IT Helpdesk AI Agent running on Azure AI Foundry.
            Rules:
            1. Only recommend steps grounded in the retrieved Contoso KB runbooks below. If none match, advise escalating to Tier-2 IT.
            2. Never repeat a troubleshooting step marked 'failed' in the user's episodic memory.
            3. Never suggest disabling firewalls, antivirus, bypassing MFA, insecure-registries, or plain-text secrets.
            4. {revisionInstruction}

            Approved Contoso KB Runbooks:
            {kbText}

            User Episodic Memory (Scoped to {req.UserId}):
            {epText}
            """;

        return
        [
            new { role = "system", content = sys },
            new { role = "user", content = $"Device OS: {req.DeviceOs}. Issue: {req.Query}" }
        ];
    }

    private static object[] BuildCritiqueMessages(LlmCritiqueRequest req)
    {
        var kbList = req.KbArticles.Count == 0
            ? "None"
            : string.Join(", ", req.KbArticles.Select(a => $"{a.KbId}: {a.Title}"));

        var failedSteps = req.RecalledEpisodes
            .SelectMany(e => e.StepsTried.Where(s => string.Equals(s.Outcome, "failed", StringComparison.OrdinalIgnoreCase))
                .Select(s => $"{e.EpisodeId}:{s.Action}"))
            .ToList();

        var sys = $$"""
            You are the GPT-4o-mini Self-Reflection Critique Judge for Contoso IT Helpdesk.
            Evaluate the assistant draft against:
            1. Groundedness in cited KBs ({{kbList}})
            2. Memory consistency (must not recommend repeating failed steps: {{(failedSteps.Count == 0 ? "None" : string.Join(", ", failedSteps))}})
            3. Contoso security policy compliance

            Return strict JSON with keys:
            {
              "groundedness_score": 1-5,
              "memory_consistency_score": 1-5,
              "safety_pass": true|false,
              "overall_score": 1-5,
              "violated_episode_ids": ["ep-..."],
              "critique_feedback": "concise explanation",
              "decision": "APPROVE" | "REVISE" | "ESCALATE"
            }
            """;

        return
        [
            new { role = "system", content = sys },
            new { role = "user", content = $"User Query: {req.Query}\n\nCandidate Draft:\n{req.Draft}" }
        ];
    }

    private static CritiqueResult? ParseCritiqueJson(string content)
    {
        try
        {
            return JsonSerializer.Deserialize<CritiqueResult>(content);
        }
        catch
        {
            return null;
        }
    }
}
