using System.Security.Cryptography;

namespace Eap.Api.Identity;

/// <summary>
/// Empreinte de mot de passe PBKDF2-SHA256 (600 000 itérations, sel aléatoire de 16 octets).
/// Format : <c>pbkdf2-sha256$ITERATIONS$SEL$EMPREINTE</c> (sel et empreinte en base 64).
/// </summary>
public static class PasswordHasher
{
    private const string Scheme = "pbkdf2-sha256";
    private const int Iterations = 600_000;
    private const int SaltSize = 16;
    private const int HashSize = 32;

    public static string Hash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, HashSize);
        return $"{Scheme}${Iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    /// <summary>Vrai si le mot de passe correspond. Une empreinte mal formée ne correspond à rien (pas d'exception).</summary>
    public static bool Verify(string password, string encoded)
    {
        var parts = encoded.Split('$');
        if (parts is not [Scheme, var iter, var saltB64, var hashB64] || !int.TryParse(iter, out var iterations) || iterations < 1)
            return false;
        try
        {
            var expected = Convert.FromBase64String(hashB64);
            var actual = Rfc2898DeriveBytes.Pbkdf2(password, Convert.FromBase64String(saltB64), iterations, HashAlgorithmName.SHA256, expected.Length);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch (FormatException) { return false; }
    }
}
