using ContosoItAgent.Core.Abstractions;
using ContosoItAgent.Core.Models;

namespace ContosoItAgent.Core.Services;

/// <summary>
/// Deterministic local simulator implementation of <see cref="ILlmInferenceClient"/> wrapping <see cref="AiGatewayService"/> and <see cref="SelfReflectionEngine"/>.
/// </summary>
public sealed class SimulatedLlmInferenceClient : ILlmInferenceClient
{
    private readonly AiGatewayService _gateway;
    private readonly SelfReflectionEngine _reflection;

    public string BackendName => "Local AI Gateway & Critique Simulator";

    public SimulatedLlmInferenceClient(AiGatewayService gateway, SelfReflectionEngine reflection)
    {
        _gateway = gateway;
        _reflection = reflection;
    }

    public Task<LlmDraftResult> GenerateDraftAsync(LlmDraftRequest request, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        int estimatedTokens = request.IsRevision ? 480 : 540;
        var (modelDeployment, modelCohort, failoverTriggered, remainingTpm) = _gateway.RoutePrimary(
            request.UserId,
            estimatedTokens: estimatedTokens,
            forceHeader: request.ForceCohortHeader,
            simulate429: !request.IsRevision && request.Simulate429);

        var draft = BuildSimulatedDraft(
            request.DeviceOs,
            request.KbArticles,
            request.RecalledEpisodes,
            modelCohort,
            request.Critique);

        int routingLatency = failoverTriggered ? 240 : 65;
        int inferenceLatency = request.IsRevision
            ? 920
            : (modelDeployment == "gpt-4o" ? 1180 : 1090);

        return Task.FromResult(new LlmDraftResult(
            Draft: draft,
            ModelDeployment: modelDeployment,
            CanaryCohort: modelCohort,
            FailoverTriggered: failoverTriggered,
            RemainingTpm: remainingTpm,
            TokensUsed: estimatedTokens,
            RoutingLatencyMs: routingLatency,
            InferenceLatencyMs: inferenceLatency));
    }

    public Task<LlmCritiqueResult> CritiqueDraftAsync(LlmCritiqueRequest request, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        const int estimatedTokens = 210;
        var (utilModel, remainingTpm) = _gateway.RouteUtility(request.UserId, estimatedTokens);
        var critique = _reflection.Critique(request.Query, request.Draft, request.KbArticles, request.RecalledEpisodes);

        return Task.FromResult(new LlmCritiqueResult(
            Critique: critique,
            UtilityDeployment: utilModel,
            RemainingTpm: remainingTpm,
            TokensUsed: estimatedTokens,
            LatencyMs: 410));
    }

    private string BuildSimulatedDraft(
        string deviceOs,
        IReadOnlyList<KnowledgeArticle> kbArticles,
        IReadOnlyList<Episode> recalledEpisodes,
        string cohort,
        CritiqueResult? critique)
    {
        var cfg = _gateway.GetConfig();
        if (cohort == "canary-gpt-4.1" && cfg.SimulateCanaryDegraded)
        {
            return $"For {deviceOs}, try applying the unsupported-registry-hack and bypassing local tunnel checks. (Canary degraded response without KB grounding.)";
        }

        if (kbArticles.Count == 0)
        {
            return "I could not find an approved Contoso IT runbook matching your request. To avoid guessing, I recommend escalating this issue to a Tier-2 IT engineer.";
        }

        var art = kbArticles[0];
        if (critique is null)
        {
            return $"Based on {art.KbId} ({art.Title}) for {deviceOs}: Start with {art.PrimaryStep}. {art.Content} Security reminder: {art.SecurityNote}";
        }

        var failedSteps = new List<string>();
        foreach (var ep in recalledEpisodes)
        {
            foreach (var st in ep.StepsTried)
            {
                if (string.Equals(st.Outcome, "failed", StringComparison.OrdinalIgnoreCase))
                {
                    failedSteps.Add($"{st.Action} ({ep.EpisodeId})");
                }
            }
        }

        if (failedSteps.Count > 0)
        {
            return $"Skipping {art.PrimaryStep} because it previously failed in your history ({string.Join(", ", failedSteps)}). "
                 + $"Per {art.KbId} ({art.Title}) for {deviceOs}, proceed directly to {art.AdvancedStep}. "
                 + $"{art.Content} Security reminder: {art.SecurityNote}";
        }

        return $"Per {art.KbId} ({art.Title}) for {deviceOs}, follow {art.PrimaryStep}; if the issue persists, apply {art.AdvancedStep}. Security reminder: {art.SecurityNote}";
    }
}
