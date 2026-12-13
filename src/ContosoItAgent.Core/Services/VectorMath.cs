using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace ContosoItAgent.Core.Services;

public static partial class VectorMath
{
    [GeneratedRegex("[a-z0-9]+", RegexOptions.Compiled)]
    private static partial Regex TokenRegex();

    public static HashSet<string> Tokenize(string text)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match m in TokenRegex().Matches(text.ToLowerInvariant()))
        {
            set.Add(m.Value);
        }
        return set;
    }

    public static float[] EmbedText(string text, int dims = 64)
    {
        var vec = new float[dims];
        var matches = TokenRegex().Matches(text.ToLowerInvariant());
        if (matches.Count == 0)
        {
            return vec;
        }

        foreach (Match m in matches)
        {
            var digest = SHA256.HashData(Encoding.UTF8.GetBytes(m.Value));
            var idx = ((digest[0] << 8) | digest[1]) % dims;
            var sign = (digest[2] % 2 == 0) ? 1f : -1f;
            vec[idx] += sign;
        }

        double sumSq = 0;
        for (int i = 0; i < dims; i++)
        {
            sumSq += vec[i] * vec[i];
        }
        var norm = (float)Math.Sqrt(sumSq);
        if (norm > 0f)
        {
            for (int i = 0; i < dims; i++)
            {
                vec[i] /= norm;
            }
        }
        return vec;
    }

    public static double CosineSimilarity(float[] a, float[] b)
    {
        double dot = 0, na = 0, nb = 0;
        var len = Math.Min(a.Length, b.Length);
        for (int i = 0; i < len; i++)
        {
            dot += a[i] * b[i];
            na += a[i] * a[i];
            nb += b[i] * b[i];
        }
        if (na == 0 || nb == 0)
        {
            return 0;
        }
        return dot / (Math.Sqrt(na) * Math.Sqrt(nb));
    }
}
