using System.Text.Json;
using ContosoItAgent.Core.Abstractions;
using ContosoItAgent.Core.Models;

namespace ContosoItAgent.Core.Services;

/// <summary>
/// Externalized Azure AI Search hybrid TF-IDF + vector simulator (it-runbooks-idx) backed by data/runbooks.json.
/// </summary>
public sealed class KnowledgeBaseIndex : IKnowledgeBase
{
    public string SourceName => "Local JSON Hybrid Index (data/runbooks.json)";

    private static readonly HashSet<string> StopWords = new(StringComparer.Ordinal)
    {
        "the", "a", "an", "is", "my", "for", "to", "on", "in", "and", "of", "with", "after",
        "how", "do", "i", "it", "not", "are", "from", "this", "that", "be", "can", "what",
        "where", "when", "again", "keeps", "get", "got", "app", "works", "so", "me", "tell",
        "am", "was", "have", "has", "does", "did", "your", "you"
    };

    private sealed record IndexedArticle(
        KnowledgeArticle Article,
        HashSet<string> TitleTokens,
        HashSet<string> CategoryTokens,
        HashSet<string> BodyTokens,
        float[] Vector);

    private readonly Lock _lock = new();
    private List<IndexedArticle> _indexed = [];
    private Dictionary<string, double> _idf = new(StringComparer.Ordinal);

    public string RunbooksPath { get; }

    public KnowledgeBaseIndex(string? runbooksPath = null)
    {
        RunbooksPath = runbooksPath ?? DiscoverRunbooksPath();
        Reload();
    }

    private static string DiscoverRunbooksPath()
    {
        foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            var dir = start;
            for (int i = 0; i < 8; i++)
            {
                var candidate = Path.Combine(dir, "data", "runbooks.json");
                if (File.Exists(candidate))
                {
                    return candidate;
                }
                var parent = Directory.GetParent(dir);
                if (parent is null) break;
                dir = parent.FullName;
            }
        }
        return Path.Combine(Directory.GetCurrentDirectory(), "data", "runbooks.json");
    }

    public int Reload()
    {
        if (!File.Exists(RunbooksPath))
        {
            throw new FileNotFoundException($"Runbooks JSON file not found at '{RunbooksPath}'.", RunbooksPath);
        }

        var json = File.ReadAllText(RunbooksPath);
        var loaded = JsonSerializer.Deserialize<List<KnowledgeArticle>>(json) ?? [];

        var df = new Dictionary<string, int>(StringComparer.Ordinal);
        var indexed = new List<IndexedArticle>(loaded.Count);

        foreach (var art in loaded)
        {
            var titleTokens = VectorMath.Tokenize($"{art.KbId} {art.Title}");
            var catTokens = VectorMath.Tokenize(art.Category);
            var bodyTokens = VectorMath.Tokenize($"{art.Summary} {art.PrimaryStep} {art.AdvancedStep} {art.Content}");

            var allDocTokens = new HashSet<string>(titleTokens, StringComparer.Ordinal);
            allDocTokens.UnionWith(catTokens);
            allDocTokens.UnionWith(bodyTokens);

            foreach (var tok in allDocTokens)
            {
                df[tok] = df.GetValueOrDefault(tok, 0) + 1;
            }

            var vec = VectorMath.EmbedText($"{art.KbId} {art.Title} {art.Category} {art.Summary} {art.Content}");
            indexed.Add(new IndexedArticle(art, titleTokens, catTokens, bodyTokens, vec));
        }

        int n = Math.Max(1, loaded.Count);
        var idf = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var (tok, freq) in df)
        {
            idf[tok] = Math.Log(1.0 + (double)n / (1.0 + freq));
        }

        lock (_lock)
        {
            _indexed = indexed;
            _idf = idf;
            return _indexed.Count;
        }
    }

    public IReadOnlyList<KnowledgeArticle> ListAll()
    {
        lock (_lock)
        {
            return _indexed.Select(x => x.Article).ToList();
        }
    }

    public IReadOnlyList<string> ListCategories()
    {
        lock (_lock)
        {
            return _indexed
                .Select(x => x.Article.Category)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(c => c, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
    }

    public List<(KnowledgeArticle Article, double Score)> Search(
        string query,
        int topK = 2,
        double minScore = 0.35,
        string? categoryFilter = null)
    {
        List<IndexedArticle> snapshot;
        Dictionary<string, double> idfSnapshot;
        lock (_lock)
        {
            snapshot = _indexed;
            idfSnapshot = _idf;
        }

        var qLower = query.ToLowerInvariant();
        var allQTokens = VectorMath.Tokenize(qLower);
        var meaningfulTokens = allQTokens.Where(t => !StopWords.Contains(t)).ToList();
        if (meaningfulTokens.Count == 0)
        {
            meaningfulTokens = allQTokens.ToList();
        }
        if (meaningfulTokens.Count == 0)
        {
            return [];
        }

        double maxPossibleIdf = meaningfulTokens.Sum(t => idfSnapshot.GetValueOrDefault(t, 3.2));
        maxPossibleIdf = Math.Max(1.0, maxPossibleIdf);

        var qVec = VectorMath.EmbedText(query);
        bool strictMode = minScore >= 0.25;
        int requiredMatches = strictMode && meaningfulTokens.Count >= 3 ? 2 : 1;

        var scored = new List<(KnowledgeArticle Article, double Score)>();

        foreach (var item in snapshot)
        {
            var art = item.Article;
            if (!string.IsNullOrWhiteSpace(categoryFilter)
                && !string.Equals(art.Category, categoryFilter, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            bool exactKbMatch = qLower.Contains(art.KbId.ToLowerInvariant(), StringComparison.Ordinal);

            int matchedCount = 0;
            double weightedOverlap = 0.0;
            foreach (var tok in meaningfulTokens)
            {
                double tokIdf = idfSnapshot.GetValueOrDefault(tok, 3.2);
                if (item.TitleTokens.Contains(tok))
                {
                    matchedCount++;
                    weightedOverlap += 2.2 * tokIdf;
                }
                else if (item.CategoryTokens.Contains(tok))
                {
                    matchedCount++;
                    weightedOverlap += 1.8 * tokIdf;
                }
                else if (item.BodyTokens.Contains(tok))
                {
                    matchedCount++;
                    weightedOverlap += 1.0 * tokIdf;
                }
            }

            if (!exactKbMatch && matchedCount < requiredMatches)
            {
                continue;
            }

            double normalizedLexical = weightedOverlap / maxPossibleIdf;
            double sem = Math.Max(0.0, VectorMath.CosineSimilarity(qVec, item.Vector));
            double score = (exactKbMatch ? 3.0 : 0.0) + normalizedLexical + (0.25 * sem);

            if (score >= minScore || exactKbMatch)
            {
                scored.Add((art, Math.Round(score, 4)));
            }
        }

        return scored.OrderByDescending(x => x.Score).Take(topK).ToList();
    }

    public Task<int> IngestFromLocalJsonAsync(string runbooksJsonPath, CancellationToken ct = default)
        => Task.FromResult(Reload());
}
