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
            var user = new LocalUser { Id = u.Id.Trim(), PasswordHash = u.PasswordHash.Trim() };
            if (!_users.TryAdd(user.Id, user))
                throw new InvalidOperationException($"Auth:Users : identifiant en double ({u.Id}).");
        }
        if (_users.Count == 0)
            throw new InvalidOperationException("Auth:Mode = Local exige au moins un compte dans Auth:Users.");
    }

    /// <summary>Identifiant tel que déclaré si le mot de passe est bon, sinon null.</summary>
    public string? Authenticate(string? userId, string? password)
    {
        var user = userId is { Length: > 0 } ? _users.GetValueOrDefault(userId.Trim()) : null;
        var ok = PasswordHasher.Verify(password ?? "", user?.PasswordHash ?? DummyHash);
        return user is not null && ok ? user.Id : null;
    }
}
