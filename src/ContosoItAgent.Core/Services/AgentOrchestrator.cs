using System.Collections.Concurrent;
using System.Globalization;
using ContosoItAgent.Core.Models;

namespace ContosoItAgent.Core.Services;

/// <summary>
/// Azure AI Foundry Agent Service Orchestrator implementing the TDD runtime flowchart.
/// </summary>
public sealed class AgentOrchestrator
{
    private sealed record TurnContext(
        string UserId,
        string DeviceOs,
        string Category,
        string Symptom,
        string ActionTaken,
        string KbCited,
        string ModelCohort);

    private readonly KnowledgeBaseIndex _kb;
    private readonly EpisodicMemoryStore _memory;
    private readonly AiGatewayService _gateway;
    private readonly SelfReflectionEngine _reflection;
    private readonly int _maxReflectionLoops;
    private readonly ConcurrentDictionary<string, TurnContext> _turnCache = new(StringComparer.Ordinal);

    public AgentOrchestrator(
        KnowledgeBaseIndex kb,
        EpisodicMemoryStore memory,
        AiGatewayService gateway,
        SelfReflectionEngine reflection,
        int maxReflectionLoops = 2)
    {
        _kb = kb;
        _memory = memory;
        _gateway = gateway;
        _reflection = reflection;
        _maxReflectionLoops = maxReflectionLoops;
    }

    private static string UtcNowIso() => DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);

    private string GenerateDraft(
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

    public ChatTurnResponse HandleTurn(ChatTurnRequest req)
    {
        var turnId = $"trn-{Guid.NewGuid().ToString("N")[..6]}";
        var traceId = Guid.NewGuid().ToString("N");
        var timings = new List<StageTiming>();
        int totalTokens = 0;

        // 1. Auth & APIM Ingress
        timings.Add(new StageTiming { Stage = "1. Auth & APIM Ingress", Service = "Entra ID + APIM", LatencyMs = 42 });

        // 2. Parallel Context Retrieval
        var kbHits = _kb.Search(req.Query, topK: 2);
        var kbArticles = kbHits.Select(h => h.Article).ToList();
        var recalledEpisodes = _memory.Recall(req.UserId, req.Query, topK: 5);
        totalTokens += 95;
        timings.Add(new StageTiming
        {
            Stage = "2. Parallel Context Retrieval",
            Service = "AI Search + Cosmos DB (text-embedding-3-large)",
            LatencyMs = recalledEpisodes.Count > 0 ? 265 : 195
        });

        // 3. APIM AI Gateway Weighted Canary Routing
        var (modelDeployment, modelCohort, failoverTriggered, remainingTpm) = _gateway.RoutePrimary(
            req.UserId,
            estimatedTokens: 540,
            forceHeader: req.ForceCanary,
            simulate429: req.Simulate429);
        totalTokens += 540;
        timings.Add(new StageTiming
        {
            Stage = "3. AI Gateway Canary Route",
            Service = $"APIM -> {modelDeployment} ({modelCohort})",
            LatencyMs = failoverTriggered ? 240 : 65,
            Status = failoverTriggered ? "failover" : "ok"
        });

        // 4. Initial Draft Generation
        var draft = GenerateDraft(req.DeviceOsHint, kbArticles, recalledEpisodes, modelCohort, critique: null);
        var initialDraft = draft;
        timings.Add(new StageTiming
        {
            Stage = "4. Primary Draft Generation",
            Service = $"Azure OpenAI ({modelDeployment})",
            LatencyMs = modelDeployment == "gpt-4o" ? 1180 : 1090
        });

        // 5. Capped Self-Reflection Loop (Max 2 iterations)
        var reflectionHistory = new List<ReflectionStepTrace>();
        int reflectionLoops = 0;
        bool escalated = false;
        string? ticketId = null;
        CritiqueResult? lastCritique = null;

        for (int idx = 0; idx <= _maxReflectionLoops; idx++)
        {
            var (utilModel, remTpm) = _gateway.RouteUtility(req.UserId, estimatedTokens: 210);
            remainingTpm = remTpm;
            totalTokens += 210;

            var crit = _reflection.Critique(req.Query, draft, kbArticles, recalledEpisodes);
            lastCritique = crit;
            reflectionHistory.Add(new ReflectionStepTrace
            {
                Iteration = idx + 1,
                DraftPreview = draft.Length > 280 ? draft[..280] : draft,
                Critique = crit,
                LatencyMs = 410
            });
            timings.Add(new StageTiming
            {
                Stage = $"5.{idx + 1} Self-Reflection Critique",
                Service = $"APIM -> {utilModel}",
                LatencyMs = 410,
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
            var (_, _, revFailover, revTpm) = _gateway.RoutePrimary(
                req.UserId,
                estimatedTokens: 480,
                forceHeader: modelCohort == "stable-gpt-4o" ? "force-stable" : "force-canary",
                simulate429: false);
            remainingTpm = revTpm;
            failoverTriggered = failoverTriggered || revFailover;
            totalTokens += 480;

            draft = GenerateDraft(req.DeviceOsHint, kbArticles, recalledEpisodes, modelCohort, crit);
            timings.Add(new StageTiming
            {
                Stage = $"5.{idx + 1}b Draft Revision #{reflectionLoops}",
                Service = $"APIM -> {modelDeployment}",
                LatencyMs = 920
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
