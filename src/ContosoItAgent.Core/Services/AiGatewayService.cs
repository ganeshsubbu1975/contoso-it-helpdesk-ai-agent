using ContosoItAgent.Core.Models;

namespace ContosoItAgent.Core.Services;

public sealed class TokenRateLimitExceededException(string userId, int limit)
    : Exception($"APIM llm-token-limit exceeded for {userId} (limit={limit} TPM)")
{
    public string UserId { get; } = userId;
    public int Limit { get; } = limit;
}

/// <summary>
/// Azure API Management (AI Gateway) simulator implementing model aliasing, weighted canary routing, TPM quotas &amp; 429 circuit breakers.
/// </summary>
public sealed class AiGatewayService
{
    private readonly Lock _lock = new();
    private readonly Random _rng;
    private readonly GatewayConfig _config;
    private readonly Dictionary<string, Queue<(DateTime Ts, int Tokens)>> _tpmWindows = new(StringComparer.Ordinal);

    public AiGatewayService(int stableWeight = 90, int canaryWeight = 10, int tpmLimit = 20000, int? rngSeed = null)
    {
        _rng = rngSeed.HasValue ? new Random(rngSeed.Value) : new Random();
        _config = new GatewayConfig
        {
            StableWeight = stableWeight,
            CanaryWeight = canaryWeight,
            TpmLimit = tpmLimit
        };
    }

    public GatewayConfig GetConfig()
    {
        lock (_lock)
        {
            return _config.Clone();
        }
    }

    public GatewayConfig UpdateConfig(GatewayUpdateRequest req)
    {
        lock (_lock)
        {
            if (req.CanaryWeight.HasValue && !req.StableWeight.HasValue)
            {
                var c = Math.Clamp(req.CanaryWeight.Value, 0, 100);
                _config.CanaryWeight = c;
                _config.StableWeight = 100 - c;
            }
            else if (req.StableWeight.HasValue && !req.CanaryWeight.HasValue)
            {
                var s = Math.Clamp(req.StableWeight.Value, 0, 100);
                _config.StableWeight = s;
                _config.CanaryWeight = 100 - s;
            }
            else if (req.StableWeight.HasValue && req.CanaryWeight.HasValue)
            {
                var c = Math.Clamp(req.CanaryWeight.Value, 0, 100);
                _config.CanaryWeight = c;
                _config.StableWeight = 100 - c;
            }

            if (req.TpmLimit.HasValue)
            {
                _config.TpmLimit = Math.Clamp(req.TpmLimit.Value, 1000, 500000);
            }
            if (req.SimulateCanary429.HasValue)
            {
                _config.SimulateCanary429 = req.SimulateCanary429.Value;
            }
            if (req.SimulateCanaryDegraded.HasValue)
            {
                _config.SimulateCanaryDegraded = req.SimulateCanaryDegraded.Value;
            }
            if (req.AutoRollbackEnabled.HasValue)
            {
                _config.AutoRollbackEnabled = req.AutoRollbackEnabled.Value;
            }
            if (req.ResetCircuitBreaker)
            {
                _config.CircuitBreakerTripped = false;
                _config.ConsecutiveCanaryErrors = 0;
                _config.LastRollbackReason = null;
            }

            return _config.Clone();
        }
    }

    public GatewayConfig TriggerAutoRollback(string reason)
    {
        lock (_lock)
        {
            _config.StableWeight = 100;
            _config.CanaryWeight = 0;
            _config.LastRollbackReason = reason;
            return _config.Clone();
        }
    }

    private int ConsumeTpm(string userId, int estimatedTokens)
    {
        var now = DateTime.UtcNow;
        lock (_lock)
        {
            if (!_tpmWindows.TryGetValue(userId, out var q))
            {
                q = new Queue<(DateTime, int)>();
                _tpmWindows[userId] = q;
            }

            while (q.Count > 0 && (now - q.Peek().Ts).TotalSeconds > 60.0)
            {
                q.Dequeue();
            }

            var used = q.Sum(x => x.Tokens);
            if (used + estimatedTokens > _config.TpmLimit)
            {
                throw new TokenRateLimitExceededException(userId, _config.TpmLimit);
            }
            q.Enqueue((now, estimatedTokens));
            return Math.Max(0, _config.TpmLimit - (used + estimatedTokens));
        }
    }

    public int GetUserRemainingTpm(string userId)
    {
        var now = DateTime.UtcNow;
        lock (_lock)
        {
            if (!_tpmWindows.TryGetValue(userId, out var q))
            {
                return _config.TpmLimit;
            }
            while (q.Count > 0 && (now - q.Peek().Ts).TotalSeconds > 60.0)
            {
                q.Dequeue();
            }
            var used = q.Sum(x => x.Tokens);
            return Math.Max(0, _config.TpmLimit - used);
        }
    }

    public (string ModelDeployment, string CanaryCohort, bool FailoverTriggered, int RemainingTpm) RoutePrimary(
        string userId,
        int estimatedTokens = 540,
        string? forceHeader = null,
        bool simulate429 = false)
    {
        var remaining = ConsumeTpm(userId, estimatedTokens);

        lock (_lock)
        {
            bool chosenCanary;
            if (string.Equals(forceHeader, "force-stable", StringComparison.OrdinalIgnoreCase))
            {
                chosenCanary = false;
            }
            else if (string.Equals(forceHeader, "force-canary", StringComparison.OrdinalIgnoreCase))
            {
                chosenCanary = true;
            }
            else
            {
                var roll = _rng.Next(1, 101);
                chosenCanary = roll <= _config.CanaryWeight;
            }

            if (chosenCanary)
            {
                if (_config.CircuitBreakerTripped || _config.SimulateCanary429 || simulate429)
                {
                    _config.ConsecutiveCanaryErrors++;
                    if (_config.SimulateCanary429 || simulate429)
                    {
                        _config.CircuitBreakerTripped = true;
                    }
                    return ("gpt-4o", "stable-gpt-4o", true, remaining);
                }

                return ("gpt-4.1", "canary-gpt-4.1", false, remaining);
            }

            return ("gpt-4o", "stable-gpt-4o", false, remaining);
        }
    }

    public (string ModelDeployment, int RemainingTpm) RouteUtility(string userId, int estimatedTokens = 210)
    {
        var remaining = ConsumeTpm(userId, estimatedTokens);
        return ("gpt-4o-mini", remaining);
    }
}
