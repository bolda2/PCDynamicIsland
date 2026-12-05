using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace PCDynamicIsland.Core;

/// <summary>
/// Text typed on the wrong keyboard layout, put back: "hgsghl ugd;l" (English keys, meant Arabic) becomes "السلام عليكم", and
/// "اثممخ" (Arabic keys, meant English) becomes "hello". Uses the standard Windows "Arabic (101)" layout. Arabic-Indic digits
/// (٠١٢٣ / ۰۱۲۳) become 0123 on the way to English. Pure.
/// </summary>
public static class LayoutFix
{
    // US key -> what the Arabic (101) layout types on that key (lam-alef keys type two letters)
    private static readonly (string En, string Ar)[] Keys =
    {
        ("`", "ذ"), ("q", "ض"), ("w", "ص"), ("e", "ث"), ("r", "ق"), ("t", "ف"), ("y", "غ"), ("u", "ع"), ("i", "ه"), ("o", "خ"), ("p", "ح"),
        ("[", "ج"), ("]", "د"), ("a", "ش"), ("s", "س"), ("d", "ي"), ("f", "ب"), ("g", "ل"), ("h", "ا"), ("j", "ت"), ("k", "ن"), ("l", "م"),
        (";", "ك"), ("'", "ط"), ("z", "ئ"), ("x", "ء"), ("c", "ؤ"), ("v", "ر"), ("b", "لا"), ("n", "ى"), ("m", "ة"), (",", "و"), (".", "ز"),
        ("/", "ظ"),
        ("~", "ّ"), ("Q", "َ"), ("W", "ً"), ("E", "ُ"), ("R", "ٌ"), ("T", "لإ"), ("Y", "إ"), ("U", "‘"),
        ("I", "÷"), ("O", "×"), ("P", "؛"), ("A", "ِ"), ("S", "ٍ"), ("G", "لأ"), ("H", "أ"), ("J", "ـ"), ("K", "،"),
        ("X", "ْ"), ("B", "لآ"), ("N", "آ"), ("M", "’"), ("?", "؟"),
    };

    private static readonly Dictionary<char, string> EnToAr = Keys.ToDictionary(k => k.En[0], k => k.Ar);
    // longest Arabic sequences first, so "لا" turns back into "b" rather than "gh"
    private static readonly (string Ar, string En)[] ArToEn = Keys.Select(k => (k.Ar, k.En)).OrderByDescending(k => k.Ar.Length).ToArray();

    public static bool IsArabicLetter(char c) => c is >= '؀' and <= 'ۿ' && !IsArabicDigit(c);
    public static bool IsArabicDigit(char c) => c is >= '٠' and <= '٩' or >= '۰' and <= '۹';

    /// <summary>The text on the other layout, and which way it went (true = into Arabic). Unchanged text comes back as is.</summary>
    public static (string Text, bool ToArabic) Convert(string text)
    {
        int ar = text.Count(IsArabicLetter), en = text.Count(c => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z');
        if (ar > en) return (ToEnglish(text), false);
        if (en > 0) return (ToArabic(text), true);
        return (Digits(text), false);           // only digits (٠١٢٣ -> 0123) or nothing to change
    }

    public static string ToArabic(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (char c in text) sb.Append(EnToAr.TryGetValue(c, out var a) ? a : c.ToString());
        return sb.ToString();
    }

    public static string ToEnglish(string text)
    {
        var sb = new StringBuilder(text.Length);
        for (int i = 0; i < text.Length;)
        {
            bool hit = false;
            foreach (var (a, e) in ArToEn)
            {
                if (string.CompareOrdinal(text, i, a, 0, a.Length) != 0) continue;
                sb.Append(e); i += a.Length; hit = true; break;
            }
            if (hit) continue;
            char c = text[i++];
            sb.Append(IsArabicDigit(c) ? (char)('0' + (c >= '۰' ? c - '۰' : c - '٠')) : c);
        }
        return sb.ToString();
    }

    /// <summary>Arabic-Indic digits to 0-9, everything else untouched.</summary>
    public static string Digits(string text) =>
        new(text.Select(c => IsArabicDigit(c) ? (char)('0' + (c >= '۰' ? c - '۰' : c - '٠')) : c).ToArray());
}

/// <summary>A one-time code in a notification ("Your code is 482913", "G-123456", "رمز التحقق: ٤٨٢٩١٣"). Pure.</summary>
public static class OtpCodes
{
    private static readonly string[] Words =
    {
        "code", "otp", "verification", "verify", "passcode", "one-time", "one time", "security", "login", "sign in", "sign-in", "2fa",
        "pin", "كود", "رمز", "الرمز", "التحقق", "تحقق", "التفعيل", "تفعيل", "كلمة المرور", "رقم التأكيد", "تأكيد",
    };

    private static readonly Regex Number = new(@"(?<![\p{L}\p{N}])(?:G-)?(\d{3}[ -]\d{3}|\d{4,8})(?![\p{L}\p{N}])", RegexOptions.Compiled);

    /// <summary>The code (digits only), or null when the text has no code word or no code-shaped number.</summary>
    public static string? Find(string title, string message)
    {
        string text = LayoutFix.Digits(title + "\n" + message);
        string lower = text.ToLowerInvariant();
        int word = -1;
        foreach (var w in Words)
        {
            int i = lower.IndexOf(w, StringComparison.Ordinal);
            if (i >= 0 && (word < 0 || i < word)) word = i;
        }
        if (word < 0) return null;
        string? best = null; int bestScore = int.MaxValue;
        foreach (Match m in Number.Matches(text))
        {
            string code = m.Groups[1].Value.Replace(" ", "").Replace("-", "");
            if (code.Length is < 4 or > 8) continue;
            // the number right after the code word wins; one before it counts less; a bare year counts even less
            int score = m.Index >= word ? m.Index - word : (word - m.Index) + 60;
            if (code.Length == 4 && code[0] is '1' or '2' && (code.StartsWith("19", StringComparison.Ordinal) || code.StartsWith("20", StringComparison.Ordinal))) score += 200;
            if (score < bestScore) { bestScore = score; best = code; }
        }
        return best;
    }
}
