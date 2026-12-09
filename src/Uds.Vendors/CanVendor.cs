namespace Uds.Vendors;

/// <summary>CAN hardware vendors integrated into the library.</summary>
public enum CanVendor
{
    /// <summary>ZLG (周立功) USB / PCIe CAN and CAN FD devices, <c>zlgcan.dll</c>.</summary>
    Zlg = 0,

    /// <summary>PEAK-System PCAN devices, <c>PCANBasic.dll</c>.</summary>
    Peak = 1,

    /// <summary>Vector XL devices, <c>vxlapi64.dll</c>.</summary>
    Vector = 2,

    /// <summary>ETAS BOA / OCI devices, <c>dll-apiProxy.dll</c>.</summary>
    Etas = 3,
}
