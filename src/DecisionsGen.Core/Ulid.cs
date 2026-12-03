using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace DecisionsGen.Core;

/// <summary>
/// 26-character Crockford base32 IDs: a 48-bit millisecond timestamp followed by 80 random bits.
/// This is the shape Decisions v10 uses for element and component IDs.
/// </summary>
public static partial class Ulid
{
    private const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    [GeneratedRegex(@"\b[0-9A-HJKMNP-TV-Z]{26}\b")]
    public static partial Regex Pattern();

    public static string New() => New(DateTimeOffset.UtcNow);

    public static string New(DateTimeOffset time)
    {
        Span<char> c = stackalloc char[26];
        long ms = time.ToUnixTimeMilliseconds();
        for (int i = 9; i >= 0; i--) { c[i] = Alphabet[(int)(ms % 32)]; ms /= 32; }
        Span<byte> b = stackalloc byte[16];
        RandomNumberGenerator.Fill(b);
        for (int i = 0; i < 16; i++) c[10 + i] = Alphabet[b[i] % 32]; // 256 % 32 == 0, so this stays uniform
        return new string(c);
    }

    public static bool IsValid(string? s) => s is { Length: 26 } && Pattern().IsMatch(s);
}
