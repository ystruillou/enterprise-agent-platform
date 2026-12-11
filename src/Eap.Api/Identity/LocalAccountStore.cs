namespace Eap.Api.Identity;

/// <summary>Comptes du mode Local, lus dans la configuration au démarrage.</summary>
public sealed class LocalAccountStore
{
    // Empreinte factice : un identifiant inconnu coûte le même calcul qu'un vrai, pour ne pas révéler par le temps
    // de réponse quels identifiants existent.
    private static readonly string DummyHash = PasswordHasher.Hash(Guid.NewGuid().ToString());

    private readonly Dictionary<string, LocalUser> _users = new(StringComparer.OrdinalIgnoreCase);

    public LocalAccountStore(IEnumerable<LocalUser> users)
    {
        foreach (var u in users)
        {
            if (string.IsNullOrWhiteSpace(u.Id) || string.IsNullOrWhiteSpace(u.PasswordHash))
                throw new InvalidOperationException("Auth:Users : chaque compte doit avoir un Id et un PasswordHash.");
            if (u.DailyTokenLimit is <= 0)
                throw new InvalidOperationException($"Auth:Users : DailyTokenLimit doit être positif ({u.Id}).");
            var user = new LocalUser { Id = u.Id.Trim(), PasswordHash = u.PasswordHash.Trim(), DailyTokenLimit = u.DailyTokenLimit };
            if (!_users.TryAdd(user.Id, user))
                throw new InvalidOperationException($"Auth:Users : identifiant en double ({u.Id}).");
        }
        if (_users.Count == 0)
            throw new InvalidOperationException("Auth:Mode = Local exige au moins un compte dans Auth:Users.");
    }

    /// <summary>
    /// Empreinte courte de l'empreinte du mot de passe, inscrite dans le cookie à la connexion. Si le compte est retiré
    /// ou son mot de passe changé, elle ne correspond plus et la session ouverte est refusée. Null si le compte n'existe pas.
    /// </summary>
    public string? SessionStamp(string userId) =>
        _users.GetValueOrDefault(userId) is { } user
            ? Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(user.PasswordHash)))[..16]
            : null;

    /// <summary>Plafond de tokens par jour du compte ; null s'il n'en a pas ou s'il n'existe pas.</summary>
    public long? DailyTokenLimit(string userId) => _users.GetValueOrDefault(userId)?.DailyTokenLimit;

    /// <summary>Identifiant tel que déclaré si le mot de passe est bon, sinon null.</summary>
    public string? Authenticate(string? userId, string? password)
    {
        var user = userId is { Length: > 0 } ? _users.GetValueOrDefault(userId.Trim()) : null;
        var ok = PasswordHasher.Verify(password ?? "", user?.PasswordHash ?? DummyHash);
        return user is not null && ok ? user.Id : null;
    }
}
