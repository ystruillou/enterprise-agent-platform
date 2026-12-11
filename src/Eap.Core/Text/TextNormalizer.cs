using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Eap.Core.Text;

/// <summary>Normalisation pour comparer des textes : accents, casse, espaces insécables, apostrophes, gras Markdown, décimales.</summary>
public static partial class TextNormalizer
{
    public static string Normalize(string text)
    {
        var s = RemoveDiacritics(text.Replace(' ', ' ').Replace(' ', ' ').Replace('’', '\'').ToLowerInvariant());
        s = DecimalRegex().Replace(s, "$1,$2"); // 39.90 -> 39,90
        s = s.Replace("**", "");                // gras Markdown
        return SpacesRegex().Replace(s, " ");
    }

    /// <summary>Retire les accents : « é » devient « e ».</summary>
    public static string RemoveDiacritics(string text)
    {
        var decomposed = text.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                sb.Append(c);
        return sb.ToString().Normalize(NormalizationForm.FormC);
    }

    [GeneratedRegex(@"(\d)\.(\d)")]
    private static partial Regex DecimalRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex SpacesRegex();
}
