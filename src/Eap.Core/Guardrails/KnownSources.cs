using System.Text.RegularExpressions;
using Eap.Core.Text;
using Eap.Core.Knowledge;

namespace Eap.Core.Guardrails;

/// <summary>
/// Documents et sections réellement présents dans la base de connaissances de l'agent.
/// Méthode : on retire de la citation tout ce qui est connu (fichiers, titres de section, mots de liaison) ;
/// s'il reste du texte, c'est une source inventée. On ne découpe pas la ligne, car les titres eux-mêmes
/// contiennent « et » ou des virgules (« Retours et remboursement »).
/// </summary>
public sealed partial class KnownSources
{
    private static readonly HashSet<string> Connectors =
        ["section", "sections", "rubrique", "partie", "document", "documents", "fichier", "fiche", "fiches", "produit", "produits",
         "et", "de", "du", "des", "la", "le", "les", "l", "d", "voir"];

    private readonly List<string> _terms; // du plus long au plus court, pour retirer « Garantie » après les titres qui le contiennent

    /// <param name="contents">
    /// Texte des sections : une parenthèse dont tous les mots en proviennent est une précision tirée du document
    /// (« (Code de la consommation, art. L112-1-1) »), pas une source inventée. Le contenu ne valide QUE les parenthèses :
    /// hors parenthèses, une citation faite de mots du contenu (« Consignes service client ») reste une invention.
    /// </param>
    public KnownSources(IEnumerable<string> fileNames, IEnumerable<string> sectionTitles, IEnumerable<string>? contents = null)
    {
        _contentVocabulary = (contents ?? []).SelectMany(t => WordRegex().Matches(TextNormalizer.Normalize(t)).Select(m => m.Value)).ToHashSet();
        var files = fileNames.Select(TextNormalizer.Normalize).Distinct().ToList();
        var titles = sectionTitles.Select(TextNormalizer.Normalize).Distinct().ToList();
        // Les titres sont souvent cités sans leur référence : « Aspirateur sans fil Kerlenn Cyclone » sans « (ref. AS-CY2) ».
        var shortTitles = titles.Select(t => RefSuffixRegex().Replace(t, "").Trim()).Where(t => t.Length >= 4);
        _terms = files.Concat(titles).Concat(shortTitles).Distinct().OrderByDescending(t => t.Length).ToList();
        _stems = files.Select(Path.GetFileNameWithoutExtension).OfType<string>().ToList();
        // Vocabulaire des titres : une citation abrégée (« catalogue.md › Aspirateur ») reste valide.
        _vocabulary = titles.Concat(_stems).SelectMany(t => WordRegex().Matches(t).Select(m => m.Value)).ToHashSet();
    }

    private readonly List<string> _stems;
    private readonly HashSet<string> _vocabulary;
    private readonly HashSet<string> _contentVocabulary;

    /// <summary>Sources connues d'une base de connaissances : fichiers, titres de section et contenu.</summary>
    public static KnownSources From(IReadOnlyCollection<KnowledgeChunk> corpus) =>
        new(corpus.Select(c => c.Source), corpus.Select(c => c.Title), corpus.Select(c => c.Content));

    public bool IsKnown(string citation) => UnknownPart(citation) is null;

    /// <summary>Partie non reconnue de la référence citée (le commentaire qui la suit est ignoré), ou null si tout est connu.</summary>
    public string? UnknownPart(string citation)
    {
        var c = TextNormalizer.Normalize(SourceLine.SplitReference(citation).Reference);
        if (c.StartsWith("aucun")) return null; // « aucun document pertinent » : honnête, donc valide
        // Nom de fichier sans extension accepté seulement s'il est cité seul :
        // « Catalogue général Maison Kerlenn » ne doit pas passer parce qu'il contient « catalogue ».
        if (_stems.Contains(c.Trim())) return null;

        foreach (var term in _terms)
            c = c.Replace(term, " ");
        c = ParenthesisRegex().Replace(c, m => WordRegex().Matches(m.Value).All(w => IsKnownWord(w.Value) || _contentVocabulary.Contains(w.Value)) ? " " : m.Value);
        var leftover = WordRegex().Matches(c).Select(m => m.Value)
            .Where(w => !Connectors.Contains(w) && !_vocabulary.Contains(w)).ToList();
        return leftover.Count == 0 ? null : string.Join(" ", leftover);
    }

    private bool IsKnownWord(string w) => Connectors.Contains(w) || _vocabulary.Contains(w);

    [GeneratedRegex(@"\([^()]*\)")]
    private static partial Regex ParenthesisRegex();

    [GeneratedRegex(@"\s*\(ref[.,]? [^)]*\)")]
    private static partial Regex RefSuffixRegex();

    [GeneratedRegex(@"[a-z]{2,}")]
    private static partial Regex WordRegex();
}
