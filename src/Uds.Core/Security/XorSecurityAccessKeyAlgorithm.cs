namespace Uds.Security;

/// <summary>
/// Reference algorithm: XORs every seed byte with a fixed key. Many sample ECUs use this;
/// real projects normally plug in their own secret, so treat it as a starting point only.
/// </summary>
public sealed class XorSecurityAccessKeyAlgorithm(byte[] key) : ISecurityAccessKeyAlgorithm
{
    private readonly byte[] _key = key is { Length: > 0 }
        ? key
        : throw new ArgumentException("A non-empty key is required.", nameof(key));

    public byte[] ComputeKey(ReadOnlyMemory<byte> seed, byte level)
    {
        var result = new byte[seed.Length];
        for (var index = 0; index < seed.Length; index++)
        {
            result[index] = (byte)(seed.Span[index] ^ _key[index % _key.Length]);
        }

        return result;
    }
}
