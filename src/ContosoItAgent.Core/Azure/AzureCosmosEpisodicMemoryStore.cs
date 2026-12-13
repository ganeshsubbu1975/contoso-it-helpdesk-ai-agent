using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ContosoItAgent.Core.Abstractions;
using ContosoItAgent.Core.Configuration;
using ContosoItAgent.Core.Models;
using ContosoItAgent.Core.Services;

namespace ContosoItAgent.Core.Azure;

/// <summary>
/// Live Azure Cosmos DB NoSQL episodic memory store partitioned by <c>/user_id</c> with 90-day TTL and Entra/Key auth.
/// </summary>
public sealed class AzureCosmosEpisodicMemoryStore : IEpisodicMemoryStore
{
    private const string CosmosScope = "https://cosmos.azure.com/.default";
    private const string CosmosApiVersion = "2018-12-31";
    private const string SystemTicketsPartition = "__tickets__";
    private const string SystemTracesPartition = "__traces__";

    private readonly HttpClient _http;
    private readonly AzureHostingOptions _options;
    private readonly IAzureTokenProvider _tokenProvider;
    private readonly Lock _cacheLock = new();
    private readonly List<TicketRecord> _ticketCache = [];
    private readonly List<TraceRecord> _traceCache = [];

    public string BackendName => $"Azure Cosmos DB ({_options.CosmosDatabaseName}/{_options.CosmosEpisodesContainer})";

    private sealed class CosmosEpisodeDocument
    {
        [JsonPropertyName("id")]
        public string Id { get; set; } = string.Empty;

        [JsonPropertyName("doc_type")]
        public string DocType { get; set; } = "episode";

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
        public string Status { get; set; } = "active";

        [JsonPropertyName("updated_at")]
        public string UpdatedAt { get; set; } = string.Empty;

        [JsonPropertyName("ttl_days")]
        public int TtlDays { get; set; } = 90;

        [JsonPropertyName("ttl")]
        public int TtlSeconds { get; set; } = 90 * 86400;
    }

    private sealed class CosmosQueryResult<T>
    {
        [JsonPropertyName("Documents")]
        public List<T> Documents { get; set; } = [];
    }

    public AzureCosmosEpisodicMemoryStore(
        HttpClient http,
        AzureHostingOptions options,
        IAzureTokenProvider tokenProvider)
    {
        _http = http;
        _options = options;
        _tokenProvider = tokenProvider;
    }

    private string BaseEndpoint => _options.CosmosEndpoint.TrimEnd('/');
    private string DocsResourceId => $"dbs/{_options.CosmosDatabaseName}/colls/{_options.CosmosEpisodesContainer}";
    private string DocsUrl => $"{BaseEndpoint}/{DocsResourceId}/docs";

    public Episode UpsertEpisode(Episode ep)
        => UpsertEpisodeAsync(ep).GetAwaiter().GetResult();

    public async Task<Episode> UpsertEpisodeAsync(Episode ep, CancellationToken ct = default)
    {
        var doc = new CosmosEpisodeDocument
        {
            Id = ep.EpisodeId,
            DocType = "episode",
            EpisodeId = ep.EpisodeId,
            UserId = ep.UserId,
            DeviceOs = ep.DeviceOs,
            Category = ep.Category,
            Symptom = ep.Symptom,
            StepsTried = ep.StepsTried,
            KbCited = ep.KbCited,
            ModelCohort = ep.ModelCohort,
            Status = ep.Status,
            UpdatedAt = string.IsNullOrWhiteSpace(ep.UpdatedAt) ? UtcNowIso() : ep.UpdatedAt,
            TtlDays = ep.TtlDays > 0 ? ep.TtlDays : 90,
            TtlSeconds = Math.Max(1, ep.TtlDays > 0 ? ep.TtlDays : 90) * 86400
        };

        using var req = await CreateCosmosRequestAsync(
            HttpMethod.Post,
            DocsUrl,
            resourceType: "docs",
            resourceId: DocsResourceId,
            partitionKey: ep.UserId,
            jsonBody: JsonSerializer.Serialize(doc),
            isUpsert: true,
            isQuery: false,
            ct: ct).ConfigureAwait(false);

        using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        return ep;
    }

    public List<Episode> ListForUser(string userId, bool includeSuperseded = true)
        => ListForUserAsync(userId, includeSuperseded).GetAwaiter().GetResult();

    public async Task<List<Episode>> ListForUserAsync(string userId, bool includeSuperseded = true, CancellationToken ct = default)
    {
        var sql = includeSuperseded
            ? "SELECT * FROM c WHERE c.user_id = @uid AND (NOT IS_DEFINED(c.doc_type) OR c.doc_type = 'episode') ORDER BY c.updated_at DESC"
            : "SELECT * FROM c WHERE c.user_id = @uid AND (NOT IS_DEFINED(c.doc_type) OR c.doc_type = 'episode') AND c.status = 'active' ORDER BY c.updated_at DESC";

        var queryPayload = JsonSerializer.Serialize(new
        {
            query = sql,
            parameters = new[] { new { name = "@uid", value = userId } }
        });

        using var req = await CreateCosmosRequestAsync(
            HttpMethod.Post,
            DocsUrl,
            resourceType: "docs",
            resourceId: DocsResourceId,
            partitionKey: userId,
            jsonBody: queryPayload,
            isUpsert: false,
            isQuery: true,
            ct: ct).ConfigureAwait(false);

        using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();

        var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        var result = JsonSerializer.Deserialize<CosmosQueryResult<CosmosEpisodeDocument>>(json);
        if (result is null)
        {
            return [];
        }

        return result.Documents.Select(ToEpisode).ToList();
    }

    public List<Episode> Recall(string userId, string query, int topK = 5)
    {
        var active = ListForUser(userId, includeSuperseded: false);
        if (active.Count == 0)
        {
            return [];
        }

        var qVec = VectorMath.EmbedText(query);
        var qLower = query.ToLowerInvariant();
        var qTokens = VectorMath.Tokenize(qLower);
        var scored = new List<(double Score, Episode Ep)>();

        foreach (var ep in active)
        {
            var epVec = VectorMath.EmbedText($"{ep.Category} {ep.DeviceOs} {ep.Symptom} {ep.KbCited}");
            var sim = Math.Max(0.0, VectorMath.CosineSimilarity(qVec, epVec));
            var epTokens = VectorMath.Tokenize($"{ep.Category} {ep.Symptom}");
            var overlap = qTokens.Count(t => t.Length >= 3 && epTokens.Contains(t));
            var catBonus = qLower.Contains(ep.Category.ToLowerInvariant(), StringComparison.Ordinal) ? 0.25 : 0.0;
            var score = sim + catBonus + Math.Min(0.45, overlap * 0.12);
            if (score >= 0.12 || catBonus > 0 || overlap >= 1)
            {
                scored.Add((score, ep));
            }
        }

        return scored.OrderByDescending(x => x.Score).Take(topK).Select(x => x.Ep).ToList();
    }

    public Episode ConsolidateAndSave(
        string userId,
        string deviceOs,
        string category,
        string symptom,
        string actionTaken,
        string outcome,
        string kbCited,
        string modelCohort,
        int ttlDays = 90)
    {
        var existingEpisodes = ListForUser(userId, includeSuperseded: false);
        var match = existingEpisodes.FirstOrDefault(e =>
            string.Equals(e.Category, category, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(e.DeviceOs, deviceOs, StringComparison.OrdinalIgnoreCase));

        if (match is not null)
        {
            var step = match.StepsTried.FirstOrDefault(s => string.Equals(s.Action, actionTaken, StringComparison.OrdinalIgnoreCase));
            if (step is not null)
            {
                step.Outcome = outcome;
            }
            else
            {
                match.StepsTried.Add(new StepAttempt { Action = actionTaken, Outcome = outcome });
            }
            if (!string.IsNullOrWhiteSpace(kbCited))
            {
                match.KbCited = kbCited;
            }
            match.ModelCohort = modelCohort;
            match.UpdatedAt = UtcNowIso();
            match.TtlDays = ttlDays;
            return UpsertEpisode(match);
        }

        var created = new Episode
        {
            EpisodeId = $"ep-{Guid.NewGuid().ToString("N")[..5]}",
            UserId = userId,
            DeviceOs = deviceOs,
            Category = category,
            Symptom = symptom.Length > 180 ? symptom[..180] : symptom,
            StepsTried = [new StepAttempt { Action = actionTaken, Outcome = outcome }],
            KbCited = kbCited,
            ModelCohort = modelCohort,
            Status = "active",
            UpdatedAt = UtcNowIso(),
            TtlDays = ttlDays
        };
        return UpsertEpisode(created);
    }

    public int UpgradeUserOs(string userId, string newOs)
    {
        int superseded = 0;
        var active = ListForUser(userId, includeSuperseded: false);
        foreach (var ep in active)
        {
            if (!string.Equals(ep.DeviceOs, newOs, StringComparison.OrdinalIgnoreCase))
            {
                ep.Status = "superseded";
                ep.UpdatedAt = UtcNowIso();
                UpsertEpisode(ep);
                superseded++;
            }
        }
        return superseded;
    }

    public int PurgeUser(string userId)
        => PurgeUserAsync(userId).GetAwaiter().GetResult();

    public async Task<int> PurgeUserAsync(string userId, CancellationToken ct = default)
    {
        var episodes = await ListForUserAsync(userId, includeSuperseded: true, ct).ConfigureAwait(false);
        int deleted = 0;
        foreach (var ep in episodes)
        {
            var itemResourceId = $"{DocsResourceId}/docs/{ep.EpisodeId}";
            var itemUrl = $"{BaseEndpoint}/{itemResourceId}";
            using var req = await CreateCosmosRequestAsync(
                HttpMethod.Delete,
                itemUrl,
                resourceType: "docs",
                resourceId: itemResourceId,
                partitionKey: userId,
                jsonBody: null,
                isUpsert: false,
                isQuery: false,
                ct: ct).ConfigureAwait(false);

            using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
            if (resp.IsSuccessStatusCode)
            {
                deleted++;
            }
        }
        return deleted;
    }

    public int ResetDemoData()
    {
        var seeds = new EpisodicMemoryStore(persistencePath: null, seed: true).ListForUser("entra-uid-sarah-8492")
            .Concat(new EpisodicMemoryStore(persistencePath: null, seed: true).ListForUser("entra-uid-marcus-3107"))
            .Concat(new EpisodicMemoryStore(persistencePath: null, seed: true).ListForUser("entra-uid-priya-5514"))
            .ToList();

        foreach (var ep in seeds)
        {
            UpsertEpisode(ep);
        }
        return seeds.Count;
    }

    public TicketRecord SaveTicket(TicketRecord ticket)
    {
        lock (_cacheLock)
        {
            _ticketCache.Insert(0, ticket);
        }

        var payload = JsonSerializer.Serialize(new
        {
            id = ticket.TicketId,
            doc_type = "ticket",
            user_id = SystemTicketsPartition,
            ticket.TicketId,
            ticket.SessionId,
            owner_user_id = ticket.UserId,
            ticket.DeviceOs,
            ticket.EpisodeIds,
            ticket.KbIds,
            ticket.Summary,
            ticket.Status,
            ticket.CreatedAt,
            ttl = 90 * 86400
        });

        using var req = CreateCosmosRequestAsync(
            HttpMethod.Post,
            DocsUrl,
            resourceType: "docs",
            resourceId: DocsResourceId,
            partitionKey: SystemTicketsPartition,
            jsonBody: payload,
            isUpsert: true,
            isQuery: false,
            ct: CancellationToken.None).GetAwaiter().GetResult();

        using var resp = _http.SendAsync(req).GetAwaiter().GetResult();
        resp.EnsureSuccessStatusCode();
        return ticket;
    }

    public List<TicketRecord> ListTickets(int limit = 25)
    {
        lock (_cacheLock)
        {
            return _ticketCache.Take(limit).ToList();
        }
    }

    public void SaveTrace(TraceRecord trace)
    {
        lock (_cacheLock)
        {
            _traceCache.Insert(0, trace);
            if (_traceCache.Count > 200)
            {
                _traceCache.RemoveRange(200, _traceCache.Count - 200);
            }
        }

        var payload = JsonSerializer.Serialize(new
        {
            id = trace.TraceId,
            doc_type = "trace",
            user_id = SystemTracesPartition,
            trace.TraceId,
            trace.TurnId,
            owner_user_id = trace.UserId,
            trace.Timestamp,
            trace.ModelDeployment,
            trace.CanaryCohort,
            trace.KbIds,
            trace.RecalledEpisodeIds,
            trace.ReflectionLoops,
            trace.FailoverTriggered,
            trace.Escalated,
            trace.LatencyMs,
            trace.TokensUsed,
            trace.EvalGroundedness,
            trace.EvalTaskAdherence,
            trace.SafetyPass,
            ttl = 30 * 86400
        });

        using var req = CreateCosmosRequestAsync(
            HttpMethod.Post,
            DocsUrl,
            resourceType: "docs",
            resourceId: DocsResourceId,
            partitionKey: SystemTracesPartition,
            jsonBody: payload,
            isUpsert: true,
            isQuery: false,
            ct: CancellationToken.None).GetAwaiter().GetResult();

        using var resp = _http.SendAsync(req).GetAwaiter().GetResult();
        resp.EnsureSuccessStatusCode();
    }

    public List<TraceRecord> ListTraces(int limit = 50)
    {
        lock (_cacheLock)
        {
            return _traceCache.Take(limit).ToList();
        }
    }

    private async Task<HttpRequestMessage> CreateCosmosRequestAsync(
        HttpMethod method,
        string url,
        string resourceType,
        string resourceId,
        string partitionKey,
        string? jsonBody,
        bool isUpsert,
        bool isQuery,
        CancellationToken ct)
    {
        var req = new HttpRequestMessage(method, url);
        var rfcDate = DateTime.UtcNow.ToString("r", CultureInfo.InvariantCulture);

        req.Headers.TryAddWithoutValidation("x-ms-version", CosmosApiVersion);
        req.Headers.TryAddWithoutValidation("x-ms-date", rfcDate);
        req.Headers.TryAddWithoutValidation("x-ms-documentdb-partitionkey", JsonSerializer.Serialize(new[] { partitionKey }));

        if (isUpsert)
        {
            req.Headers.TryAddWithoutValidation("x-ms-documentdb-is-upsert", "true");
        }

        if (isQuery)
        {
            req.Headers.TryAddWithoutValidation("x-ms-documentdb-isquery", "True");
            if (jsonBody is not null)
            {
                req.Content = new StringContent(jsonBody, Encoding.UTF8, "application/query+json");
            }
        }
        else if (jsonBody is not null)
        {
            req.Content = new StringContent(jsonBody, Encoding.UTF8, "application/json");
        }

        if (!string.IsNullOrWhiteSpace(_options.CosmosAccountKey))
        {
            var sig = BuildMasterKeyAuthHeader(method.Method, resourceType, resourceId, rfcDate, _options.CosmosAccountKey);
            req.Headers.TryAddWithoutValidation("Authorization", sig);
        }
        else
        {
            var token = await _tokenProvider.GetTokenAsync(CosmosScope, ct).ConfigureAwait(false);
            var aadAuth = Uri.EscapeDataString($"type=aad&ver=1.0&sig={token}");
            req.Headers.TryAddWithoutValidation("Authorization", aadAuth);
        }

        return req;
    }

    private static string BuildMasterKeyAuthHeader(string verb, string resourceType, string resourceId, string date, string masterKeyBase64)
    {
        var keyBytes = Convert.FromBase64String(masterKeyBase64);
        using var hmac = new HMACSHA256(keyBytes);
        var payload = $"{verb.ToLowerInvariant()}\n{resourceType.ToLowerInvariant()}\n{resourceId}\n{date.ToLowerInvariant()}\n\n";
        var hash = Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes(payload)));
        return Uri.EscapeDataString($"type=master&ver=1.0&sig={hash}");
    }

    private static Episode ToEpisode(CosmosEpisodeDocument d) => new()
    {
        EpisodeId = string.IsNullOrWhiteSpace(d.EpisodeId) ? d.Id : d.EpisodeId,
        UserId = d.UserId,
        DeviceOs = d.DeviceOs,
        Category = d.Category,
        Symptom = d.Symptom,
        StepsTried = d.StepsTried,
        KbCited = d.KbCited,
        ModelCohort = d.ModelCohort,
        Status = d.Status,
        UpdatedAt = d.UpdatedAt,
        TtlDays = d.TtlDays
    };

    private static string UtcNowIso() => DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
}
