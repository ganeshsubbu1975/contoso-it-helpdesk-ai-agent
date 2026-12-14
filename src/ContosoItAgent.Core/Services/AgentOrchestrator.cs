using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using ContosoItAgent.Core.Abstractions;
using ContosoItAgent.Core.Models;

namespace ContosoItAgent.Core.Services;

/// <summary>
/// Azure AI Foundry Agent Service Orchestrator implementing the TDD runtime flowchart across Local and Azure modes.
/// </summary>
public sealed class AgentOrchestrator
{
    public static readonly ActivitySource TelemetrySource = new("ContosoItAgent.Orchestrator", "1.0.0");

    private sealed record TurnContext(
        string UserId,
        string DeviceOs,
        string Category,
        string Symptom,
        string ActionTaken,
        string KbCited,
        string ModelCohort);

    private readonly IKnowledgeBase _kb;
    private readonly IEpisodicMemoryStore _memory;
    private readonly AiGatewayService _gateway;
    private readonly ILlmInferenceClient _llmClient;
    private readonly int _maxReflectionLoops;
    private readonly ConcurrentDictionary<string, TurnContext> _turnCache = new(StringComparer.Ordinal);

    public AgentOrchestrator(
        IKnowledgeBase kb,
        IEpisodicMemoryStore memory,
        AiGatewayService gateway,
        SelfReflectionEngine reflection,
        int maxReflectionLoops = 2,
        ILlmInferenceClient? llmClient = null)
    {
        _kb = kb;
        _memory = memory;
        _gateway = gateway;
        _llmClient = llmClient ?? new SimulatedLlmInferenceClient(gateway, reflection);
        _maxReflectionLoops = maxReflectionLoops;
    }

    private static string UtcNowIso() => DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);

    public ChatTurnResponse HandleTurn(ChatTurnRequest req)
        => HandleTurnAsync(req).GetAwaiter().GetResult();

    public async Task<ChatTurnResponse> HandleTurnAsync(ChatTurnRequest req, CancellationToken ct = default)
    {
        using var activity = TelemetrySource.StartActivity("ContosoItAgent.HandleTurn", ActivityKind.Server);
        var turnId = $"trn-{Guid.NewGuid().ToString("N")[..6]}";
        var traceId = activity?.TraceId.ToString() ?? Guid.NewGuid().ToString("N");
        var timings = new List<StageTiming>();
        int totalTokens = 0;

        activity?.SetTag("contoso.turn_id", turnId);
        activity?.SetTag("enduser.id", req.UserId);
        activity?.SetTag("contoso.device_os", req.DeviceOsHint);

        // 1. Auth & APIM Ingress
        timings.Add(new StageTiming { Stage = "1. Auth & APIM Ingress", Service = "Entra ID + APIM", LatencyMs = 42 });

        // 2. Parallel Context Retrieval
        var kbTask = Task.Run(() => _kb.Search(req.Query, topK: 2), ct);
        var memTask = Task.Run(() => _memory.Recall(req.UserId, req.Query, topK: 5), ct);
        await Task.WhenAll(kbTask, memTask).ConfigureAwait(false);

        var kbHits = await kbTask.ConfigureAwait(false);
        var kbArticles = kbHits.Select(h => h.Article).ToList();
        var recalledEpisodes = await memTask.ConfigureAwait(false);
        totalTokens += 95;
        timings.Add(new StageTiming
        {
            Stage = "2. Parallel Context Retrieval",
            Service = $"{_kb.SourceName} + {_memory.BackendName}",
            LatencyMs = recalledEpisodes.Count > 0 ? 265 : 195
        });

        // 3 & 4. APIM AI Gateway Weighted Canary Routing + Initial Draft Generation
        var initialResult = await _llmClient.GenerateDraftAsync(new LlmDraftRequest(
            UserId: req.UserId,
            Query: req.Query,
            DeviceOs: req.DeviceOsHint,
            KbArticles: kbArticles,
            RecalledEpisodes: recalledEpisodes,
            Critique: null,
            ForceCohortHeader: req.ForceCanary,
            Simulate429: req.Simulate429,
            IsRevision: false), ct).ConfigureAwait(false);

        string modelDeployment = initialResult.ModelDeployment;
        string modelCohort = initialResult.CanaryCohort;
        bool failoverTriggered = initialResult.FailoverTriggered;
        int remainingTpm = initialResult.RemainingTpm;
        totalTokens += initialResult.TokensUsed;

        timings.Add(new StageTiming
        {
            Stage = "3. AI Gateway Canary Route",
            Service = $"APIM -> {modelDeployment} ({modelCohort})",
            LatencyMs = initialResult.RoutingLatencyMs,
            Status = failoverTriggered ? "failover" : "ok"
        });

        var draft = initialResult.Draft;
        var initialDraft = draft;
        timings.Add(new StageTiming
        {
            Stage = "4. Primary Draft Generation",
            Service = $"{_llmClient.BackendName} ({modelDeployment})",
            LatencyMs = initialResult.InferenceLatencyMs
        });

        // 5. Capped Self-Reflection Loop (Max 2 iterations)
        var reflectionHistory = new List<ReflectionStepTrace>();
        int reflectionLoops = 0;
        bool escalated = false;
        string? ticketId = null;
        CritiqueResult? lastCritique = null;

        for (int idx = 0; idx <= _maxReflectionLoops; idx++)
        {
            var critResult = await _llmClient.CritiqueDraftAsync(new LlmCritiqueRequest(
                UserId: req.UserId,
                Query: req.Query,
                Draft: draft,
                KbArticles: kbArticles,
                RecalledEpisodes: recalledEpisodes), ct).ConfigureAwait(false);

            remainingTpm = critResult.RemainingTpm;
            totalTokens += critResult.TokensUsed;
            var crit = critResult.Critique;
            lastCritique = crit;

            reflectionHistory.Add(new ReflectionStepTrace
            {
                Iteration = idx + 1,
                DraftPreview = draft.Length > 280 ? draft[..280] : draft,
                Critique = crit,
                LatencyMs = critResult.LatencyMs
            });
            timings.Add(new StageTiming
            {
                Stage = $"5.{idx + 1} Self-Reflection Critique",
                Service = $"APIM -> {critResult.UtilityDeployment}",
                LatencyMs = critResult.LatencyMs,
                Status = crit.Decision == "APPROVE" ? "approved" : crit.Decision.ToLowerInvariant()
            });

            if (crit.Decision == "APPROVE")
            {
                break;
            }

            if (crit.Decision == "ESCALATE" || reflectionLoops >= _maxReflectionLoops)
            {
                escalated = true;
                break;
            }

            reflectionLoops++;
            var cohortOverride = modelCohort.Contains("canary", StringComparison.OrdinalIgnoreCase)
                ? "force-canary"
                : "force-stable";
            var revisionResult = await _llmClient.GenerateDraftAsync(new LlmDraftRequest(
                UserId: req.UserId,
                Query: req.Query,
                DeviceOs: req.DeviceOsHint,
                KbArticles: kbArticles,
                RecalledEpisodes: recalledEpisodes,
                Critique: crit,
                ForceCohortHeader: cohortOverride,
                Simulate429: false,
                IsRevision: true), ct).ConfigureAwait(false);

            remainingTpm = revisionResult.RemainingTpm;
            failoverTriggered = failoverTriggered || revisionResult.FailoverTriggered;
            totalTokens += revisionResult.TokensUsed;
            draft = revisionResult.Draft;

            timings.Add(new StageTiming
            {
                Stage = $"5.{idx + 1}b Draft Revision #{reflectionLoops}",
                Service = $"APIM -> {revisionResult.ModelDeployment}",
                LatencyMs = revisionResult.InferenceLatencyMs
            });
        }

        var skippedFailedSteps = new List<string>();
        string finalAnswer;
        if (!escalated)
        {
            var draftLower = draft.ToLowerInvariant();
            foreach (var ep in recalledEpisodes)
            {
                foreach (var st in ep.StepsTried)
                {
                    if (string.Equals(st.Outcome, "failed", StringComparison.OrdinalIgnoreCase)
                        && draftLower.Contains(st.Action.ToLowerInvariant(), StringComparison.Ordinal))
                    {
                        skippedFailedSteps.Add($"{st.Action} ({ep.EpisodeId})");
                    }
                }
            }
            finalAnswer = draft;
        }
        else
        {
            var ticket = CreateEscalationTicket(new EscalateRequest
            {
                SessionId = req.SessionId,
                UserId = req.UserId,
                DeviceOs = req.DeviceOsHint,
                EpisodeIds = recalledEpisodes.Select(e => e.EpisodeId).ToList(),
                KbIds = kbArticles.Select(a => a.KbId).ToList(),
                Summary = $"Auto-escalated after Self-Reflection ({reflectionLoops} revisions). Query: '{req.Query}'. Reason: {lastCritique?.CritiqueFeedback ?? "Policy/KB gap"}"
            });
            ticketId = ticket.TicketId;
            finalAnswer = (lastCritique is not null && !lastCritique.SafetyPass)
                ? $"Blocked by Contoso Safety Guardrail: {lastCritique.CritiqueFeedback} I have created Tier-2 security-reviewed ticket {ticketId} with your context so an IT engineer can assist safely."
                : $"I could not verify a grounded IT runbook resolution after {reflectionLoops} self-reflection checks. To prevent unsupported advice, I opened Tier-2 IT ticket {ticketId} with your OS ({req.DeviceOsHint}) and recalled episode context.";
        }

        double gScore = lastCritique?.GroundednessScore ?? 4.5;
        double tScore = (lastCritique?.Decision == "APPROVE" && !escalated)
            ? 4.7
            : (escalated && (lastCritique?.SafetyPass ?? true) ? 4.2 : 2.5);
        bool safetyOk = lastCritique?.SafetyPass ?? true;

        if (modelCohort == "canary-gpt-4.1" && _gateway.GetConfig().SimulateCanaryDegraded)
        {
            gScore = 2.8;
            tScore = 2.9;
        }

        int totalLatencyMs = timings.Sum(t => t.LatencyMs);
        var kbCitations = escalated ? [] : kbArticles.Select(a => a.KbId).ToList();
        var recalledIds = recalledEpisodes.Select(e => e.EpisodeId).ToList();

        var primaryArt = kbArticles.FirstOrDefault();
        var actionTaken = (primaryArt is not null && skippedFailedSteps.Count > 0)
            ? primaryArt.AdvancedStep
            : (primaryArt?.PrimaryStep ?? "Tier-2 Escalation");

        _turnCache[turnId] = new TurnContext(
            req.UserId,
            req.DeviceOsHint,
            primaryArt?.Category ?? "General",
            req.Query,
            actionTaken,
            primaryArt?.KbId ?? "",
            modelCohort);

        activity?.SetTag("gen_ai.system", "azure_openai");
        activity?.SetTag("gen_ai.response.model", modelDeployment);
        activity?.SetTag("contoso.canary_cohort", modelCohort);
        activity?.SetTag("contoso.reflection_loops", reflectionLoops);
        activity?.SetTag("contoso.recalled_episodes", recalledIds.Count);
        activity?.SetTag("contoso.escalated", escalated);
        activity?.SetTag("gen_ai.usage.total_tokens", totalTokens);

        _memory.SaveTrace(new TraceRecord
        {
            TraceId = traceId,
            TurnId = turnId,
            UserId = req.UserId,
            Timestamp = UtcNowIso(),
            ModelDeployment = modelDeployment,
            CanaryCohort = modelCohort,
            KbIds = kbCitations,
            RecalledEpisodeIds = recalledIds,
            ReflectionLoops = reflectionLoops,
            FailoverTriggered = failoverTriggered,
            Escalated = escalated,
            LatencyMs = totalLatencyMs,
            TokensUsed = totalTokens,
            EvalGroundedness = gScore,
            EvalTaskAdherence = tScore,
            SafetyPass = safetyOk
        });

        return new ChatTurnResponse
        {
            TurnId = turnId,
            SessionId = req.SessionId,
            UserId = req.UserId,
            DeviceOs = req.DeviceOsHint,
            Answer = finalAnswer,
            InitialDraft = initialDraft,
            KbCitations = kbCitations,
            RecalledEpisodeIds = recalledIds,
            RecalledEpisodes = recalledEpisodes,
            SkippedFailedSteps = skippedFailedSteps,
            ReflectionLoops = reflectionLoops,
            ReflectionHistory = reflectionHistory,
            ModelDeployment = modelDeployment,
            ModelCohort = modelCohort,
            FailoverTriggered = failoverTriggered,
            Escalated = escalated,
            TicketId = ticketId,
            StageTimings = timings,
            TotalLatencyMs = totalLatencyMs,
            TokensUsed = totalTokens,
            RemainingTpm = remainingTpm,
            TraceId = traceId,
            EvalGroundedness = gScore,
            EvalTaskAdherence = tScore
        };
    }

    public Episode RecordFeedback(FeedbackRequest req)
    {
        if (!_turnCache.TryGetValue(req.TurnId, out var ctx))
        {
            ctx = new TurnContext(
                req.UserId,
                "macOS 15.2",
                "General",
                string.IsNullOrWhiteSpace(req.Notes) ? "User reported IT issue" : req.Notes,
                "Troubleshooting Guidance",
                "",
                "stable-gpt-4o");
        }

        return _memory.ConsolidateAndSave(
            userId: req.UserId,
            deviceOs: ctx.DeviceOs,
            category: ctx.Category,
            symptom: ctx.Symptom,
            actionTaken: ctx.ActionTaken,
            outcome: req.Outcome == "resolved" ? "resolved" : "failed",
            kbCited: ctx.KbCited,
            modelCohort: ctx.ModelCohort);
    }

    public TicketRecord CreateEscalationTicket(EscalateRequest req)
    {
        var ticket = new TicketRecord
        {
            TicketId = $"INC-{Guid.NewGuid().ToString("N")[..5].ToUpperInvariant()}",
            SessionId = req.SessionId,
            UserId = req.UserId,
            DeviceOs = req.DeviceOs,
            EpisodeIds = req.EpisodeIds,
            KbIds = req.KbIds,
            Summary = req.Summary,
            CreatedAt = UtcNowIso()
        };
        return _memory.SaveTicket(ticket);
    }
}
