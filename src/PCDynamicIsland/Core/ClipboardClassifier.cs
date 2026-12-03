using System;
using System.Linq;

namespace PCDynamicIsland.Core;

/// <summary>
/// Heuristic filter so passwords, tokens, keys and card numbers are NEVER shown or kept by the clipboard preview.
/// Errs on the side of hiding. (Password managers that mark their clipboard data as "exclude from history" are also skipped
/// by ClipboardModule before this runs.)
/// </summary>
public static class ClipboardClassifier
{
    private static readonly string[] TokenPrefixes =
        { "sk-", "pk_live", "sk_live", "ghp_", "gho_", "github_pat_", "xoxb-", "xoxp-", "AKIA", "AIza", "eyJ", "glpat-", "Bearer " };

    public static bool LooksSensitive(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        var t = text.Trim();
        if (t.Contains("-----BEGIN", StringComparison.Ordinal) && t.Contains("PRIVATE KEY", StringComparison.Ordinal)) return true;
        if (TokenPrefixes.Any(p => t.StartsWith(p, StringComparison.Ordinal))) return true;
        if (LooksLikeCardNumber(t)) return true;
        // single "word" 8-128 chars mixing >= 3 of: lower, upper, digit, symbol  => probably a password / API key
        if (t.Length is >= 8 and <= 128 && !t.Any(char.IsWhiteSpace))
        {
            int classes = (t.Any(char.IsLower) ? 1 : 0) + (t.Any(char.IsUpper) ? 1 : 0)
                        + (t.Any(char.IsDigit) ? 1 : 0) + (t.Any(c => !char.IsLetterOrDigit(c)) ? 1 : 0);
            bool urlLike = t.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || t.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
            if (classes >= 3 && !urlLike) return true;
        }
        return false;
    }

    private static bool LooksLikeCardNumber(string t)
    {
        var digits = t.Where(c => !(c == ' ' || c == '-')).ToArray();
        if (digits.Length is < 13 or > 19 || !digits.All(char.IsDigit)) return false;
        int sum = 0; bool dbl = false;
        for (int i = digits.Length - 1; i >= 0; i--)
        {
            int d = digits[i] - '0';
            if (dbl) { d *= 2; if (d > 9) d -= 9; }
            sum += d; dbl = !dbl;
        }
        return sum % 10 == 0;
    }
}
