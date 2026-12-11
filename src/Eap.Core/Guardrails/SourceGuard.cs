namespace Eap.Core.Guardrails;

/// <summary>
/// Garde-fou de sortie : une réponse ne peut citer que des documents de la base de connaissances.
/// Le prompt le demande déjà, mais un modèle n'obéit pas toujours (Gemini invente « Consignes générales » quand il n'a
/// pas de source). Le code, lui, le garantit : une citation invérifiable est remplacée par une mention honnête.
/// </summary>
public static class SourceGuard
{
    public const string RuleName = "source_inventee";
    public const string Replacement = "Source : aucune source vérifiable dans la documentation.";

    public static (string Answer, GuardrailAction? Action) Apply(string answer, KnownSources known)
    {
        var invalid = SourceLine.All(answer).Where(c => known.UnknownPart(c.Text) is not null).ToList();
        if (invalid.Count == 0) return (answer, null);

        // De la fin vers le début, pour que les positions restent valides. Seule la référence est remplacée :
        // le commentaire qui la suit (l'argument d'un relecteur de conformité) est conservé.
        var sb = new System.Text.StringBuilder(answer);
        foreach (var c in invalid.OrderByDescending(c => c.Start))
            sb.Remove(c.Start, c.Length).Insert(c.Start, c.Comment.Length == 0 ? Replacement : $"{Replacement} {c.Comment}");

        // Le texte inventé n'est pas recopié dans le détail : il peut provenir de la question (données utilisateur).
        return (sb.ToString(), new GuardrailAction(RuleName, invalid.Count == 1 ? "citation remplacée" : $"{invalid.Count} citations remplacées"));
    }
}
