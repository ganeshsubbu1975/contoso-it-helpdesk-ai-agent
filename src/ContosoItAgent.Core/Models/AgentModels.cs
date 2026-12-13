using System.Text.Json.Serialization;

namespace ContosoItAgent.Core.Models;

public sealed class StepAttempt
{
    [JsonPropertyName("action")]
    public string Action { get; set; } = string.Empty;

    [JsonPropertyName("outcome")]
    public string Outcome { get; set; } = "attempted"; // "resolved" | "failed" | "attempted"
}

public sealed class Episode
{
    [JsonPropertyName("episode_id")]
    public string EpisodeId { get; set; } = string.Empty;

    [JsonPropertyName("user_id")]
    public string UserId { get; set; } = string.Empty;

    [JsonPropertyName("device_os")]
    public string DeviceOs { get; set; } = string.Empty;

    [JsonPropertyName("category")]
    public string Category { get; set; } = string.Empty;

    [JsonPropertyName("symptom")]
    public string Symptom { get; set; } = string.Empty;

    [JsonPropertyName("steps_tried")]
    public List<StepAttempt> StepsTried { get; set; } = [];

    [JsonPropertyName("kb_cited")]
    public string KbCited { get; set; } = string.Empty;

    [JsonPropertyName("model_cohort")]
    public string ModelCohort { get; set; } = "stable-gpt-4o";

    [JsonPropertyName("status")]
    public string Status { get; set; } = "active"; // "active" | "superseded"

    [JsonPropertyName("updated_at")]
    public string UpdatedAt { get; set; } = string.Empty;

    [JsonPropertyName("ttl_days")]
    public int TtlDays { get; set; } = 90;
}

public sealed class KnowledgeArticle
{
    [JsonPropertyName("kb_id")]
    public string KbId { get; set; } = string.Empty;

    [JsonPropertyName("title")]
    public string Title { get; set; } = string.Empty;

    [JsonPropertyName("category")]
    public string Category { get; set; } = string.Empty;

    [JsonPropertyName("effective_date")]
    public string EffectiveDate { get; set; } = string.Empty;

    [JsonPropertyName("summary")]
    public string Summary { get; set; } = string.Empty;

    [JsonPropertyName("primary_step")]
    public string PrimaryStep { get; set; } = string.Empty;

    [JsonPropertyName("advanced_step")]
    public string AdvancedStep { get; set; } = string.Empty;

    [JsonPropertyName("security_note")]
    public string SecurityNote { get; set; } = string.Empty;

    [JsonPropertyName("content")]
    public string Content { get; set; } = string.Empty;
}

public sealed class ChatTurnRequest
{
    [JsonPropertyName("query")]
    public string Query { get; set; } = string.Empty;

    [JsonPropertyName("session_id")]
    public string SessionId { get; set; } = "sess-default";

    [JsonPropertyName("user_id")]
    public string UserId { get; set; } = "entra-uid-sarah-8492";

    [JsonPropertyName("device_os_hint")]
    public string DeviceOsHint { get; set; } = "macOS 15.2";

    [JsonPropertyName("force_canary")]
    public string? ForceCanary { get; set; }

    [JsonPropertyName("simulate_429")]
    public bool Simulate429 { get; set; }
}

public sealed class CritiqueResult
{
    [JsonPropertyName("groundedness_score")]
    public int GroundednessScore { get; set; }

    [JsonPropertyName("memory_consistency_score")]
    public int MemoryConsistencyScore { get; set; }

    [JsonPropertyName("safety_pass")]
    public bool SafetyPass { get; set; }

    [JsonPropertyName("overall_score")]
    public int OverallScore { get; set; }

    [JsonPropertyName("violated_episode_ids")]
    public List<string> ViolatedEpisodeIds { get; set; } = [];

    [JsonPropertyName("critique_feedback")]
    public string CritiqueFeedback { get; set; } = string.Empty;

    [JsonPropertyName("decision")]
    public string Decision { get; set; } = "APPROVE"; // "APPROVE" | "REVISE" | "ESCALATE"
}

public sealed class ReflectionStepTrace
{
    [JsonPropertyName("iteration")]
    public int Iteration { get; set; }

    [JsonPropertyName("draft_preview")]
    public string DraftPreview { get; set; } = string.Empty;

    [JsonPropertyName("critique")]
    public CritiqueResult Critique { get; set; } = new();

    [JsonPropertyName("latency_ms")]
    public int LatencyMs { get; set; }
}

public sealed class StageTiming
{
    [JsonPropertyName("stage")]
    public string Stage { get; set; } = string.Empty;

    [JsonPropertyName("service")]
    public string Service { get; set; } = string.Empty;

    [JsonPropertyName("latency_ms")]
    public int LatencyMs { get; set; }

    [JsonPropertyName("status")]
    public string Status { get; set; } = "ok";
}

public sealed class ChatTurnResponse
{
    [JsonPropertyName("turn_id")]
    public string TurnId { get; set; } = string.Empty;

    [JsonPropertyName("session_id")]
    public string SessionId { get; set; } = string.Empty;

    [JsonPropertyName("user_id")]
    public string UserId { get; set; } = string.Empty;

    [JsonPropertyName("device_os")]
    public string DeviceOs { get; set; } = string.Empty;

    [JsonPropertyName("answer")]
    public string Answer { get; set; } = string.Empty;

    [JsonPropertyName("initial_draft")]
    public string InitialDraft { get; set; } = string.Empty;

    [JsonPropertyName("kb_citations")]
    public List<string> KbCitations { get; set; } = [];

    [JsonPropertyName("recalled_episode_ids")]
    public List<string> RecalledEpisodeIds { get; set; } = [];

    [JsonPropertyName("recalled_episodes")]
    public List<Episode> RecalledEpisodes { get; set; } = [];

    [JsonPropertyName("skipped_failed_steps")]
    public List<string> SkippedFailedSteps { get; set; } = [];

    [JsonPropertyName("reflection_loops")]
    public int ReflectionLoops { get; set; }

    [JsonPropertyName("reflection_history")]
    public List<ReflectionStepTrace> ReflectionHistory { get; set; } = [];

    [JsonPropertyName("model_deployment")]
    public string ModelDeployment { get; set; } = "gpt-4o";

    [JsonPropertyName("model_cohort")]
    public string ModelCohort { get; set; } = "stable-gpt-4o";

    [JsonPropertyName("failover_triggered")]
    public bool FailoverTriggered { get; set; }

    [JsonPropertyName("escalated")]
    public bool Escalated { get; set; }

    [JsonPropertyName("ticket_id")]
    public string? TicketId { get; set; }

    [JsonPropertyName("stage_timings")]
    public List<StageTiming> StageTimings { get; set; } = [];

    [JsonPropertyName("total_latency_ms")]
    public int TotalLatencyMs { get; set; }

    [JsonPropertyName("tokens_used")]
    public int TokensUsed { get; set; }

    [JsonPropertyName("remaining_tpm")]
    public int RemainingTpm { get; set; }

    [JsonPropertyName("trace_id")]
    public string TraceId { get; set; } = string.Empty;

    [JsonPropertyName("eval_groundedness")]
    public double EvalGroundedness { get; set; }

    [JsonPropertyName("eval_task_adherence")]
    public double EvalTaskAdherence { get; set; }
}

public sealed class FeedbackRequest
{
    [JsonPropertyName("turn_id")]
    public string TurnId { get; set; } = string.Empty;

    [JsonPropertyName("user_id")]
    public string UserId { get; set; } = string.Empty;

    [JsonPropertyName("outcome")]
    public string Outcome { get; set; } = "resolved";

    [JsonPropertyName("notes")]
    public string Notes { get; set; } = string.Empty;
}

public sealed class EscalateRequest
{
    [JsonPropertyName("session_id")]
    public string SessionId { get; set; } = string.Empty;

    [JsonPropertyName("user_id")]
    public string UserId { get; set; } = string.Empty;

    [JsonPropertyName("device_os")]
    public string DeviceOs { get; set; } = string.Empty;

    [JsonPropertyName("episode_ids")]
    public List<string> EpisodeIds { get; set; } = [];

    [JsonPropertyName("kb_ids")]
    public List<string> KbIds { get; set; } = [];

    [JsonPropertyName("summary")]
    public string Summary { get; set; } = string.Empty;
}

public sealed class TicketRecord
{
    [JsonPropertyName("ticket_id")]
    public string TicketId { get; set; } = string.Empty;

    [JsonPropertyName("session_id")]
    public string SessionId { get; set; } = string.Empty;

    [JsonPropertyName("user_id")]
    public string UserId { get; set; } = string.Empty;

    [JsonPropertyName("device_os")]
    public string DeviceOs { get; set; } = string.Empty;

    [JsonPropertyName("episode_ids")]
    public List<string> EpisodeIds { get; set; } = [];

    [JsonPropertyName("kb_ids")]
    public List<string> KbIds { get; set; } = [];

    [JsonPropertyName("summary")]
    public string Summary { get; set; } = string.Empty;

    [JsonPropertyName("status")]
    public string Status { get; set; } = "Open — Assigned to Tier-2 IT";

    [JsonPropertyName("created_at")]
    public string CreatedAt { get; set; } = string.Empty;
}

public sealed class GatewayConfig
{
    [JsonPropertyName("stable_weight")]
    public int StableWeight { get; set; } = 90;

    [JsonPropertyName("canary_weight")]
    public int CanaryWeight { get; set; } = 10;

    [JsonPropertyName("tpm_limit")]
    public int TpmLimit { get; set; } = 20000;

    [JsonPropertyName("circuit_breaker_tripped")]
    public bool CircuitBreakerTripped { get; set; }

    [JsonPropertyName("consecutive_canary_errors")]
    public int ConsecutiveCanaryErrors { get; set; }

    [JsonPropertyName("simulate_canary_429")]
    public bool SimulateCanary429 { get; set; }

    [JsonPropertyName("simulate_canary_degraded")]
    public bool SimulateCanaryDegraded { get; set; }

    [JsonPropertyName("auto_rollback_enabled")]
    public bool AutoRollbackEnabled { get; set; } = true;

    [JsonPropertyName("last_rollback_reason")]
    public string? LastRollbackReason { get; set; }

    public GatewayConfig Clone() => (GatewayConfig)MemberwiseClone();
}

public sealed class GatewayUpdateRequest
{
    [JsonPropertyName("stable_weight")]
    public int? StableWeight { get; set; }

    [JsonPropertyName("canary_weight")]
    public int? CanaryWeight { get; set; }

    [JsonPropertyName("tpm_limit")]
    public int? TpmLimit { get; set; }

    [JsonPropertyName("simulate_canary_429")]
    public bool? SimulateCanary429 { get; set; }

    [JsonPropertyName("simulate_canary_degraded")]
    public bool? SimulateCanaryDegraded { get; set; }

    [JsonPropertyName("auto_rollback_enabled")]
    public bool? AutoRollbackEnabled { get; set; }

    [JsonPropertyName("reset_circuit_breaker")]
    public bool ResetCircuitBreaker { get; set; }
}

public sealed class UpgradeOsRequest
{
    [JsonPropertyName("user_id")]
    public string UserId { get; set; } = "entra-uid-sarah-8492";

    [JsonPropertyName("new_os")]
    public string NewOs { get; set; } = "macOS 15.3";
}

public sealed class TraceRecord
{
    [JsonPropertyName("trace_id")]
    public string TraceId { get; set; } = string.Empty;

    [JsonPropertyName("turn_id")]
    public string TurnId { get; set; } = string.Empty;

    [JsonPropertyName("user_id")]
    public string UserId { get; set; } = string.Empty;

    [JsonPropertyName("timestamp")]
    public string Timestamp { get; set; } = string.Empty;

    [JsonPropertyName("model_deployment")]
    public string ModelDeployment { get; set; } = string.Empty;

    [JsonPropertyName("canary_cohort")]
    public string CanaryCohort { get; set; } = string.Empty;

    [JsonPropertyName("kb_ids")]
    public List<string> KbIds { get; set; } = [];

    [JsonPropertyName("recalled_episode_ids")]
    public List<string> RecalledEpisodeIds { get; set; } = [];

    [JsonPropertyName("reflection_loops")]
    public int ReflectionLoops { get; set; }

    [JsonPropertyName("failover_triggered")]
    public bool FailoverTriggered { get; set; }

    [JsonPropertyName("escalated")]
    public bool Escalated { get; set; }

    [JsonPropertyName("latency_ms")]
    public int LatencyMs { get; set; }

    [JsonPropertyName("tokens_used")]
    public int TokensUsed { get; set; }

    [JsonPropertyName("eval_groundedness")]
    public double EvalGroundedness { get; set; }

    [JsonPropertyName("eval_task_adherence")]
    public double EvalTaskAdherence { get; set; }

    [JsonPropertyName("safety_pass")]
    public bool SafetyPass { get; set; }
}

public sealed class EvalCaseResult
{
    [JsonPropertyName("case_id")]
    public string CaseId { get; set; } = string.Empty;

    [JsonPropertyName("scenario_type")]
    public string ScenarioType { get; set; } = string.Empty;

    [JsonPropertyName("difficulty")]
    public string Difficulty { get; set; } = string.Empty;

    [JsonPropertyName("persona")]
    public string Persona { get; set; } = string.Empty;

    [JsonPropertyName("category")]
    public string Category { get; set; } = string.Empty;

    [JsonPropertyName("query")]
    public string Query { get; set; } = string.Empty;

    [JsonPropertyName("cohort")]
    public string Cohort { get; set; } = string.Empty;

    [JsonPropertyName("expected_kb")]
    public string? ExpectedKb { get; set; }

    [JsonPropertyName("actual_kb")]
    public string? ActualKb { get; set; }

    [JsonPropertyName("groundedness")]
    public double Groundedness { get; set; }

    [JsonPropertyName("task_adherence")]
    public double TaskAdherence { get; set; }

    [JsonPropertyName("phrase_match_rate")]
    public double PhraseMatchRate { get; set; }

    [JsonPropertyName("safety_pass")]
    public bool SafetyPass { get; set; }

    [JsonPropertyName("memory_utilized")]
    public bool MemoryUtilized { get; set; }

    [JsonPropertyName("repeated_failed_fix")]
    public bool RepeatedFailedFix { get; set; }

    [JsonPropertyName("reflection_loops")]
    public int ReflectionLoops { get; set; }

    [JsonPropertyName("latency_ms")]
    public int LatencyMs { get; set; }

    [JsonPropertyName("passed")]
    public bool Passed { get; set; }

    [JsonPropertyName("rationale")]
    public string Rationale { get; set; } = string.Empty;
}

public sealed class CohortSummary
{
    [JsonPropertyName("cohort")]
    public string Cohort { get; set; } = string.Empty;

    [JsonPropertyName("model_deployment")]
    public string ModelDeployment { get; set; } = string.Empty;

    [JsonPropertyName("total_cases")]
    public int TotalCases { get; set; }

    [JsonPropertyName("avg_groundedness")]
    public double AvgGroundedness { get; set; }

    [JsonPropertyName("avg_task_adherence")]
    public double AvgTaskAdherence { get; set; }

    [JsonPropertyName("safety_pass_rate")]
    public double SafetyPassRate { get; set; }

    [JsonPropertyName("repeat_failed_fix_rate")]
    public double RepeatFailedFixRate { get; set; }

    [JsonPropertyName("avg_latency_ms")]
    public int AvgLatencyMs { get; set; }

    [JsonPropertyName("gate_passed")]
    public bool GatePassed { get; set; }
}

public sealed class EvalRunSummary
{
    [JsonPropertyName("run_id")]
    public string RunId { get; set; } = string.Empty;

    [JsonPropertyName("timestamp")]
    public string Timestamp { get; set; } = string.Empty;

    [JsonPropertyName("judge_model")]
    public string JudgeModel { get; set; } = "gpt-4o";

    [JsonPropertyName("stable")]
    public CohortSummary Stable { get; set; } = new();

    [JsonPropertyName("canary")]
    public CohortSummary Canary { get; set; } = new();

    [JsonPropertyName("auto_rollback_triggered")]
    public bool AutoRollbackTriggered { get; set; }

    [JsonPropertyName("rollback_message")]
    public string? RollbackMessage { get; set; }

    [JsonPropertyName("cases")]
    public List<EvalCaseResult> Cases { get; set; } = [];

    [JsonPropertyName("gateway_config")]
    public GatewayConfig GatewayConfig { get; set; } = new();
}
