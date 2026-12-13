using ContosoItAgent.Core.Models;

namespace ContosoItAgent.Core.Abstractions;

/// <summary>
/// Enterprise IT runbook knowledge base backed either by local JSON hybrid search or Azure AI Search.
/// </summary>
public interface IKnowledgeBase
{
    string SourceName { get; }
    IReadOnlyList<KnowledgeArticle> ListAll();
    IReadOnlyList<string> ListCategories();
    List<(KnowledgeArticle Article, double Score)> Search(
        string query,
        int topK = 2,
        double minScore = 0.35,
        string? categoryFilter = null);
    int Reload();
    Task<int> IngestFromLocalJsonAsync(string runbooksJsonPath, CancellationToken ct = default);
}

/// <summary>
/// Scoped episodic memory store partitioned by /user_id (Local JSON emulator or Azure Cosmos DB NoSQL).
/// </summary>
public interface IEpisodicMemoryStore
{
    string BackendName { get; }
    Episode UpsertEpisode(Episode ep);
    List<Episode> ListForUser(string userId, bool includeSuperseded = true);
    List<Episode> Recall(string userId, string query, int topK = 5);
    Episode ConsolidateAndSave(
        string userId,
        string deviceOs,
        string category,
        string symptom,
        string actionTaken,
        string outcome,
        string kbCited,
        string modelCohort,
        int ttlDays = 90);
    int UpgradeUserOs(string userId, string newOs);
    int PurgeUser(string userId);
    int ResetDemoData();
    TicketRecord SaveTicket(TicketRecord ticket);
    List<TicketRecord> ListTickets(int limit = 25);
    void SaveTrace(TraceRecord trace);
    List<TraceRecord> ListTraces(int limit = 50);
}

/// <summary>
/// Request payload for primary draft or revision generation through the AI Gateway.
/// </summary>
public sealed record LlmDraftRequest(
    string UserId,
    string Query,
    string DeviceOs,
    IReadOnlyList<KnowledgeArticle> KbArticles,
    IReadOnlyList<Episode> RecalledEpisodes,
    CritiqueResult? Critique,
    string? ForceCohortHeader,
    bool Simulate429,
    bool IsRevision);

/// <summary>
/// Result returned from primary draft or revision generation.
/// </summary>
public sealed record LlmDraftResult(
    string Draft,
    string ModelDeployment,
    string CanaryCohort,
    bool FailoverTriggered,
    int RemainingTpm,
    int TokensUsed,
    int RoutingLatencyMs,
    int InferenceLatencyMs);

/// <summary>
/// Request payload for utility model (GPT-4o-mini) self-reflection critique.
/// </summary>
public sealed record LlmCritiqueRequest(
    string UserId,
    string Query,
    string Draft,
    IReadOnlyList<KnowledgeArticle> KbArticles,
    IReadOnlyList<Episode> RecalledEpisodes);

/// <summary>
/// Structured critique result and gateway telemetry from the utility model.
/// </summary>
public sealed record LlmCritiqueResult(
    CritiqueResult Critique,
    string UtilityDeployment,
    int RemainingTpm,
    int TokensUsed,
    int LatencyMs);

/// <summary>
/// Abstraction over primary draft generation and GPT-4o-mini critique (Local Simulator or Azure APIM AI Gateway).
/// </summary>
public interface ILlmInferenceClient
{
    string BackendName { get; }
    Task<LlmDraftResult> GenerateDraftAsync(LlmDraftRequest request, CancellationToken ct = default);
    Task<LlmCritiqueResult> CritiqueDraftAsync(LlmCritiqueRequest request, CancellationToken ct = default);
}

/// <summary>
/// Provides Microsoft Entra ID / Managed Identity access tokens for Azure data-plane APIs.
/// </summary>
public interface IAzureTokenProvider
{
    Task<string> GetTokenAsync(string scope, CancellationToken ct = default);
}
