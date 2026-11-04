using System.Security.Cryptography;
using System.Text;

namespace BeBoosted.Infrastructure.Drive;

/// <summary>PKCE (RFC 7636) with the S256 method.</summary>
public static class Pkce
{
    private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-._~";

    public static (string Verifier, string Challenge) Create()
    {
        var verifier = new string(RandomNumberGenerator.GetItems<char>(Alphabet, 64));
        return (verifier, ChallengeFor(verifier));
    }

    public static string ChallengeFor(string verifier) =>
        Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

    /// <summary>A random URL-safe token, for the OAuth state.</summary>
    public static string RandomToken(int bytes = 32) => Base64Url(RandomNumberGenerator.GetBytes(bytes));

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
