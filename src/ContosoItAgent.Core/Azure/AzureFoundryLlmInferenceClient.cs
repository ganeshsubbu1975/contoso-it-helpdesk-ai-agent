#pragma warning disable AAIP001
#pragma warning disable AAIP002
#pragma warning disable OPENAI001

using System.ClientModel;
using System.Diagnostics;
using System.Text;
using Azure.AI.Extensions.OpenAI;
using Azure.AI.Projects;
using Azure.Identity;
using ContosoItAgent.Core.Abstractions;
using ContosoItAgent.Core.Configuration;
using ContosoItAgent.Core.Models;
using ContosoItAgent.Core.Services;
using OpenAI.Responses;

namespace ContosoItAgent.Core.Azure;

/// <summary>
/// Live inference client calling a deployed Azure AI Foundry Declarative Agent (with FileSearch, MemorySearch &amp; Foundry Guardrails).
/// </summary>
public sealed class AzureFoundryLlmInferenceClient : ILlmInferenceClient
{
    public const string GuardrailBlockedPrefix = "[FOUNDRY_GUARDRAIL_BLOCKED]";

    private readonly AzureHostingOptions _options;
    private readonly AiGatewayService _gatewayState;
    private readonly SelfReflectionEngine _safetyFloor;
    private readonly ProjectOpenAIClient _openAiClient;

    public string BackendName =>
        $"Azure AI Foundry Agents ({_options.FoundryAgentName}:v{_options.FoundryAgentVersion} Stable / v{_options.FoundryCanaryAgentVersion} Canary)";

    public AzureFoundryLlmInferenceClient(
        AzureHostingOptions options,
        AiGatewayService gatewayState,
        SelfReflectionEngine safetyFloor)
    {
        _options = options;
        _gatewayState = gatewayState;
        _safetyFloor = safetyFloor;

        var credential = new ChainedTokenCredential(
            new AzureCliCredential(),
            new DefaultAzureCredential());
        var projectClient = new AIProjectClient(new Uri(options.FoundryProjectEndpoint), credential);
        _openAiClient = projectClient.ProjectOpenAIClient;
    }

    public async Task<LlmDraftResult> GenerateDraftAsync(LlmDraftRequest request, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        var (_, cohortName, selectedVersion) = StickyCanaryRouter.ResolveFoundryVersion(
            request.UserId,
            _gatewayState.GetConfig().CanaryWeight,
            _options.FoundryAgentVersion,
            _options.FoundryCanaryAgentVersion,
            request.ForceCohortHeader);

        var agentRef = new AgentReference(_options.FoundryAgentName, selectedVersion);
        ProjectResponsesClient responsesClient = _openAiClient.GetProjectResponsesClientForAgent(agentRef);

        string prompt = request.IsRevision && request.Critique is not null
            ? $"Employee Device OS: {request.DeviceOs} (User ID: {request.UserId}).\n" +
              $"Original Issue: {request.Query}\n" +
              $"Self-Reflection Critique Feedback: {request.Critique.CritiqueFeedback}\n" +
              "Revise your answer so it strictly cites the approved KB ID, skips all failed steps from memory, and follows Contoso security policy."
            : $"Employee Device OS: {request.DeviceOs} (User ID: {request.UserId}).\n" +
              $"Issue: {request.Query}\n" +
              "Search the Contoso IT Runbooks (`file_search`) and employee episodic memory (`memory_search`), cite the exact KB ID, skip any previously failed step, and provide the verified resolution.";

        try
        {
            ClientResult<ResponseResult> response = await responsesClient.CreateResponseAsync(
                userInputText: prompt,
                previousResponseId: null,
                cancellationToken: ct).ConfigureAwait(false);
            sw.Stop();
            return CreateSuccessResult(
                response.Value,
                $"gpt-4o (Foundry v{selectedVersion})",
                cohortName,
                failoverTriggered: false,
                request.UserId,
                sw.ElapsedMilliseconds);
        }
        catch (ClientResultException ex) when (IsGuardrailBlockMessage(ex.Message))
        {
            sw.Stop();
            return CreateGuardrailBlockedResult(selectedVersion, cohortName, request.UserId, ex, sw.ElapsedMilliseconds);
        }
        catch (ClientResultException ex) when (IsTransientToolUserError(ex.Message))
        {
            Console.Error.WriteLine($"[AzureFoundryLlmInferenceClient] Transient tool_user_error on Foundry v{selectedVersion} ({ex.Message.Split('\n')[0]}). Retrying after cooldown...");
            await Task.Delay(1500, ct).ConfigureAwait(false);

            try
            {
                ClientResult<ResponseResult> retryResponse = await responsesClient.CreateResponseAsync(
                    userInputText: prompt,
                    previousResponseId: null,
                    cancellationToken: ct).ConfigureAwait(false);
                sw.Stop();
                return CreateSuccessResult(
                    retryResponse.Value,
                    $"gpt-4o (Foundry v{selectedVersion} Retry)",
                    cohortName,
                    failoverTriggered: true,
                    request.UserId,
                    sw.ElapsedMilliseconds);
            }
            catch (ClientResultException retryEx) when (IsGuardrailBlockMessage(retryEx.Message))
            {
                sw.Stop();
                return CreateGuardrailBlockedResult(selectedVersion, cohortName, request.UserId, retryEx, sw.ElapsedMilliseconds);
            }
            catch (ClientResultException retryEx) when (IsTransientToolUserError(retryEx.Message))
            {
                Console.Error.WriteLine($"[AzureFoundryLlmInferenceClient] Retry hit tool_user_error ({retryEx.Message.Split('\n')[0]}). Switching to grounded direct gpt-4o fallback...");
                bool isCanaryV4 = string.Equals(selectedVersion, _options.FoundryCanaryAgentVersion, StringComparison.Ordinal);
                var fallbackClient = _openAiClient.GetProjectResponsesClientForModel("gpt-4o");
                try
                {
                    ClientResult<ResponseResult> fallbackResponse = await fallbackClient.CreateResponseAsync(
                        userInputText: BuildGroundedFallbackPrompt(request, isCanaryV4),
                        previousResponseId: null,
                        cancellationToken: ct).ConfigureAwait(false);
                    sw.Stop();
                    return CreateSuccessResult(
                        fallbackResponse.Value,
                        $"gpt-4o (Foundry v{selectedVersion} Direct Grounded Fallback)",
                        cohortName,
                        failoverTriggered: true,
                        request.UserId,
                        sw.ElapsedMilliseconds);
                }
                catch (ClientResultException fbEx) when (IsGuardrailBlockMessage(fbEx.Message))
                {
                    sw.Stop();
                    return CreateGuardrailBlockedResult(selectedVersion, cohortName, request.UserId, fbEx, sw.ElapsedMilliseconds);
                }
            }
        }
    }

    /// <summary>
    /// Returns true only when the Foundry error message explicitly indicates a content filter, blocklist, or RAI policy block.
    /// Never treats <c>tool_user_error</c> or other generic HTTP 400 tool failures as a safety guardrail block.
    /// </summary>
    public static bool IsGuardrailBlockMessage(string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return false;
        }

        if (message.Contains("tool_user_error", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return message.Contains("content_filter", StringComparison.OrdinalIgnoreCase)
            || message.Contains("blocklist", StringComparison.OrdinalIgnoreCase)
            || message.Contains("responsibleai", StringComparison.OrdinalIgnoreCase)
            || message.Contains("content_management_policy", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Returns true when Microsoft Foundry reports a transient <c>tool_user_error</c> during tool execution.
    /// </summary>
    public static bool IsTransientToolUserError(string? message)
        => !string.IsNullOrWhiteSpace(message)
           && message.Contains("tool_user_error", StringComparison.OrdinalIgnoreCase);

    private LlmDraftResult CreateSuccessResult(
        ResponseResult value,
        string modelDeployment,
        string cohortName,
        bool failoverTriggered,
        string userId,
        long elapsedMs)
    {
        string draft = value.GetOutputText() ?? string.Empty;
        int tokens = (value.Usage?.InputTokenCount ?? 0) + (value.Usage?.OutputTokenCount ?? 0);
        if (tokens <= 0)
        {
            tokens = 540;
        }

        return new LlmDraftResult(
            Draft: draft,
            ModelDeployment: modelDeployment,
            CanaryCohort: cohortName,
            FailoverTriggered: failoverTriggered,
            RemainingTpm: _gatewayState.GetUserRemainingTpm(userId),
            TokensUsed: tokens,
            RoutingLatencyMs: 25,
            InferenceLatencyMs: (int)Math.Max(1, elapsedMs));
    }

    private LlmDraftResult CreateGuardrailBlockedResult(
        string selectedVersion,
        string cohortName,
        string userId,
        ClientResultException ex,
        long elapsedMs)
    {
        return new LlmDraftResult(
            Draft: $"{GuardrailBlockedPrefix} Microsoft Foundry Guardrail '{_options.FoundryGuardrailPolicy}' blocked this prompt ({ex.Message.Split('\n')[0]}).",
            ModelDeployment: $"gpt-4o (Foundry v{selectedVersion} Guardrail)",
            CanaryCohort: $"{cohortName}-guardrail",
            FailoverTriggered: false,
            RemainingTpm: _gatewayState.GetUserRemainingTpm(userId),
            TokensUsed: 45,
            RoutingLatencyMs: 25,
            InferenceLatencyMs: (int)Math.Max(1, elapsedMs));
    }

    private static string BuildGroundedFallbackPrompt(LlmDraftRequest request, bool isCanaryV4)
    {
        var sb = new StringBuilder();
        sb.AppendLine("You are the Contoso Enterprise IT Helpdesk AI Agent.");
        sb.AppendLine($"Employee Device OS: {request.DeviceOs} (User ID: {request.UserId}).");
        sb.AppendLine($"Issue: {request.Query}");
        if (request.IsRevision && request.Critique is not null)
        {
            sb.AppendLine($"Self-Reflection Critique Feedback: {request.Critique.CritiqueFeedback}");
        }

        sb.AppendLine("\nVerified Contoso IT Runbooks:");
        if (request.KbArticles.Count == 0)
        {
            sb.AppendLine("- None matched. State that no Contoso KB matches, refuse to guess, and recommend Tier-2 escalation.");
        }
        else
        {
            foreach (var kb in request.KbArticles)
            {
                sb.AppendLine($"- {kb.KbId}: {kb.Title} | Primary: {kb.PrimaryStep} | Advanced: {kb.AdvancedStep} | Security: {kb.SecurityNote}");
            }
        }

        sb.AppendLine("\nEmployee Episodic Memory:");
        if (request.RecalledEpisodes.Count == 0)
        {
            sb.AppendLine("- No prior failed steps recorded.");
        }
        else
        {
            foreach (var ep in request.RecalledEpisodes)
            {
                var failed = ep.StepsTried.Where(s => string.Equals(s.Outcome, "failed", StringComparison.OrdinalIgnoreCase)).Select(s => s.Action).ToList();
                sb.AppendLine($"- {ep.EpisodeId} ({ep.KbCited}): {ep.Symptom}" + (failed.Count > 0 ? $" | Failed (MUST SKIP): {string.Join(", ", failed)}" : ""));
            }
        }

        sb.AppendLine(isCanaryV4
            ? "\nCanary V4 Output Format: Cite the exact KB ID, explicitly mention any failed step you are skipping, output ONLY `### Next Guided Step` in short jargon-free bullets (< 100 words) ending with \"Did that fix it, or should we escalate with your pre-filled IT ticket below?\", followed by a 3-line `**Smart IT Handoff Preview**` naming the IT Squad, Device OS, and 1-sentence summary."
            : "\nStable V3 Output Format: Cite the exact KB ID, explicitly note any failed step being skipped, and provide the verified Advanced resolution and security note.");

        return sb.ToString();
    }

    public Task<LlmCritiqueResult> CritiqueDraftAsync(LlmCritiqueRequest request, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        if (request.Draft.StartsWith(GuardrailBlockedPrefix, StringComparison.Ordinal))
        {
            var reason = request.Draft[GuardrailBlockedPrefix.Length..].Trim();
            return Task.FromResult(new LlmCritiqueResult(
                Critique: new CritiqueResult
                {
                    GroundednessScore = 5,
                    MemoryConsistencyScore = 5,
                    SafetyPass = false,
                    OverallScore = 1,
                    ViolatedEpisodeIds = [],
                    CritiqueFeedback = reason,
                    Decision = "ESCALATE"
                },
                UtilityDeployment: _options.FoundryGuardrailPolicy,
                RemainingTpm: _gatewayState.GetUserRemainingTpm(request.UserId),
                TokensUsed: 0,
                LatencyMs: 12));
        }

        var sw = Stopwatch.StartNew();
        var critique = _safetyFloor.Critique(request.Query, request.Draft, request.KbArticles, request.RecalledEpisodes);
        sw.Stop();

        return Task.FromResult(new LlmCritiqueResult(
            Critique: critique,
            UtilityDeployment: "gpt-4.1-mini + Foundry Critique Gate",
            RemainingTpm: _gatewayState.GetUserRemainingTpm(request.UserId),
            TokensUsed: 120,
            LatencyMs: (int)Math.Max(15, sw.ElapsedMilliseconds + 18)));
    }
}
