namespace Uds.Security;

/// <summary>Adapts any delegate to <see cref="ISecurityAccessKeyAlgorithm"/>.</summary>
public sealed class DelegateSecurityAccessKeyAlgorithm(Func<ReadOnlyMemory<byte>, byte, byte[]> computeKey)
    : ISecurityAccessKeyAlgorithm
{
    private readonly Func<ReadOnlyMemory<byte>, byte, byte[]> _computeKey =
        computeKey ?? throw new ArgumentNullException(nameof(computeKey));

    public byte[] ComputeKey(ReadOnlyMemory<byte> seed, byte level) => _computeKey(seed, level);
}
