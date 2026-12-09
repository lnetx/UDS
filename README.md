# UDS / DoCAN 诊断类库

面向刷写上位机的 C# UDS 诊断公共类库，覆盖 **ISO 14229-1**（UDS）与 **ISO 15765-2**（ISO-TP / DoCAN），目标框架 .NET 8。

库本身不绑定任何 CAN 厂商 SDK，只定义 `ICanChannel` 抽象。仓库内已提供 **周立功（ZLG）、PEAK（PCAN）、Vector（XL）、ETAS（BOA/OCI）** 四个适配器，全部实现同一个 `IVendorCanChannel` 契约，上层代码不感知厂商差异。

> 完整的模块设计与分层说明见 [`docs/ARCHITECTURE.md`](docs/ARCHITECTURE.md)。

## 项目结构

| 项目 | 内容 |
| --- | --- |
| `src/Uds.Abstractions` | CAN 帧模型、`ICanChannel`、`IDiagnosticTransport`、UDS 协议词汇（SID / NRC / 会话 / 寻址）、异常 |
| `src/Uds.IsoTp` | ISO 15765-2：PCI 编解码、分段、重组、流控、`IsoTpTransport` |
| `src/Uds.Core` | ISO 14229 客户端：`UdsClient`、安全访问算法、闪存下载流程、DTC 解析 |
| `src/Uds.Vendors` | 厂商无关契约：`CanVendor`、`IVendorCanChannel`、`VendorChannelRequest`、`VendorChannelDescription` |
| `src/Uds.Zlg` | 周立功 ZLG 适配器（`zlgcan.dll`），轮询接收 |
| `src/Uds.Peak` | PEAK PCAN-Basic 适配器（`PCANBasic.dll`），**事件驱动接收** |
| `src/Uds.Vector` | Vector XL 适配器（`vxlapi64.dll`），**事件驱动接收** |
| `src/Uds.Etas` | ETAS BOA/OCI 适配器（`dll-apiProxy.dll`），**回调驱动接收** |
| `src/Uds.Vendors.Hosting` | `CanChannelFactory` 与 `DiagnosticLink`：一行代码拿到「厂商通道 + ISO-TP + UDS 客户端」 |
| `samples/Uds.Sample` | 回环示例（无需硬件）与四厂商真机示例 |
| `tests/Uds.Tests` | xUnit 测试，含内存 CAN 回环、模拟 ECU、厂商帧编解码与结构体布局 |

依赖方向单向：所有适配器 → `Uds.Vendors` → `Uds.Abstractions`；`Hosting` 引用全部适配器并向下依赖 `IsoTp` / `Core`。`Core` 只依赖传输抽象，不依赖 `IsoTp`，因此可以换成 DoIP 等其他载体。

## 统一的厂商接口

四个厂商无论底层 API 形态如何，对上层都是同一个接口：

```csharp
public interface IVendorCanChannel : ICanChannel
{
    CanVendor Vendor { get; }                       // 哪个厂商
    VendorChannelDescription Description { get; }   // 硬件名 / 序列号 / 位速率
}
```

一次配置、四个厂商通用：

```csharp
var request = new VendorChannelRequest
{
    Vendor = CanVendor.Peak,                       // 换成 Zlg / Vector / Etas 即可
    Configuration = new CanChannelConfiguration { BitRate = 500_000 },
    DeviceIndex = 1,
    VendorOptions = new Peak.PcanChannelOptions { UseCanFd = false },
};

await using var link = await DiagnosticLink.OpenAsync(new DiagnosticLinkOptions
{
    Channel = request,
    Addressing = DiagnosticAddressing.CreateWithFunctional(0x7E0, 0x7E8),
});

Console.WriteLine(link.Description);               // Peak PCAN_USBBUS1 ch0 500k
var vin = await link.Client.ReadDataByIdentifierAsync(0xF190);
```

`DiagnosticLink` 把「厂商通道 + ISO-TP + UdsClient」装配好，换硬件只改 `Vendor` 和 `VendorOptions`，上层诊断与刷写代码一行不动。

## 接收方式：事件优先

按要求，能用事件/回调的厂商一律不轮询：

| 厂商 | 驱动机制 | 本库实现 |
| --- | --- | --- |
| Peak | `PCAN_RECEIVE_EVENT` + Win32 事件 | `ThreadPool.RegisterWaitForSingleObject` 等驱动信号，事件到达后排空队列 |
| Vector | `xlSetNotification` 返回事件句柄 | 同上，句柄来自驱动 |
| ETAS | OCI `onFrame` 回调 | 直接注册 `CanRxCallback` 委托，帧到即回调 |
| ZLG | **驱动无接收回调**（仅 `ZCAN_SetDeviceChangeCallback`） | 只能后台轮询 `ZCAN_GetReceiveNum` + `ZCAN_Receive` |

ZLG 的轮询是驱动的限制，而非设计选择：`zlgcan.dll` 的 47 个导出中没有任何帧接收回调 API。


## 快速开始

### 0. 周立功（ZLG）真机

`src/Uds.Zlg` 已封装好，不需要自己写适配器。把 `zlgcan.dll` 和随附的 `kerneldlls` 目录放到可执行文件旁边（位数必须与进程一致），然后：

```csharp
var channel = new ZlgCanChannel(
    ZlgDeviceType.UsbCanFd200U,
    deviceIndex: 0,
    options: new ZlgChannelOptions { EnableTerminalResistor = true });

await channel.OpenAsync(new CanChannelConfiguration
{
    BitRate = 500_000,
    ChannelIndex = 0,
    SupportsCanFd = false,
});

var device = channel.GetDeviceInformation();
Console.WriteLine($"{device.HardwareType} SN {device.SerialNumber}, {device.ChannelCount} 通道");

await using var transport = new IsoTpTransport(
    channel,
    DiagnosticAddressing.CreateWithFunctional(0x7E0, 0x7E8));
transport.Start();

await using var client = new UdsClient(transport);
```

CAN FD 只需把 `SupportsCanFd = true` 并设置 `DataBitRate`，适配器会自动改用 `ZCAN_TransmitFD` / `canfd_abit_baud_rate`；ISO-TP 侧配套用 `IsoTpProtocolParameters.CanFd`（64 字节帧）。

可运行示例：

```bash
dotnet run --project samples/Uds.Sample -- zlg 0     # 真机
dotnet run --project samples/Uds.Sample              # 回环，无需硬件
```

`ZlgChannelOptions` 可配置终端电阻、非 ISO CAN FD、BRS、接收批量与轮询间隔。适配器内部用后台轮询收帧（驱动是阻塞式 API，没有回调），发送侧加锁串行化。

### 1. 实现 CAN 通道（其他厂商）

继承 `CanChannelBase` 只需实现三个方法，收到的帧交给 `Publish`：

```csharp
internal sealed class MyCanChannel : CanChannelBase
{
    protected override async Task OnOpenAsync(CanChannelConfiguration configuration, CancellationToken cancellationToken)
    {
        // 调用厂商 SDK 打开通道、注册接收回调
        _sdk.OnFrameReceived += frame => Publish(new CanFrame(frame.Id, frame.Data));
        await _sdk.OpenAsync(configuration.BitRate);
    }

    protected override async Task OnCloseAsync(CancellationToken cancellationToken) => _sdk.Close();

    protected override ValueTask OnSendAsync(CanFrame frame, CancellationToken cancellationToken)
    {
        _sdk.Write(frame.Identifier, frame.Data.ToArray());
        return ValueTask.CompletedTask;
    }
}
```

### 2. 建立诊断通道

```csharp
var channel = new MyCanChannel();
await channel.OpenAsync(new CanChannelConfiguration { BitRate = 500_000 });

var transport = new IsoTpTransport(
    channel,
    DiagnosticAddressing.CreateWithFunctional(requestId: 0x7E0, responseId: 0x7E8));

transport.Traced += (_, trace) => Console.WriteLine($"{trace.Direction} {Hex.Format(trace.Message.Span)}");
transport.Start();

await using var client = new UdsClient(transport);
```

### 3. 调用服务

```csharp
await client.DiagnosticSessionControlAsync(DiagnosticSession.Extended);
var vin = await client.ReadDataByIdentifierAsync(0xF190);
await client.SecurityAccessAsync(0x01, keyAlgorithm);

var dtcs = await client.ReadDtcByStatusMaskAsync(DtcStatus.ConfirmedDtc);
await client.EcuResetAsync(EcuResetType.HardReset);
```

### 4. 刷写

```csharp
var downloader = new UdsFlashDownloader(client, new FlashSequenceOptions
{
    SecurityLevel = 0x01,
    KeyAlgorithm = keyAlgorithm,
    EraseRoutineIdentifier = 0xFF00,
})
{
    Progress = new Progress<FlashProgress>(p => Console.WriteLine($"{p.Percent:F1}%")),
};

await downloader.RunAsync(
[
    new FlashSegment(0x0800_0000, application),
    new FlashSegment(0x0801_0000, calibration),
]);
```

`RunAsync` 按 10 → 27 → 28 → 85 → 31(擦除) → 34/36/37 → 31(校验) → 11 的顺序执行，块计数器自动回绕，失败时尽力恢复通信和 DTC 设置。

## 已实现的服务

| 服务 | 方法 |
| --- | --- |
| 0x10 DiagnosticSessionControl | `DiagnosticSessionControlAsync` |
| 0x11 ECUReset | `EcuResetAsync` |
| 0x14 ClearDiagnosticInformation | `ClearDiagnosticInformationAsync` |
| 0x19 ReadDtcInformation (子功能 0x02) | `ReadDtcByStatusMaskAsync` |
| 0x22 / 0x2E Read/WriteDataByIdentifier | `ReadDataByIdentifierAsync` / `WriteDataByIdentifierAsync` |
| 0x23 / 0x3D Read/WriteMemoryByAddress | `ReadMemoryByAddressAsync` / `WriteMemoryByAddressAsync` |
| 0x27 SecurityAccess | `SecurityAccessAsync` |
| 0x28 CommunicationControl | `CommunicationControlAsync` |
| 0x31 RoutineControl | `RoutineControlAsync` |
| 0x34 / 0x36 / 0x37 下载序列 | `RequestDownloadAsync` / `TransferDataAsync` / `RequestTransferExitAsync` |
| 0x3E TesterPresent | `TesterPresentAsync`（支持抑制响应和自动保活） |
| 0x85 ControlDtcSetting | `ControlDtcSettingAsync` |
| 任意原始报文 | `RequestAsync` |

未单独封装的服务可以用 `RequestAsync` 直接发原始字节，客户端仍会做响应匹配、NRC 处理与 P2 / P2\* 超时控制。

## 关键行为说明

- **响应待定（NRC 0x78）**：自动继续等待，切换到 P2\* 超时；超过 `MaxResponsePendingCount` 才报错。
- **流控块大小 BS=0**：按 ISO 15765-2 语义表示"后续不再需要流控"，发送方一次发完；BS>0 时每块重新等待流控并遵守 STmin。
- **填充字节**：`IsoTpProtocolParameters.PadFrames` 控制是否补齐到 8 / 64 字节，默认补齐为 `0xCC`。
- **CAN FD**：`IsoTpProtocolParameters.CanFd` 预置 64 字节帧长，单帧自动使用转义长度。
- **扩展寻址**：`DiagnosticAddressing.Mode = AddressingMode.Extended` 时自动在请求/响应前插入地址字节。
- **会话保活**：进入非默认会话后，`UdsClient` 按 `TesterPresentInterval` 发送抑制响应的 3E 00。

## 构建与测试

```bash
dotnet build Uds.sln
dotnet test tests/Uds.Tests/Uds.Tests.csproj
dotnet run --project samples/Uds.Sample
```

## 使用方需自行提供

- **驱动运行库**，放在输出目录且位数与进程一致：
  - ZLG：`zlgcan.dll` + `kerneldlls` 目录
  - PEAK：`PCANBasic.dll`（安装 PCAN-Basic 驱动包亦可）
  - Vector：`vxlapi64.dll`（安装 Vector XL Driver Library 会自动放入系统目录）
  - ETAS：`dll-apiProxy.dll`、`dll-csiBind.dll` 及其依赖目录（**仅有 32 位版本，进程须为 x86**）
- 种子-密钥算法（实现 `ISecurityAccessKeyAlgorithm`，库里的 `XorSecurityAccessKeyAlgorithm` 只是占位示例）。
- 各 ECU 的 DID、RID、擦除流程参数（通过 `FlashSequenceOptions` 配置）。
- 若需接入其他厂商，实现 `IVendorCanChannel`（或继承 `CanChannelBase` 后加一行 `Vendor`/`Description`）即可，无需改动上层。

## 各适配器实现要点

### ZLG（`Uds.Zlg`）

- **调用顺序**：`ZCAN_OpenDevice` → `ZCAN_SetValue(波特率)` → `ZCAN_InitCAN` → `ZCAN_StartCAN`，与官方 demo 一致。波特率必须在 `InitCAN` 之前设置，`initenal_resistance` 等通道属性在之后设置。
- **CAN ID 编码**：`can_id` 最高三位分别是 EFF(0x80000000) / RTR(0x40000000) / ERR(0x20000000)。
- **接收方式**：驱动无接收回调，只能后台轮询 `ZCAN_GetReceiveNum` + `ZCAN_Receive`。
- **字符串封送**：demo 直接传 `string` 依赖默认封送（x86 退化为 ANSI、x64 为 UTF-16），适配器改为显式 `LPStr`。

### PEAK（`Uds.Peak`）

- 沿用厂商官方 `PCANBasic.cs`，原样放在 `Vendor/` 目录并关闭该目录的分析器规则。
- 经典 CAN 用 `CAN_Initialize` + `CAN_Read/Write`，CAN FD 用 `CAN_InitializeFD` + `CAN_ReadFD/WriteFD`。
- 接收靠 `PCAN_RECEIVE_EVENT` 绑定的 Win32 事件；**FD 的 DLC 是 4 位编码**，适配器内置长度↔DLC 对照表并有单测覆盖。

### Vector（`Uds.Vector`）

- 直接 P/Invoke `vxlapi64.dll`，结构体按手册逐字段对齐；**`XLeventTag` 是 1 字节**，与 `timeStamp` 的偏移已由单测锁定。
- 通道掩码默认从 Vector Hardware Config 读取；产线无界面环境请用 `VectorChannelOptions.AccessMask` 显式指定。
- 联合体统一使用 `[InlineArray]` 定长缓冲，避免 `LayoutKind.Explicit` 中含托管数组字段导致的 `TypeLoadException`。

### ETAS（`Uds.Etas`）

- 对应 INCA 的 API 文档目录，实际是 ETAS BOA / OCI 接口。
- 调用链：`OCI_CreateCANControllerVersion` → `OCI_OpenCANController` → `OCI_CreateCANTxQueue` / `OCI_CreateCANRxQueue` → `OCI_AddCANFrameFilter`。**没有白名单过滤器时 OCI 会丢弃所有帧**，适配器默认注册全通过滤器。
- 接收为 `onFrame` 回调，委托实例保存在字段中防止被 GC 回收。
- 需要设备 URI（如 `ES582:1`），通过 `EtasChannelOptions.DeviceUri` 指定。


