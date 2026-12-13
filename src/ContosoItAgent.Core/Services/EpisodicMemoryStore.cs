using System.Globalization;
using System.Text.Json;
using ContosoItAgent.Core.Abstractions;
using ContosoItAgent.Core.Models;

namespace ContosoItAgent.Core.Services;

/// <summary>
/// Thread-safe Cosmos DB Episodic Memory emulator partitioned by /user_id, with 90-day TTL & OS conflict resolution.
/// </summary>
public sealed class EpisodicMemoryStore : IEpisodicMemoryStore
{
    public string BackendName => "Local Cosmos DB Emulator (JSON)";

    private readonly Lock _lock = new();
    private readonly string? _persistencePath;
    private readonly Dictionary<string, Episode> _episodes = new(StringComparer.Ordinal);
    private readonly List<TicketRecord> _tickets = [];
    private readonly List<TraceRecord> _traces = [];

    private sealed class PersistedState
    {
        public List<Episode> Episodes { get; set; } = [];
        public List<TicketRecord> Tickets { get; set; } = [];
        public List<TraceRecord> Traces { get; set; } = [];
    }

    public EpisodicMemoryStore(string? persistencePath = null, bool seed = true)
    {
        _persistencePath = persistencePath;
        if (!string.IsNullOrWhiteSpace(_persistencePath) && File.Exists(_persistencePath))
        {
            LoadFromDisk();
        }
        if (seed && _episodes.Count == 0)
        {
            foreach (var ep in CreateSeedEpisodes())
            {
                _episodes[ep.EpisodeId] = ep;
            }
            SaveToDisk();
        }
    }

    private static string UtcNowIso() => DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);

    private static List<Episode> CreateSeedEpisodes()
    {
        var now = UtcNowIso();
        return
        [
            new Episode
            {
                EpisodeId = "ep-104",
                UserId = "entra-uid-sarah-8492",
                DeviceOs = "macOS 15.2",
                Category = "VPN",
                Symptom = "Corporate VPN disconnects every 10 minutes",
                StepsTried =
                [
                    new StepAttempt { Action = "Standard VPN Reset", Outcome = "failed" },
                    new StepAttempt { Action = "Split-Tunnel Profile v2", Outcome = "resolved" }
                ],
                KbCited = "KB-204",
                ModelCohort = "stable-gpt-4o",
                Status = "active",
                UpdatedAt = now,
                TtlDays = 90
            },
            new Episode
            {
                EpisodeId = "ep-209",
                UserId = "entra-uid-marcus-3107",
                DeviceOs = "Windows 11",
                Category = "Wi-Fi",
                Symptom = "Contoso-Corp Wi-Fi 802.1X keeps prompting for credentials",
                StepsTried =
                [
                    new StepAttempt { Action = "Forget and Rejoin Contoso-Corp SSID", Outcome = "failed" },
                    new StepAttempt { Action = "Refresh SCEP 802.1X Device Certificate", Outcome = "resolved" }
                ],
                KbCited = "KB-310",
                ModelCohort = "stable-gpt-4o",
                Status = "active",
                UpdatedAt = now,
                TtlDays = 90
            },
            new Episode
            {
                EpisodeId = "ep-315",
                UserId = "entra-uid-priya-5514",
                DeviceOs = "macOS 15.1",
                Category = "Developer Tools",
                Symptom = "Docker image pull fails with x509 TLS certificate error behind proxy",
                StepsTried =
                [
                    new StepAttempt { Action = "Restart Docker Engine & Clear Proxy Env", Outcome = "failed" }
                ],
                KbCited = "KB-402",
                ModelCohort = "canary-gpt-4.1",
                Status = "active",
                UpdatedAt = now,
                TtlDays = 90
            }
        ];
    }

    private void LoadFromDisk()
    {
        if (string.IsNullOrWhiteSpace(_persistencePath) || !File.Exists(_persistencePath))
        {
            return;
        }
        try
        {
            var json = File.ReadAllText(_persistencePath);
            var state = JsonSerializer.Deserialize<PersistedState>(json);
            if (state is null) return;
            foreach (var ep in state.Episodes) _episodes[ep.EpisodeId] = ep;
            _tickets.AddRange(state.Tickets);
            _traces.AddRange(state.Traces);
        }
        catch
        {
            // Ignore corrupt state file and start clean
        }
    }

    private void SaveToDisk()
    {
        if (string.IsNullOrWhiteSpace(_persistencePath))
        {
            return;
        }
        var dir = Path.GetDirectoryName(_persistencePath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }
        var state = new PersistedState
        {
            Episodes = _episodes.Values.ToList(),
            Tickets = _tickets.ToList(),
            Traces = _traces.Take(200).ToList()
        };
        File.WriteAllText(_persistencePath, JsonSerializer.Serialize(state, new JsonSerializerOptions { WriteIndented = true }));
    }

    private static bool IsExpired(Episode ep)
    {
        if (DateTime.TryParseExact(ep.UpdatedAt, "yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var updated))
        {
            return DateTime.UtcNow > updated.AddDays(ep.TtlDays);
        }
        return false;
    }

    public Episode UpsertEpisode(Episode ep)
    {
        lock (_lock)
        {
            _episodes[ep.EpisodeId] = ep;
            SaveToDisk();
            return ep;
        }
    }

    public List<Episode> ListForUser(string userId, bool includeSuperseded = true)
    {
        lock (_lock)
        {
            return _episodes.Values
                .Where(e => string.Equals(e.UserId, userId, StringComparison.Ordinal))
                .Where(e => !IsExpired(e))
                .Where(e => includeSuperseded || string.Equals(e.Status, "active", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(e => e.UpdatedAt, StringComparer.Ordinal)
                .ToList();
        }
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
            var epText = $"{ep.Category} {ep.DeviceOs} {ep.Symptom} {ep.KbCited}";
            var epVec = VectorMath.EmbedText(epText);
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
        lock (_lock)
        {
            var match = _episodes.Values.FirstOrDefault(e =>
                string.Equals(e.UserId, userId, StringComparison.Ordinal) &&
                string.Equals(e.Status, "active", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(e.Category, category, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(e.DeviceOs, deviceOs, StringComparison.OrdinalIgnoreCase));

            if (match is not null)
            {
                var existing = match.StepsTried.FirstOrDefault(s => string.Equals(s.Action, actionTaken, StringComparison.OrdinalIgnoreCase));
                if (existing is not null)
                {
                    existing.Outcome = outcome;
                }
                else
                {
                    match.StepsTried.Add(new StepAttempt { Action = actionTaken, Outcome = outcome });
                }
                if (!string.IsNullOrWhiteSpace(kbCited)) match.KbCited = kbCited;
                match.ModelCohort = modelCohort;
                match.UpdatedAt = UtcNowIso();
                SaveToDisk();
                return match;
            }

            var newEp = new Episode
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
            _episodes[newEp.EpisodeId] = newEp;
            SaveToDisk();
            return newEp;
        }
    }

    public int UpgradeUserOs(string userId, string newOs)
    {
        lock (_lock)
        {
            int superseded = 0;
            foreach (var ep in _episodes.Values.Where(e =>
                string.Equals(e.UserId, userId, StringComparison.Ordinal) &&
                string.Equals(e.Status, "active", StringComparison.OrdinalIgnoreCase)))
            {
                if (!string.Equals(ep.DeviceOs, newOs, StringComparison.OrdinalIgnoreCase))
                {
                    ep.Status = "superseded";
                    ep.UpdatedAt = UtcNowIso();
                    superseded++;
                }
            }
            SaveToDisk();
            return superseded;
        }
    }

    public int PurgeUser(string userId)
    {
        lock (_lock)
        {
            var keys = _episodes.Values
                .Where(e => string.Equals(e.UserId, userId, StringComparison.Ordinal))
                .Select(e => e.EpisodeId)
                .ToList();
            foreach (var k in keys)
            {
                _episodes.Remove(k);
            }
            SaveToDisk();
            return keys.Count;
        }
    }

    public int ResetDemoData()
    {
        lock (_lock)
        {
            _episodes.Clear();
            var seeds = CreateSeedEpisodes();
            foreach (var ep in seeds)
            {
                _episodes[ep.EpisodeId] = ep;
            }
            SaveToDisk();
            return seeds.Count;
        }
    }

    public TicketRecord SaveTicket(TicketRecord ticket)
    {
        lock (_lock)
        {
            _tickets.Insert(0, ticket);
            SaveToDisk();
            return ticket;
        }
    }

    public List<TicketRecord> ListTickets(int limit = 25)
    {
        lock (_lock)
        {
            return _tickets.Take(limit).ToList();
        }
    }

    public void SaveTrace(TraceRecord trace)
    {
        lock (_lock)
        {
            _traces.Insert(0, trace);
            if (_traces.Count > 200)
            {
                _traces.RemoveRange(200, _traces.Count - 200);
            }
            SaveToDisk();
        }
    }

    public List<TraceRecord> ListTraces(int limit = 50)
    {
        lock (_lock)
        {
            return _traces.Take(limit).ToList();
        }
    }
}
