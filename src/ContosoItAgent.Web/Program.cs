using ContosoItAgent.Core.Models;
using ContosoItAgent.Core.Services;
using ContosoItAgent.Web.Components;
using Microsoft.AspNetCore.Hosting.StaticWebAssets;

var builder = WebApplication.CreateBuilder(args);
StaticWebAssetsLoader.UseStaticWebAssets(builder.Environment, builder.Configuration);

var workspaceRoot = Path.GetFullPath(Path.Combine(builder.Environment.ContentRootPath, "..", ".."));
if (!Directory.Exists(Path.Combine(workspaceRoot, "evals")))
{
    workspaceRoot = builder.Environment.ContentRootPath;
}

var dbStatePath = Path.Combine(workspaceRoot, "data", "contoso_state.json");
var runbooksPath = Path.Combine(workspaceRoot, "data", "runbooks.json");
var datasetPath = Path.Combine(workspaceRoot, "evals", "golden_dataset.jsonl");
var apimPolicyPath = Path.Combine(workspaceRoot, "infra", "apim-ai-gateway-policy.xml");

var stableW = builder.Configuration.GetValue("ContosoAgent:DefaultStableWeight", 90);
var canaryW = builder.Configuration.GetValue("ContosoAgent:DefaultCanaryWeight", 10);
var tpmLimit = builder.Configuration.GetValue("ContosoAgent:DefaultTpmLimit", 20000);
var maxLoops = builder.Configuration.GetValue("ContosoAgent:MaxReflectionLoops", 2);

builder.Services.AddSingleton(_ => new KnowledgeBaseIndex(runbooksPath));
builder.Services.AddSingleton(_ => new EpisodicMemoryStore(dbStatePath, seed: true));
builder.Services.AddSingleton(_ => new AiGatewayService(stableW, canaryW, tpmLimit));
builder.Services.AddSingleton<SelfReflectionEngine>();
builder.Services.AddSingleton(sp => new AgentOrchestrator(
    sp.GetRequiredService<KnowledgeBaseIndex>(),
    sp.GetRequiredService<EpisodicMemoryStore>(),
    sp.GetRequiredService<AiGatewayService>(),
    sp.GetRequiredService<SelfReflectionEngine>(),
    maxLoops));
builder.Services.AddSingleton(sp => new FoundryEvalsRunner(
    sp.GetRequiredService<AiGatewayService>(),
    datasetPath));

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
}

app.MapStaticAssets();
app.UseAntiforgery();

// -------------------------------------------------------------------------
// Minimal REST API Endpoints (TDD Section 5)
// -------------------------------------------------------------------------
app.MapGet("/api/v1/health", (AiGatewayService gw) => Results.Ok(new
{
    status = "ok",
    runtime = ".NET 10 / C# Blazor Server",
    mode = "simulation",
    service = "Contoso IT Helpdesk AI Agent",
    gateway = gw.GetConfig()
}));

app.MapGet("/api/v1/kbs", (string? q, string? category, KnowledgeBaseIndex kb) =>
{
    var categories = kb.ListCategories();
    if (!string.IsNullOrWhiteSpace(q))
    {
        var hits = kb.Search(q, topK: 20, minScore: 0.05, categoryFilter: category)
            .Select(h => new
            {
                kb_id = h.Article.KbId,
                title = h.Article.Title,
                category = h.Article.Category,
                content = h.Article.Content,
                security_note = h.Article.SecurityNote,
                score = h.Score
            }).ToList();
        return Results.Ok(new { total = hits.Count, categories, items = hits });
    }

    var all = kb.ListAll();
    var filtered = string.IsNullOrWhiteSpace(category)
        ? all
        : all.Where(a => string.Equals(a.Category, category, StringComparison.OrdinalIgnoreCase)).ToList();
    return Results.Ok(new { total = filtered.Count, categories, items = filtered });
});

app.MapPost("/api/v1/kbs/reload", (KnowledgeBaseIndex kb) =>
{
    var count = kb.Reload();
    return Results.Ok(new { reloaded_count = count, categories = kb.ListCategories(), path = kb.RunbooksPath });
});

app.MapGet("/api/v1/memory/me", (HttpContext ctx, string? user_id, EpisodicMemoryStore mem) =>
{
    var uid = user_id ?? ctx.Request.Headers["X-User-Id"].FirstOrDefault() ?? "entra-uid-sarah-8492";
    return Results.Ok(new { user_id = uid, episodes = mem.ListForUser(uid, includeSuperseded: true) });
});

app.MapDelete("/api/v1/memory/me", (HttpContext ctx, string? user_id, EpisodicMemoryStore mem) =>
{
    var uid = user_id ?? ctx.Request.Headers["X-User-Id"].FirstOrDefault() ?? "entra-uid-sarah-8492";
    var deleted = mem.PurgeUser(uid);
    return Results.Ok(new { user_id = uid, deleted });
});

app.MapPost("/api/v1/memory/upgrade-os", (UpgradeOsRequest req, EpisodicMemoryStore mem) =>
{
    var superseded = mem.UpgradeUserOs(req.UserId, req.NewOs);
    return Results.Ok(new { user_id = req.UserId, new_os = req.NewOs, superseded });
});

app.MapPost("/api/v1/memory/reset-demo", (EpisodicMemoryStore mem) =>
{
    var count = mem.ResetDemoData();
    return Results.Ok(new { seeded_episodes = count });
});

app.MapGet("/api/v1/tickets", (EpisodicMemoryStore mem) =>
    Results.Ok(new { tickets = mem.ListTickets() }));

app.MapPost("/api/v1/tickets/escalate", (EscalateRequest req, AgentOrchestrator orch) =>
{
    var ticket = orch.CreateEscalationTicket(req);
    return Results.Created($"/api/v1/tickets/{ticket.TicketId}", new { ticket });
});

app.MapGet("/api/v1/gateway/config", (string? user_id, AiGatewayService gw) =>
{
    var uid = user_id ?? "entra-uid-sarah-8492";
    var xml = File.Exists(apimPolicyPath) ? File.ReadAllText(apimPolicyPath) : string.Empty;
    return Results.Ok(new
    {
        config = gw.GetConfig(),
        remaining_tpm = gw.GetUserRemainingTpm(uid),
        policy_xml = xml
    });
});

app.MapPost("/api/v1/gateway/config", (GatewayUpdateRequest req, AiGatewayService gw) =>
    Results.Ok(new { config = gw.UpdateConfig(req) }));

app.MapGet("/api/v1/traces", (EpisodicMemoryStore mem) =>
    Results.Ok(new { traces = mem.ListTraces(50) }));

app.MapPost("/api/v1/chat/turns", (HttpContext ctx, ChatTurnRequest req, AgentOrchestrator orch) =>
{
    var hdrCohort = ctx.Request.Headers["X-Canary-Cohort"].FirstOrDefault();
    if (!string.IsNullOrWhiteSpace(hdrCohort) && string.IsNullOrWhiteSpace(req.ForceCanary))
    {
        req.ForceCanary = hdrCohort;
    }

    try
    {
        return Results.Ok(orch.HandleTurn(req));
    }
    catch (TokenRateLimitExceededException ex)
    {
        return Results.Json(new { error = ex.Message, code = "llm-token-limit" }, statusCode: 429);
    }
});

app.MapPost("/api/v1/chat/feedback", (FeedbackRequest req, AgentOrchestrator orch) =>
    Results.Ok(new { episode = orch.RecordFeedback(req) }));

app.MapPost("/api/v1/evals/run", (FoundryEvalsRunner runner) =>
    Results.Ok(runner.RunSuite()));

app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();
