using System.Text.RegularExpressions;

namespace Eap.Core.Guardrails;

/// <summary>Mentions « Source : … » d'une réponse d'agent.</summary>
public static partial class SourceLine
{
    /// <summary>Première mention (texte complet de la ligne), pour l'affichage.</summary>
    public static string? Extract(string answer)
    {
        var m = Regex().Match(answer);
        return m.Success ? m.Groups["v"].Value.Trim().TrimEnd('.', '*').Trim() : null;
    }

    /// <summary>Toutes les mentions : un relecteur de conformité cite une règle par problème, pas une seule source finale.</summary>
    public static IReadOnlyList<Citation> All(string answer) =>
        Regex().Matches(answer).Select(m => new Citation(m.Index, m.Length, m.Groups["v"].Value)).ToList();

    public static string Remove(string answer) => Regex().Replace(answer, "");

    /// <summary>
    /// Sépare la référence du commentaire : la référence s'arrête à la première fin de phrase hors parenthèses.
    /// « regles.md › Crédit (Code de la consommation, art. L312). Le texte doit… » → référence « regles.md › Crédit (…) ».
    /// Les parenthèses sont ignorées pour la coupure : « art. L312 » ou « réf. AS-CY2 » ne terminent pas la référence.
    /// </summary>
    public static (string Reference, string Comment) SplitReference(string text)
    {
        var depth = 0;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '(') depth++;
            else if (c == ')' && depth > 0) depth--;
            else if (c == '.' && depth == 0)
            {
                var j = i + 1;
                while (j < text.Length && text[j] == '*') j++;           // « prix**. Toute… » : fin de gras Markdown
                if (j == text.Length || char.IsWhiteSpace(text[j]))       // « catalogue.md » n'est pas une fin de phrase
                    return (text[..i].Trim().TrimEnd('*').Trim(), text[j..].Trim());
            }
        }
        return (text.Trim().TrimEnd('*').Trim(), "");
    }

    // « Source : » en début de ligne, ou juste après une fin de phrase sur la même ligne (Claude l'écrit parfois ainsi) :
    // sans ce second cas, une source inventée « en ligne » échapperait au garde-fou.
    // [ \t] et non \s en début de ligne : \s avalerait la ligne vide qui précède, et le remplacement collerait la source au texte.
    [GeneratedRegex(@"(?:^[ \t]*|(?<=[.!?»)][ \t]+))\**[ \t]*sources?\s*\**\s*:\s*\**(?<v>.+)$", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex Regex();
}
