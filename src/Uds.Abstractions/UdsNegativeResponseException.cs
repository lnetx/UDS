using Uds.Diagnostics;

namespace Uds;

/// <summary>Thrown when an ECU answers with a negative response (0x7F).</summary>
public sealed class UdsNegativeResponseException : Exception
{
    public UdsNegativeResponseException(ServiceId service, NegativeResponseCode code)
        : base($"Service 0x{(byte)service:X2} was rejected with NRC 0x{(byte)code:X2} ({code}).")
    {
        Service = service;
        Code = code;
    }

    public ServiceId Service { get; }

    public NegativeResponseCode Code { get; }

    /// <summary>True when the ECU asks the tester to keep waiting; handled internally by the client.</summary>
    public bool IsResponsePending => Code == NegativeResponseCode.RequestCorrectlyReceivedResponsePending;
}
