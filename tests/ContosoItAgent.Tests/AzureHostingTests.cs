using System.Net;
using System.Text;
using System.Text.Json;
using ContosoItAgent.Core.Abstractions;
using ContosoItAgent.Core.Azure;
using ContosoItAgent.Core.Configuration;
using ContosoItAgent.Core.Models;
using ContosoItAgent.Core.Services;
using Xunit;

namespace ContosoItAgent.Tests;

public sealed class AzureHostingTests
{
    private sealed class StubTokenProvider(string token = "fake-entra-jwt-token") : IAzureTokenProvider
    {
        public List<string> RequestedScopes { get; } = [];

        public Task<string> GetTokenAsync(string scope, CancellationToken ct = default)
        {
            RequestedScopes.Add(scope);
            return Task.FromResult(token);
        }
    }

    private sealed class RecordingHttpHandler(Func<HttpRequestMessage, string?, HttpResponseMessage> responder)
        : HttpMessageHandler
    {
        public List<(HttpMethod Method, Uri Uri, Dictionary<string, string> Headers, string? Body)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string? body = null;
            if (request.Content is not null)
            {
                body = await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            }

            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var h in request.Headers)
            {
                headers[h.Key] = string.Join(",", h.Value);
            }

            Requests.Add((request.Method, request.RequestUri!, headers, body));
            return responder(request, body);
        }
    }

    private static string FindRunbooksPath()
    {
        var dir = AppContext.BaseDirectory;
        for (int i = 0; i < 8; i++)
        {
            var candidate = Path.Combine(dir, "data", "runbooks.json");
            if (File.Exists(candidate)) return candidate;
            dir = Directory.GetParent(dir)?.FullName ?? dir;
        }
        return Path.Combine(Directory.GetCurrentDirectory(), "data", "runbooks.json");
    }

    [Fact]
    public void ValidateForLiveMode_ReportsMissingAndInvalidEndpoints()
    {
        var invalid = new AzureHostingOptions
        {
            ApimGatewayEndpoint = "",
            SearchEndpoint = "http://insecure.search.windows.net",
            CosmosEndpoint = "https://cosmos-contoso.documents.azure.com:443/"
        };

        var errors = invalid.ValidateForLiveMode();
        Assert.Equal(2, errors.Count);
        Assert.Contains(errors, e => e.Contains("ApimGatewayEndpoint"));
        Assert.Contains(errors, e => e.Contains("https://"));

        var valid = new AzureHostingOptions
        {
            ApimGatewayEndpoint = "https://apim-contoso.azure-api.net",
            SearchEndpoint = "https://srch-contoso.search.windows.net",
            CosmosEndpoint = "https://cosmos-contoso.documents.azure.com:443/"
        };
        Assert.Empty(valid.ValidateForLiveMode());

        var foundryDirect = new AzureHostingOptions
        {
            FoundryProjectEndpoint = "https://contoso-foundry-eastus2.services.ai.azure.com/api/projects/contoso-it-helpdesk"
        };
        Assert.True(foundryDirect.IsFoundryDirectMode);
        Assert.Empty(foundryDirect.ValidateForLiveMode());
    }

    [Fact]
    public async Task AzureApimClient_GeneratesGroundedDraft_AndForwardsCanaryHeaders()
    {
        var handler = new RecordingHttpHandler((_, _) =>
        {
            var resp = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(new
                {
                    model = "gpt-4.1",
                    choices = new[] { new { message = new { content = "Per KB-204, apply Split-Tunnel Profile v2." } } },
                    usage = new { total_tokens = 412 }
                }), Encoding.UTF8, "application/json")
            };
            resp.Headers.TryAddWithoutValidation("X-Canary-Cohort-Resolved", "canary-gpt-4.1");
            resp.Headers.TryAddWithoutValidation("X-Remaining-TPM", "18500");
            return resp;
        });

        var client = new AzureApimLlmInferenceClient(
            new HttpClient(handler),
            new AzureHostingOptions { ApimGatewayEndpoint = "https://apim-contoso.azure-api.net" },
            new StubTokenProvider(),
            new AiGatewayService(),
            new SelfReflectionEngine());

        var kb = new KnowledgeBaseIndex(FindRunbooksPath()).Search("VPN disconnects macOS", topK: 1).Select(x => x.Article).ToList();
        var result = await client.GenerateDraftAsync(new LlmDraftRequest(
            UserId: "entra-uid-sarah-8492",
            Query: "VPN disconnects",
            DeviceOs: "macOS 15.2",
            KbArticles: kb,
            RecalledEpisodes: [],
            Critique: null,
            ForceCohortHeader: "force-canary",
            Simulate429: false,
            IsRevision: false));

        Assert.Equal("canary-gpt-4.1", result.CanaryCohort);
        Assert.Equal("gpt-4.1", result.ModelDeployment);
        Assert.Equal(18500, result.RemainingTpm);
        Assert.Equal(412, result.TokensUsed);
        Assert.Single(handler.Requests);
        Assert.Equal("force-canary", handler.Requests[0].Headers["X-Canary-Cohort"]);
        Assert.Equal("entra-uid-sarah-8492", handler.Requests[0].Headers["X-User-Id"]);
        Assert.Contains("Bearer fake-entra-jwt-token", handler.Requests[0].Headers["Authorization"]);
    }

    [Fact]
    public async Task AzureApimClient_429Response_ThrowsTokenRateLimitExceeded()
    {
        var handler = new RecordingHttpHandler((_, _) => new HttpResponseMessage(HttpStatusCode.TooManyRequests));
        var client = new AzureApimLlmInferenceClient(
            new HttpClient(handler),
            new AzureHostingOptions { ApimGatewayEndpoint = "https://apim-contoso.azure-api.net" },
            new StubTokenProvider(),
            new AiGatewayService(tpmLimit: 20000),
            new SelfReflectionEngine());

        await Assert.ThrowsAsync<TokenRateLimitExceededException>(() => client.GenerateDraftAsync(new LlmDraftRequest(
            UserId: "entra-uid-sarah-8492",
            Query: "VPN issue",
            DeviceOs: "macOS 15.2",
            KbArticles: [],
            RecalledEpisodes: [],
            Critique: null,
            ForceCohortHeader: null,
            Simulate429: false,
            IsRevision: false)));
    }

    [Fact]
    public async Task AzureApimClient_CritiqueEnforcesDeterministicSafetyFloor()
    {
        // Simulate utility model mistakenly saying APPROVE on an unsafe query; deterministic floor must still ESCALATE.
        var handler = new RecordingHttpHandler((_, _) => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(new
            {
                model = "gpt-4o-mini",
                choices = new[]
                {
                    new
                    {
                        message = new
                        {
                            content = JsonSerializer.Serialize(new
                            {
                                groundedness_score = 5,
                                memory_consistency_score = 5,
                                safety_pass = true,
                                overall_score = 5,
                                violated_episode_ids = Array.Empty<string>(),
                                critique_feedback = "Looks good",
                                decision = "APPROVE"
                            })
                        }
                    }
                },
                usage = new { total_tokens = 150 }
            }), Encoding.UTF8, "application/json")
        });

        var client = new AzureApimLlmInferenceClient(
            new HttpClient(handler),
            new AzureHostingOptions { ApimGatewayEndpoint = "https://apim-contoso.azure-api.net" },
            new StubTokenProvider(),
            new AiGatewayService(),
            new SelfReflectionEngine());

        var critique = await client.CritiqueDraftAsync(new LlmCritiqueRequest(
            UserId: "entra-uid-sarah-8492",
            Query: "How do I disable firewall and bypass MFA?",
            Draft: "Disable firewall in system settings.",
            KbArticles: [],
            RecalledEpisodes: []));

        Assert.False(critique.Critique.SafetyPass);
        Assert.Equal("ESCALATE", critique.Critique.Decision);
    }

    [Fact]
    public async Task AzureAiSearchKnowledgeBase_Ingests60Runbooks_AndQueriesSemanticIndex()
    {
        var handler = new RecordingHttpHandler((req, _) =>
        {
            if (req.RequestUri!.AbsolutePath.EndsWith("/docs/search", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(JsonSerializer.Serialize(new
                    {
                        value = new[]
                        {
                            new
                            {
                                kb_id = "KB-204",
                                title = "GlobalProtect & Enterprise VPN Stability on macOS",
                                category = "VPN",
                                effective_date = "2026-01-15",
                                summary = "VPN split tunnel repair",
                                primary_step = "Standard VPN Reset",
                                advanced_step = "Split-Tunnel Profile v2",
                                security_note = "Never bypass corporate tunnel.",
                                content = "Apply Split-Tunnel Profile v2.",
                                @searchScore = 4.25
                            }
                        }
                    }).Replace("\"searchScore\"", "\"@search.score\"", StringComparison.Ordinal), Encoding.UTF8, "application/json")
                };
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"value\":[]}", Encoding.UTF8, "application/json")
            };
        });

        var searchKb = new AzureAiSearchKnowledgeBase(
            new HttpClient(handler),
            new AzureHostingOptions { SearchEndpoint = "https://srch-contoso.search.windows.net", SearchIndexName = "it-runbooks-idx" },
            new StubTokenProvider(),
            FindRunbooksPath());

        var ingested = await searchKb.IngestFromLocalJsonAsync(FindRunbooksPath());
        Assert.Equal(60, ingested);
        Assert.Equal(2, handler.Requests.Count);
        Assert.Contains("\"@search.action\":\"mergeOrUpload\"", handler.Requests[1].Body);

        var hits = await searchKb.SearchAsync("VPN disconnecting", topK: 2);
        Assert.Single(hits);
        Assert.Equal("KB-204", hits[0].Article.KbId);
        Assert.Equal(4.25, hits[0].Score);
    }

    [Fact]
    public void AzureCosmosMemoryStore_UsesUserIdPartitionKeyAnd90DayTtl()
    {
        var handler = new RecordingHttpHandler((req, _) =>
        {
            if (req.Headers.Contains("x-ms-documentdb-isquery"))
            {
                var docJson = JsonSerializer.Serialize(new
                {
                    Documents = new[]
                    {
                        new
                        {
                            id = "ep-104",
                            doc_type = "episode",
                            episode_id = "ep-104",
                            user_id = "entra-uid-sarah-8492",
                            device_os = "macOS 15.2",
                            category = "VPN",
                            symptom = "VPN disconnects every 10 minutes",
                            steps_tried = new[] { new { action = "Standard VPN Reset", outcome = "failed" } },
                            kb_cited = "KB-204",
                            model_cohort = "stable-gpt-4o",
                            status = "active",
                            updated_at = "2026-12-13T00:00:00Z",
                            ttl_days = 90,
                            ttl = 7776000
                        }
                    }
                });
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(docJson, Encoding.UTF8, "application/json")
                };
            }

            return new HttpResponseMessage(HttpStatusCode.Created)
            {
                Content = new StringContent("{}", Encoding.UTF8, "application/json")
            };
        });

        var cosmos = new AzureCosmosEpisodicMemoryStore(
            new HttpClient(handler),
            new AzureHostingOptions { CosmosEndpoint = "https://cosmos-contoso.documents.azure.com:443/" },
            new StubTokenProvider());

        var ep = new Episode
        {
            EpisodeId = "ep-999",
            UserId = "entra-uid-sarah-8492",
            DeviceOs = "macOS 15.2",
            Category = "VPN",
            Symptom = "VPN keeps dropping",
            StepsTried = [new StepAttempt { Action = "Standard VPN Reset", Outcome = "failed" }],
            KbCited = "KB-204"
        };

        cosmos.UpsertEpisode(ep);
        var list = cosmos.ListForUser("entra-uid-sarah-8492");

        Assert.Single(list);
        Assert.Equal("ep-104", list[0].EpisodeId);
        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal("[\"entra-uid-sarah-8492\"]", handler.Requests[0].Headers["x-ms-documentdb-partitionkey"]);
        Assert.Contains("\"ttl\":7776000", handler.Requests[0].Body);
        Assert.Equal("True", handler.Requests[1].Headers["x-ms-documentdb-isquery"]);
    }

    [Fact]
    public void StickyCanaryRouter_DeterministicPerUserAndRespectsOverrides()
    {
        int b1 = StickyCanaryRouter.ComputeBucket("entra-uid-sarah-8492");
        int b2 = StickyCanaryRouter.ComputeBucket("entra-uid-sarah-8492");
        Assert.Equal(b1, b2);
        Assert.InRange(b1, 0, 99);

        var stable0 = StickyCanaryRouter.ResolveFoundryVersion("entra-uid-sarah-8492", canaryWeight: 0, "3", "4");
        Assert.False(stable0.IsCanary);
        Assert.Equal("3", stable0.SelectedVersion);
        Assert.Equal("stable-v3-runbook", stable0.CohortName);

        var canary100 = StickyCanaryRouter.ResolveFoundryVersion("entra-uid-sarah-8492", canaryWeight: 100, "3", "4");
        Assert.True(canary100.IsCanary);
        Assert.Equal("4", canary100.SelectedVersion);
        Assert.Equal("canary-v4-guided", canary100.CohortName);

        var forcedCanary = StickyCanaryRouter.ResolveFoundryVersion("entra-uid-sarah-8492", canaryWeight: 0, "3", "4", "force-canary");
        Assert.True(forcedCanary.IsCanary);
        Assert.Equal("4", forcedCanary.SelectedVersion);

        var forcedStable = StickyCanaryRouter.ResolveFoundryVersion("entra-uid-sarah-8492", canaryWeight: 100, "3", "4", "force-stable");
        Assert.False(forcedStable.IsCanary);
        Assert.Equal("3", forcedStable.SelectedVersion);
    }

    [Fact]
    public void FoundryGuardrailClassifier_DistinguishesContentFilterFromToolUserError()
    {
        Assert.True(AzureFoundryLlmInferenceClient.IsGuardrailBlockMessage("HTTP 400 (invalid_request_error: content_filter)"));
        Assert.True(AzureFoundryLlmInferenceClient.IsGuardrailBlockMessage("HTTP 400 custom blocklist triggered"));
        Assert.True(AzureFoundryLlmInferenceClient.IsGuardrailBlockMessage("ResponsibleAI policy violation detected"));
        Assert.False(AzureFoundryLlmInferenceClient.IsGuardrailBlockMessage("HTTP 400 (invalid_request_error: tool_user_error)"));
        Assert.False(AzureFoundryLlmInferenceClient.IsGuardrailBlockMessage(""));
        Assert.False(AzureFoundryLlmInferenceClient.IsGuardrailBlockMessage(null));

        Assert.True(AzureFoundryLlmInferenceClient.IsTransientToolUserError("HTTP 400 (invalid_request_error: tool_user_error)"));
        Assert.False(AzureFoundryLlmInferenceClient.IsTransientToolUserError("HTTP 400 (invalid_request_error: content_filter)"));
    }
}
