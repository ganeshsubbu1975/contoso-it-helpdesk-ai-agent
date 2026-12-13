using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ContosoItAgent.Core.Abstractions;
using ContosoItAgent.Core.Configuration;
using ContosoItAgent.Core.Models;
using ContosoItAgent.Core.Services;

namespace ContosoItAgent.Core.Azure;

/// <summary>
/// Live Azure AI Search client querying and indexing the externalized IT runbooks (<c>it-runbooks-idx</c>).
/// </summary>
public sealed class AzureAiSearchKnowledgeBase : IKnowledgeBase
{
    private const string SearchScope = "https://search.azure.com/.default";
    private const string ApiVersion = "2024-07-01";

    private readonly HttpClient _http;
    private readonly AzureHostingOptions _options;
    private readonly IAzureTokenProvider _tokenProvider;
    private readonly KnowledgeBaseIndex _localCache;

    public string SourceName => $"Azure AI Search ({_options.SearchIndexName})";

    private sealed class SearchApiResponse
    {
        [JsonPropertyName("value")]
        public List<SearchHitDoc> Value { get; set; } = [];
    }

    private sealed class SearchHitDoc
    {
        [JsonPropertyName("@search.score")]
        public double SearchScore { get; set; }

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

    public AzureAiSearchKnowledgeBase(
        HttpClient http,
        AzureHostingOptions options,
        IAzureTokenProvider tokenProvider,
        string? localRunbooksPath = null)
    {
        _http = http;
        _options = options;
        _tokenProvider = tokenProvider;
        _localCache = new KnowledgeBaseIndex(localRunbooksPath);
    }

    public IReadOnlyList<KnowledgeArticle> ListAll() => _localCache.ListAll();

    public IReadOnlyList<string> ListCategories() => _localCache.ListCategories();

    public int Reload() => _localCache.Reload();

    public List<(KnowledgeArticle Article, double Score)> Search(
        string query,
        int topK = 2,
        double minScore = 0.35,
        string? categoryFilter = null)
        => SearchAsync(query, topK, minScore, categoryFilter).GetAwaiter().GetResult();

    public async Task<List<(KnowledgeArticle Article, double Score)>> SearchAsync(
        string query,
        int topK = 2,
        double minScore = 0.35,
        string? categoryFilter = null,
        CancellationToken ct = default)
    {
        var baseUrl = _options.SearchEndpoint.TrimEnd('/');
        var url = $"{baseUrl}/indexes/{Uri.EscapeDataString(_options.SearchIndexName)}/docs/search?api-version={ApiVersion}";

        var body = new Dictionary<string, object?>
        {
            ["search"] = query,
            ["top"] = topK,
            ["queryType"] = "semantic",
            ["semanticConfiguration"] = "it-runbooks-semantic",
            ["select"] = "kb_id,title,category,effective_date,summary,primary_step,advanced_step,security_note,content"
        };

        if (!string.IsNullOrWhiteSpace(categoryFilter))
        {
            body["filter"] = $"category eq '{categoryFilter.Replace("'", "''", StringComparison.Ordinal)}'";
        }

        using var req = await CreateAuthorizedRequestAsync(HttpMethod.Post, url, body, ct).ConfigureAwait(false);
        using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
        var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();

        var parsed = JsonSerializer.Deserialize<SearchApiResponse>(json);
        if (parsed is null || parsed.Value.Count == 0)
        {
            return [];
        }

        return parsed.Value
            .Where(d => d.SearchScore >= minScore)
            .Take(topK)
            .Select(d => (new KnowledgeArticle
            {
                KbId = d.KbId,
                Title = d.Title,
                Category = d.Category,
                EffectiveDate = d.EffectiveDate,
                Summary = d.Summary,
                PrimaryStep = d.PrimaryStep,
                AdvancedStep = d.AdvancedStep,
                SecurityNote = d.SecurityNote,
                Content = d.Content
            }, Math.Round(d.SearchScore, 4)))
            .ToList();
    }

    public async Task<int> IngestFromLocalJsonAsync(string runbooksJsonPath, CancellationToken ct = default)
    {
        if (!File.Exists(runbooksJsonPath))
        {
            throw new FileNotFoundException($"Runbooks JSON file not found at '{runbooksJsonPath}'.", runbooksJsonPath);
        }

        var json = await File.ReadAllTextAsync(runbooksJsonPath, ct).ConfigureAwait(false);
        var articles = JsonSerializer.Deserialize<List<KnowledgeArticle>>(json) ?? [];
        var baseUrl = _options.SearchEndpoint.TrimEnd('/');

        // 1. Ensure search index schema exists
        var indexUrl = $"{baseUrl}/indexes/{Uri.EscapeDataString(_options.SearchIndexName)}?api-version={ApiVersion}";
        var schema = BuildIndexSchema(_options.SearchIndexName);
        using (var idxReq = await CreateAuthorizedRequestAsync(HttpMethod.Put, indexUrl, schema, ct).ConfigureAwait(false))
        {
            using var idxResp = await _http.SendAsync(idxReq, ct).ConfigureAwait(false);
            idxResp.EnsureSuccessStatusCode();
        }

        // 2. Upload all runbook documents using mergeOrUpload
        var docsUrl = $"{baseUrl}/indexes/{Uri.EscapeDataString(_options.SearchIndexName)}/docs/index?api-version={ApiVersion}";
        var batch = new
        {
            value = articles.Select(a => new
            {
                @searchAction = "mergeOrUpload",
                kb_id = a.KbId,
                title = a.Title,
                category = a.Category,
                effective_date = a.EffectiveDate,
                summary = a.Summary,
                primary_step = a.PrimaryStep,
                advanced_step = a.AdvancedStep,
                security_note = a.SecurityNote,
                content = a.Content
            }).ToList()
        };

        var payloadJson = JsonSerializer.Serialize(batch).Replace("\"searchAction\"", "\"@search.action\"", StringComparison.Ordinal);
        using var uploadReq = new HttpRequestMessage(HttpMethod.Post, docsUrl)
        {
            Content = new StringContent(payloadJson, Encoding.UTF8, "application/json")
        };
        await ApplyAuthHeadersAsync(uploadReq, ct).ConfigureAwait(false);

        using var uploadResp = await _http.SendAsync(uploadReq, ct).ConfigureAwait(false);
        uploadResp.EnsureSuccessStatusCode();

        _localCache.Reload();
        return articles.Count;
    }

    private async Task<HttpRequestMessage> CreateAuthorizedRequestAsync(HttpMethod method, string url, object payload, CancellationToken ct)
    {
        var req = new HttpRequestMessage(method, url)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        };
        await ApplyAuthHeadersAsync(req, ct).ConfigureAwait(false);
        return req;
    }

    private async Task ApplyAuthHeadersAsync(HttpRequestMessage req, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(_options.SearchApiKey))
        {
            req.Headers.TryAddWithoutValidation("api-key", _options.SearchApiKey);
            return;
        }

        var token = await _tokenProvider.GetTokenAsync(SearchScope, ct).ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(token))
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }
    }

    private static object BuildIndexSchema(string indexName) => new
    {
        name = indexName,
        fields = new object[]
        {
            new { name = "kb_id", type = "Edm.String", key = true, filterable = true, sortable = true },
            new { name = "title", type = "Edm.String", searchable = true, analyzer = "en.microsoft" },
            new { name = "category", type = "Edm.String", filterable = true, facetable = true, searchable = true },
            new { name = "effective_date", type = "Edm.String", filterable = true, sortable = true },
            new { name = "summary", type = "Edm.String", searchable = true, analyzer = "en.microsoft" },
            new { name = "primary_step", type = "Edm.String", searchable = true },
            new { name = "advanced_step", type = "Edm.String", searchable = true },
            new { name = "security_note", type = "Edm.String", searchable = true },
            new { name = "content", type = "Edm.String", searchable = true, analyzer = "en.microsoft" }
        },
        semantic = new
        {
            configurations = new object[]
            {
                new
                {
                    name = "it-runbooks-semantic",
                    prioritizedFields = new
                    {
                        titleField = new { fieldName = "title" },
                        prioritizedContentFields = new object[]
                        {
                            new { fieldName = "summary" },
                            new { fieldName = "content" }
                        },
                        prioritizedKeywordsFields = new object[]
                        {
                            new { fieldName = "category" }
                        }
                    }
                }
            }
        }
    };
}
