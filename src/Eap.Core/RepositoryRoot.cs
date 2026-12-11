namespace Eap.Core;

/// <summary>Racine du dépôt : premier dossier, en remontant l'arborescence, qui contient les sous-dossiers demandés.</summary>
public static class RepositoryRoot
{
    public static string Find(string start, params string[] requiredDirectories)
    {
        for (var dir = new DirectoryInfo(start); dir is not null; dir = dir.Parent)
            if (requiredDirectories.All(d => Directory.Exists(Path.Combine(dir.FullName, d))))
                return dir.FullName;
        throw new DirectoryNotFoundException(
            $"Dossier contenant {string.Join(" et ", requiredDirectories)} introuvable au-dessus de {start}.");
    }
}
