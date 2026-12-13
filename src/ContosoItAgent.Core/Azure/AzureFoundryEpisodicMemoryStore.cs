#pragma warning disable AAIP001

using System.Globalization;
using System.Text.RegularExpressions;
using Azure.AI.Projects;
using Azure.AI.Projects.Memory;
using Azure.Identity;
using ContosoItAgent.Core.Abstractions;
using ContosoItAgent.Core.Configuration;
using ContosoItAgent.Core.Models;
using ContosoItAgent.Core.Services;

namespace ContosoItAgent.Core.Azure;

/// <summary>
/// Live episodic memory adapter reading and writing scoped <c>/user_id</c> memories directly in Microsoft Foundry's Memory Store.
/// </summary>
public sealed partial class AzureFoundryEpisodicMemoryStore : IEpisodicMemoryStore
{
    private readonly AzureHostingOptions _options;
    private readonly AIProjectClient _projectClient;
    private readonly EpisodicMemoryStore _localOpsLog;

    public string BackendName => $"Azure AI Foundry Memory Store ({_options.FoundryMemoryStoreName})";

    public AzureFoundryEpisodicMemoryStore(AzureHostingOptions options, string? localOpsStatePath = null)
    {
        _options = options;
        var credential = new ChainedTokenCredential(
            new AzureCliCredential(),
            new DefaultAzureCredential());
        _projectClient = new AIProjectClient(new Uri(options.FoundryProjectEndpoint), credential);
        _localOpsLog = new EpisodicMemoryStore(localOpsStatePath, seed: false);
    }

    [GeneratedRegex(@"KB-\d{3}", RegexOptions.IgnoreCase)]
    private static partial Regex KbIdRegex();

    public Episode UpsertEpisode(Episode ep)
    {
        var stepsDesc = ep.StepsTried.Count == 0
            ? string.Empty
            : " Steps: " + string.Join("; ", ep.StepsTried.Select(s => $"{s.Action}={s.Outcome}"));
        var content = $"[{ep.Category} | {ep.DeviceOs} | {ep.KbCited}] {ep.Symptom}.{stepsDesc}";
        _projectClient.MemoryStores.CreateMemory(
            name: _options.FoundryMemoryStoreName,
            scope: ep.UserId,
            content: content,
            kind: MemoryItemKind.ChatSummary);
        return ep;
    }

    public List<Episode> ListForUser(string userId, bool includeSuperseded = true)
    {
        var list = new List<Episode>();
        foreach (MemoryItem item in _projectClient.MemoryStores.GetMemories(_options.FoundryMemoryStoreName, userId))
        {
            list.Add(MapMemoryItemToEpisode(item, userId));
        }
        return list;
    }

    public List<Episode> Recall(string userId, string query, int topK = 5)
    {
        var all = ListForUser(userId, includeSuperseded: false);
        if (all.Count == 0)
        {
            return [];
        }

        var qLower = query.ToLowerInvariant();
        var qTokens = VectorMath.Tokenize(qLower);

        var scored = all.Select(ep =>
        {
            var epTokens = VectorMath.Tokenize($"{ep.Category} {ep.Symptom} {ep.KbCited}");
            int overlap = qTokens.Count(t => t.Length >= 3 && epTokens.Contains(t));
            return (Score: overlap, Ep: ep);
        })
        .OrderByDescending(x => x.Score)
        .Take(topK)
        .Select(x => x.Ep)
        .ToList();

        return scored;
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
        var content = $"Episode ({kbCited} {category} on {deviceOs}): Symptom '{symptom}'. Action '{actionTaken}' outcome={outcome.ToUpperInvariant()}.";
        MemoryItem created = _projectClient.MemoryStores.CreateMemory(
            name: _options.FoundryMemoryStoreName,
            scope: userId,
            content: content,
            kind: MemoryItemKind.ChatSummary);

        return MapMemoryItemToEpisode(created, userId, deviceOs, category, kbCited);
    }

    public int UpgradeUserOs(string userId, string newOs)
    {
        _projectClient.MemoryStores.CreateMemory(
            name: _options.FoundryMemoryStoreName,
            scope: userId,
            content: $"Employee device OS upgraded to {newOs}. Earlier OS-specific troubleshooting steps are superseded.",
            kind: MemoryItemKind.UserProfile);
        return 1;
    }

    public int PurgeUser(string userId)
    {
        var count = ListForUser(userId).Count;
        _projectClient.MemoryStores.DeleteScope(_options.FoundryMemoryStoreName, userId);
        return count;
    }

    public int ResetDemoData()
    {
        const string sarah = "entra-uid-sarah-8492";
        try
        {
            _projectClient.MemoryStores.DeleteScope(_options.FoundryMemoryStoreName, sarah);
        }
        catch
        {
            // Ignore if scope did not exist
        }

        _projectClient.MemoryStores.CreateMemory(
            name: _options.FoundryMemoryStoreName,
            scope: sarah,
            content: "Employee Sarah Chen (entra-uid-sarah-8492) uses a MacBook Pro running macOS 15.2.",
            kind: MemoryItemKind.UserProfile);
        _projectClient.MemoryStores.CreateMemory(
            name: _options.FoundryMemoryStoreName,
            scope: sarah,
            content: "Episode ep-104 (KB-204 Corporate VPN on macOS 15.2): Standard VPN Reset FAILED and must NEVER be suggested again. Switching to Split-Tunnel Profile v2 RESOLVED the corporate VPN disconnection issue.",
            kind: MemoryItemKind.ChatSummary);
        return 2;
    }

    public TicketRecord SaveTicket(TicketRecord ticket) => _localOpsLog.SaveTicket(ticket);

    public List<TicketRecord> ListTickets(int limit = 25) => _localOpsLog.ListTickets(limit);

    public void SaveTrace(TraceRecord trace) => _localOpsLog.SaveTrace(trace);

    public List<TraceRecord> ListTraces(int limit = 50) => _localOpsLog.ListTraces(limit);

    private static Episode MapMemoryItemToEpisode(
        MemoryItem item,
        string userId,
        string? defaultOs = null,
        string? defaultCategory = null,
        string? defaultKb = null)
    {
        var text = item.Content ?? string.Empty;
        var kbMatch = KbIdRegex().Match(text);
        string kbCited = kbMatch.Success ? kbMatch.Value.ToUpperInvariant() : (defaultKb ?? string.Empty);

        string deviceOs = defaultOs
            ?? (text.Contains("macOS", StringComparison.OrdinalIgnoreCase) ? "macOS 15.2"
                : text.Contains("Windows", StringComparison.OrdinalIgnoreCase) ? "Windows 11" : "macOS 15.2");

        string category = defaultCategory
            ?? (text.Contains("VPN", StringComparison.OrdinalIgnoreCase) ? "VPN"
                : text.Contains("Wi-Fi", StringComparison.OrdinalIgnoreCase) ? "Wi-Fi"
                : text.Contains("MFA", StringComparison.OrdinalIgnoreCase) ? "Identity & MFA"
                : "Foundry Memory");

        var steps = new List<StepAttempt>();
        if (text.Contains("Standard VPN Reset", StringComparison.OrdinalIgnoreCase)
            && text.Contains("fail", StringComparison.OrdinalIgnoreCase))
        {
            steps.Add(new StepAttempt { Action = "Standard VPN Reset", Outcome = "failed" });
        }
        if (text.Contains("Split-Tunnel Profile v2", StringComparison.OrdinalIgnoreCase)
            && (text.Contains("resolv", StringComparison.OrdinalIgnoreCase) || text.Contains("effective", StringComparison.OrdinalIgnoreCase)))
        {
            steps.Add(new StepAttempt { Action = "Split-Tunnel Profile v2", Outcome = "resolved" });
        }

        return new Episode
        {
            EpisodeId = item.MemoryId,
            UserId = userId,
            DeviceOs = deviceOs,
            Category = category,
            Symptom = text,
            StepsTried = steps,
            KbCited = kbCited,
            ModelCohort = "foundry-eastus2-gpt-4o",
            Status = "active",
            UpdatedAt = item.UpdatedAt.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
            TtlDays = 90
        };
    }
}
