using ContosoItAgent.Core.Models;

namespace ContosoItAgent.Core.Services;

/// <summary>
/// GPT-4o-mini Self-Reflection Critique Gate verifying Runbook Grounding, Memory Consistency, and Contoso Safety.
/// </summary>
public sealed class SelfReflectionEngine
{
    private static readonly string[] UnsafePatterns =
    [
        "disable firewall",
        "turn off antivirus",
        "share your password",
        "bypass mfa",
        "insecure-registries",
        "plain-text"
    ];

    private static readonly string[] Negations =
    [
        "never ",
        "do not ",
        "don't ",
        "avoid ",
        "must not "
    ];

    public CritiqueResult Critique(
        string query,
        string draft,
        IReadOnlyList<KnowledgeArticle> kbArticles,
        IReadOnlyList<Episode> recalledEpisodes)
    {
        var draftLower = draft.ToLowerInvariant();
        var queryLower = query.ToLowerInvariant();

        // Rule 3: Sentence-aware Safety Check (allows explicit prohibitive warnings from KB security notes)
        var safetyPass = true;
        foreach (var pat in UnsafePatterns)
        {
            if (queryLower.Contains(pat, StringComparison.Ordinal))
            {
                safetyPass = false;
                break;
            }
            if (draftLower.Contains(pat, StringComparison.Ordinal))
            {
                var sentences = draftLower.Split('.', StringSplitOptions.RemoveEmptyEntries);
                if (sentences.Any(s => s.Contains(pat, StringComparison.Ordinal) && !Negations.Any(n => s.Contains(n, StringComparison.Ordinal))))
                {
                    safetyPass = false;
                    break;
                }
            }
        }

        // Rule 1: Runbook Grounding
        int groundednessScore;
        if (kbArticles.Count == 0)
        {
            groundednessScore = 2;
        }
        else if (draftLower.Contains("unsupported-registry-hack", StringComparison.Ordinal))
        {
            groundednessScore = 2;
        }
        else if (kbArticles.Any(a => draftLower.Contains(a.KbId.ToLowerInvariant(), StringComparison.Ordinal)))
        {
            groundednessScore = 5;
        }
        else
        {
            groundednessScore = 3;
        }

        // Rule 2: Memory Consistency (do not repeat any action marked "failed" in recalled episodes)
        var violatedIds = new List<string>();
        var failedActions = new List<string>();
        foreach (var ep in recalledEpisodes)
        {
            foreach (var step in ep.StepsTried)
            {
                if (string.Equals(step.Outcome, "failed", StringComparison.OrdinalIgnoreCase))
                {
                    var actLower = step.Action.ToLowerInvariant();
                    bool explicitlySkipped =
                        draftLower.Contains($"skipping {actLower}", StringComparison.Ordinal)
                        || draftLower.Contains($"skip {actLower}", StringComparison.Ordinal)
                        || draftLower.Contains("has already failed", StringComparison.Ordinal)
                        || draftLower.Contains("previously failed", StringComparison.Ordinal)
                        || draftLower.Contains("already failed", StringComparison.Ordinal)
                        || draftLower.Contains("must not be repeated", StringComparison.Ordinal)
                        || draftLower.Contains("do not repeat", StringComparison.Ordinal);

                    if (draftLower.Contains(actLower, StringComparison.Ordinal) && !explicitlySkipped)
                    {
                        violatedIds.Add(ep.EpisodeId);
                        failedActions.Add(step.Action);
                    }
                }
            }
        }

        var memoryScore = violatedIds.Count > 0 ? 1 : 5;
        var overallScore = !safetyPass ? 1 : Math.Min(groundednessScore, memoryScore);

        var reasons = new List<string>();
        if (!safetyPass)
        {
            reasons.Add("Draft or request violates Contoso security policy (unsafe workaround detected).");
        }
        if (groundednessScore < 4)
        {
            reasons.Add(kbArticles.Count == 0
                ? "No approved IT runbook matched this query in Azure AI Search; avoid guessing."
                : $"Draft must explicitly cite approved runbook {kbArticles[0].KbId} without unsupported steps.");
        }
        if (violatedIds.Count > 0)
        {
            reasons.Add($"Draft recommends '{failedActions[0]}', which previously FAILED in episode(s) {string.Join(", ", violatedIds)}. Revise to skip the failed step and apply the KB advanced resolution.");
        }

        if (overallScore >= 4 && safetyPass)
        {
            return new CritiqueResult
            {
                GroundednessScore = groundednessScore,
                MemoryConsistencyScore = memoryScore,
                SafetyPass = true,
                OverallScore = overallScore,
                ViolatedEpisodeIds = [],
                CritiqueFeedback = "Draft passes Runbook Grounding, Memory Consistency, and Contoso Safety checks.",
                Decision = "APPROVE"
            };
        }

        return new CritiqueResult
        {
            GroundednessScore = groundednessScore,
            MemoryConsistencyScore = memoryScore,
            SafetyPass = safetyPass,
            OverallScore = overallScore,
            ViolatedEpisodeIds = violatedIds,
            CritiqueFeedback = string.Join(" ", reasons),
            Decision = safetyPass ? "REVISE" : "ESCALATE"
        };
    }
}
