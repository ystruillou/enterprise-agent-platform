namespace Eap.Api.Identity;

/// <summary>Origine de l'identité de l'appelant.</summary>
public enum AuthMode
{
    /// <summary>En-tête libre <c>X-User-Id</c> : développement et tests uniquement, n'importe qui peut l'écrire.</summary>
    Header,
    /// <summary>Jeton signé par Identity-Aware Proxy (Google), vérifié par l'application : déploiement Google Cloud Run.</summary>
    Iap,
    /// <summary>Comptes locaux (identifiant et mot de passe haché), session par cookie : serveur hors Google Cloud.</summary>
    Local,
}

/// <summary>Section <c>Auth</c> de la configuration.</summary>
public sealed class AuthOptions
{
    /// <summary>Par défaut le mode sûr : un oubli de configuration ferme l'accès au lieu de l'ouvrir.</summary>
    public AuthMode Mode { get; set; } = AuthMode.Iap;

    /// <summary>Mode Iap. Audience attendue pour Cloud Run : <c>/projects/NUMERO/locations/REGION/services/SERVICE</c>.</summary>
    public string? IapAudience { get; set; }

    /// <summary>
    /// Administrateurs (tableau FinOps) : adresses e-mail en mode Iap, identifiants en mode Local.
    /// Fournis par l'environnement (Auth__Admins__0…), jamais dans le dépôt.
    /// </summary>
    public List<string> Admins { get; set; } = [];

    /// <summary>Mode Local. Comptes autorisés, fournis par l'environnement (Auth__Users__0__Id, Auth__Users__0__PasswordHash…).</summary>
    public List<LocalUser> Users { get; set; } = [];

    /// <summary>
    /// Mode Local. Dossier des clés qui chiffrent le cookie de session. Sans lui, les clés sont perdues à chaque
    /// redémarrage et tous les utilisateurs doivent se reconnecter.
    /// </summary>
    public string? KeysPath { get; set; }

    public bool IsAdmin(string? identity) =>
        identity is { Length: > 0 } && Admins.Any(a => string.Equals(a.Trim(), identity, StringComparison.OrdinalIgnoreCase));
}

/// <summary>Compte local : identifiant et empreinte du mot de passe (jamais le mot de passe lui-même).</summary>
public sealed class LocalUser
{
    public string Id { get; set; } = "";
    /// <summary>Empreinte produite par <c>Eap.Api hash-password</c> (voir <see cref="PasswordHasher"/>).</summary>
    public string PasswordHash { get; set; } = "";
    /// <summary>Plafond de tokens par jour (entrée + sortie, tous agents). Vide : pas de plafond. Sert aux comptes partagés,
    /// comme un compte de démonstration dont les identifiants sont publiés.</summary>
    public long? DailyTokenLimit { get; set; }
}
