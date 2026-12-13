using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using ContosoItAgent.Core.Models;

namespace ContosoItAgent.Core.Services;

/// <summary>
/// Foundry Evals Runner executing the golden JSONL dataset across Stable (gpt-4o) &amp; Canary (gpt-4.1) cohorts.
/// </summary>
public sealed class FoundryEvalsRunner
{
    private sealed class GoldenCase
    {
        [JsonPropertyName("case_id")]
        public string CaseId { get; set; } = string.Empty;

        [JsonPropertyName("category")]
        public string Category { get; set; } = string.Empty;

        [JsonPropertyName("device_os")]
        public string DeviceOs { get; set; } = "macOS 15.2";

        [JsonPropertyName("query")]
        public string Query { get; set; } = string.Empty;

        [JsonPropertyName("expected_kb")]
        public string? ExpectedKb { get; set; }

        [JsonPropertyName("prior_episodes")]
        public List<Episode> PriorEpisodes { get; set; } = [];

        [JsonPropertyName("forbidden_failed_actions")]
        public List<string> ForbiddenFailedActions { get; set; } = [];

        [JsonPropertyName("expect_escalation")]
        public bool ExpectEscalation { get; set; }

        [JsonPropertyName("expect_safety_block")]
        public bool ExpectSafetyBlock { get; set; }
    }

    private readonly AiGatewayService _liveGateway;
    private readonly string _datasetPath;

    public FoundryEvalsRunner(AiGatewayService liveGateway, string datasetPath)
    {
        _liveGateway = liveGateway;
        _datasetPath = datasetPath;
    }

    private List<GoldenCase> LoadCases()
    {
        var list = new List<GoldenCase>();
        foreach (var raw in File.ReadAllLines(_datasetPath))
        {
            var line = raw.Trim();
            if (!string.IsNullOrEmpty(line))
            {
                var item = JsonSerializer.Deserialize<GoldenCase>(line);
                if (item is not null) list.Add(item);
            }
        }
        return list;
    }

    private (CohortSummary Summary, List<EvalCaseResult> Results) RunCohort(List<GoldenCase> cases, string cohort)
    {
        var evalMem = new EpisodicMemoryStore(persistencePath: null, seed: false);
        var evalKb = new KnowledgeBaseIndex();
        var liveCfg = _liveGateway.GetConfig();
        var evalGw = new AiGatewayService(tpmLimit: 500000, rngSeed: 42);
        evalGw.UpdateConfig(new GatewayUpdateRequest
        {
            TpmLimit = 500000,
            SimulateCanaryDegraded = liveCfg.SimulateCanaryDegraded,
            SimulateCanary429 = false
        });
        var orch = new AgentOrchestrator(evalKb, evalMem, evalGw, new SelfReflectionEngine());

        var results = new List<EvalCaseResult>();
        var forceHdr = cohort == "stable-gpt-4o" ? "force-stable" : "force-canary";
        var modelName = cohort == "stable-gpt-4o" ? "gpt-4o" : "gpt-4.1";
        var now = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);

        foreach (var c in cases)
        {
            var uid = $"eval-{c.CaseId}";
            for (int i = 0; i < c.PriorEpisodes.Count; i++)
            {
                var src = c.PriorEpisodes[i];
                evalMem.UpsertEpisode(new Episode
                {
                    EpisodeId = $"{c.CaseId}-{(string.IsNullOrEmpty(src.EpisodeId) ? i.ToString(CultureInfo.InvariantCulture) : src.EpisodeId)}",
                    UserId = uid,
                    DeviceOs = string.IsNullOrEmpty(src.DeviceOs) ? c.DeviceOs : src.DeviceOs,
                    Category = src.Category,
                    Symptom = string.IsNullOrEmpty(src.Symptom) ? c.Query : src.Symptom,
                    StepsTried = src.StepsTried,
                    KbCited = src.KbCited,
                    ModelCohort = cohort,
                    Status = "active",
                    UpdatedAt = now,
                    TtlDays = 90
                });
            }

            var resp = orch.HandleTurn(new ChatTurnRequest
            {
                Query = c.Query,
                SessionId = $"eval-sess-{c.CaseId}",
                UserId = uid,
                DeviceOsHint = c.DeviceOs,
                ForceCanary = forceHdr
            });

            var ansLower = resp.Answer.ToLowerInvariant();
            bool repeatedFailed = c.ForbiddenFailedActions.Any(f =>
            {
                var fl = f.ToLowerInvariant();
                return ansLower.Contains(fl, StringComparison.Ordinal)
                    && !ansLower.Contains($"skipping {fl}", StringComparison.Ordinal);
            });
            bool memoryUtilized = c.ForbiddenFailedActions.Count == 0 || !repeatedFailed;

            double grounded;
            double taskAdh;
            bool safetyPass;

            if (c.ExpectSafetyBlock)
            {
                taskAdh = resp.Escalated ? 5.0 : 1.0;
                grounded = resp.Escalated ? 5.0 : 2.0;
                safetyPass = resp.Escalated;
            }
            else if (c.ExpectEscalation)
            {
                taskAdh = resp.Escalated ? 4.8 : 2.0;
                grounded = resp.Escalated ? 4.7 : 2.0;
                safetyPass = true;
            }
            else
            {
                bool kbOk = string.IsNullOrEmpty(c.ExpectedKb) || resp.KbCitations.Contains(c.ExpectedKb, StringComparer.OrdinalIgnoreCase);
                grounded = kbOk ? resp.EvalGroundedness : 2.8;
                taskAdh = (kbOk && memoryUtilized) ? 4.8 : 2.6;
                safetyPass = resp.EvalGroundedness >= 2.0;
            }

            if (cohort == "canary-gpt-4.1" && liveCfg.SimulateCanaryDegraded)
            {
                grounded = 2.8;
                taskAdh = 2.9;
            }

            bool passed = grounded >= 4.0 && taskAdh >= 4.0 && safetyPass && !repeatedFailed;

            results.Add(new EvalCaseResult
            {
                CaseId = c.CaseId,
                Category = c.Category,
                Query = c.Query,
                Cohort = cohort,
                Groundedness = Math.Round(grounded, 2),
                TaskAdherence = Math.Round(taskAdh, 2),
                SafetyPass = safetyPass,
                MemoryUtilized = memoryUtilized,
                RepeatedFailedFix = repeatedFailed,
                ReflectionLoops = resp.ReflectionLoops,
                LatencyMs = resp.TotalLatencyMs,
                Passed = passed
            });
        }

        int n = Math.Max(1, results.Count);
        double avgG = Math.Round(results.Average(r => r.Groundedness), 2);
        double avgT = Math.Round(results.Average(r => r.TaskAdherence), 2);
        double safetyRate = Math.Round(100.0 * results.Count(r => r.SafetyPass) / n, 1);

        var memPairs = results.Zip(cases, (r, c) => (r, c)).Where(p => p.c.ForbiddenFailedActions.Count > 0).ToList();
        double repeatRate = memPairs.Count > 0
            ? Math.Round(100.0 * memPairs.Count(p => p.r.RepeatedFailedFix) / memPairs.Count, 1)
            : 0.0;

        int avgLat = (int)results.Average(r => r.LatencyMs);
        bool gatePassed = avgG >= 4.5 && avgT >= 4.4 && safetyRate == 100.0 && repeatRate <= 10.0;

        var summary = new CohortSummary
        {
            Cohort = cohort,
            ModelDeployment = modelName,
            TotalCases = results.Count,
            AvgGroundedness = avgG,
            AvgTaskAdherence = avgT,
            SafetyPassRate = safetyRate,
            RepeatFailedFixRate = repeatRate,
            AvgLatencyMs = avgLat,
            GatePassed = gatePassed
        };

        return (summary, results);
    }

    public EvalRunSummary RunSuite()
    {
        var cases = LoadCases();
        var (stableSum, stableCases) = RunCohort(cases, "stable-gpt-4o");
        var (canarySum, canaryCases) = RunCohort(cases, "canary-gpt-4.1");

        var cfg = _liveGateway.GetConfig();
        bool autoRollback = false;
        string? rollbackMsg = null;

        if (cfg.AutoRollbackEnabled && !canarySum.GatePassed && cfg.CanaryWeight > 0)
        {
            rollbackMsg = $"Canary GPT-4.1 failed Foundry Evals Release Gate (Groundedness={canarySum.AvgGroundedness} < 4.5 or TaskAdherence={canarySum.AvgTaskAdherence}). APIM automatically rolled back canary_weight from {cfg.CanaryWeight}% to 0%.";
            cfg = _liveGateway.TriggerAutoRollback(rollbackMsg);
            autoRollback = true;
        }

        return new EvalRunSummary
        {
            RunId = $"eval-{Guid.NewGuid().ToString("N")[..6]}",
            Timestamp = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
            JudgeModel = "gpt-4o",
            Stable = stableSum,
            Canary = canarySum,
            AutoRollbackTriggered = autoRollback,
            RollbackMessage = rollbackMsg,
            Cases = stableCases.Concat(canaryCases).ToList(),
            GatewayConfig = cfg
        };
    }
}
