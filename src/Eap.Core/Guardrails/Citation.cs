namespace Eap.Core.Guardrails;

/// <summary>Mention « Source : … » dans une réponse : position de la mention et texte qui suit les deux-points (jusqu'à la fin de la ligne).</summary>
public sealed record Citation(int Start, int Length, string Text)
{
    /// <summary>Référence citée, sans le commentaire qui la suit.</summary>
    public string Reference => SourceLine.SplitReference(Text).Reference;
    /// <summary>Commentaire qui suit la référence sur la même ligne (format conformité : « Source : règle. Explication… »).</summary>
    public string Comment => SourceLine.SplitReference(Text).Comment;
}
