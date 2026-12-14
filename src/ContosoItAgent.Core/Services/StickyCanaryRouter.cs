using System.Security.Cryptography;
using System.Text;

namespace ContosoItAgent.Core.Services;

/// <summary>
/// Deterministic sticky user-cohort Canary router ensuring each employee stays on either Stable (v3) or Canary (v4) across turns.
/// </summary>
public static class StickyCanaryRouter
{
    public static int ComputeBucket(string userId)
    {
        var normalized = string.IsNullOrWhiteSpace(userId) ? "anonymous" : userId.Trim();
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(normalized));
        uint val = BitConverter.ToUInt32(hash, 0);
        return (int)(val % 100);
    }

    public static (bool IsCanary, string CohortName, string SelectedVersion) ResolveFoundryVersion(
        string userId,
        int canaryWeight,
        string stableVersion,
        string canaryVersion,
        string? forceHeader = null)
    {
        if (string.Equals(forceHeader, "force-canary", StringComparison.OrdinalIgnoreCase))
        {
            return (true, $"canary-v{canaryVersion}-guided", canaryVersion);
        }

        if (string.Equals(forceHeader, "force-stable", StringComparison.OrdinalIgnoreCase))
        {
            return (false, $"stable-v{stableVersion}-runbook", stableVersion);
        }

        if (canaryWeight <= 0)
        {
            return (false, $"stable-v{stableVersion}-runbook", stableVersion);
        }

        if (canaryWeight >= 100)
        {
            return (true, $"canary-v{canaryVersion}-guided", canaryVersion);
        }

        bool isCanary = ComputeBucket(userId) < canaryWeight;
        return isCanary
            ? (true, $"canary-v{canaryVersion}-guided", canaryVersion)
            : (false, $"stable-v{stableVersion}-runbook", stableVersion);
    }
}
