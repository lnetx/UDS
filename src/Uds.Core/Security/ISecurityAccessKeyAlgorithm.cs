namespace Uds.Security;

/// <summary>Computes the key for a seed sent by service 0x27 (SecurityAccess).</summary>
public interface ISecurityAccessKeyAlgorithm
{
    /// <summary>
    /// Produces the key bytes for the given seed. The returned key is copied into the request after
    /// the service id and the even sub-function.
    /// </summary>
    /// <param name="seed">Seed bytes exactly as received from the ECU.</param>
    /// <param name="level">Sub-function of the seed request, for example 0x01 for level 1.</param>
    byte[] ComputeKey(ReadOnlyMemory<byte> seed, byte level);
}
