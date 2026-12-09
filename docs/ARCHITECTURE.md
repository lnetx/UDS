# UDS 诊断类库 — 项目结构与模块设计

> 本文档描述当前代码库的实际结构与设计，用于二次开发交接与架构评审。
> 内容与代码同步核对（源码 85 个 .cs 文件，测试 117 个全部通过，构建 0 警告 0 错误）。

---

## 1. 定位与目标

面向**刷写上位机**的 C# UDS 诊断公共类库，覆盖：

- **ISO 14229-1**（UDS 诊断服务）
- **ISO 15765-2**（ISO-TP / DoCAN 网络层分段与流控）

设计约束（按优先级）：

| 约束 | 落地方式 |
| --- | --- |
| 硬件厂商与协议核心解耦 | 每个厂商独立程序集，只依赖抽象层 |
| 所有设备对上层接口统一 | 统一契约 `IVendorCanChannel` + 工厂 + `DiagnosticLink` |
| 支持事件触发的厂商不用轮询 | Peak / Vector 用 Win32 事件，ETAS 用原生回调 |
| 传输层可替换 | `IDiagnosticTransport` 抽象，`Core` 不依赖 `IsoTp` |

目标框架：**.NET 8**（`Directory.Build.props` 统一配置：Nullable、ImplicitUsings、文档生成、启用分析器）。

---

## 2. 解决方案结构

```
UDS/
├── Directory.Build.props          统一编译配置（net8.0 / nullable / 分析器）
├── Uds.sln
├── docs/ARCHITECTURE.md           本文档
├── src/
│   ├── Uds.Abstractions/          协议词汇与硬件抽象（零依赖）
│   ├── Uds.IsoTp/                 ISO 15765-2 实现
│   ├── Uds.Core/                  ISO 14229 客户端 + 刷写流程
│   ├── Uds.Vendors/               厂商无关契约层
│   ├── Uds.Zlg/                   周立功适配器
│   ├── Uds.Peak/                  PEAK 适配器
│   ├── Uds.Vector/                Vector 适配器
│   ├── Uds.Etas/                  ETAS BOA/OCI 适配器
│   └── Uds.Vendors.Hosting/       工厂 + 一站式装配
├── samples/Uds.Sample/            回环示例 + 各厂商真机示例
└── tests/Uds.Tests/               xUnit 测试（117 用例）
```

### 2.1 依赖关系（已核对的 csproj 引用）

```
                       Uds.Abstractions
                             ▲
        ┌────────────────────┼────────────────────┐
        │                    │                    │
   Uds.IsoTp            Uds.Vendors            Uds.Core
        ▲                    ▲                    ▲
        │        ┌───────────┼───────────┐        │
        │   Uds.Zlg    Uds.Peak    Uds.Vector    │
        │                    │            Uds.Etas│
        └────────────────────┴────────────────────┘
                             │
                   Uds.Vendors.Hosting
```

关键点：

- **依赖严格单向**，无循环引用。
- `Uds.Core` 只依赖 `Uds.Abstractions`，**不依赖 `Uds.IsoTp`** → 传输层可整体替换为 DoIP 等载体。
- 四个适配器各自只依赖 `Abstractions` + `Vendors`，互不引用 → 可单独出包，不拖入其他厂商的 DLL。
- `Hosting` 是唯一引用全部适配器的项目，负责运行时分发。

---

## 3. 分层设计

### 3.1 层 1：`Uds.Abstractions` — 词汇与抽象

**职责**：定义所有共享概念，不含任何实现逻辑。

| 命名空间 | 内容 |
| --- | --- |
| `Uds.Can` | `CanFrame`（帧模型）、`CanIdType`、`CanFrameType`、`CanChannelConfiguration`、`ICanChannel`、`CanChannelBase` |
| `Uds.Diagnostics` | `ServiceId`(SID)、`NegativeResponseCode`(NRC)、`DiagnosticSession`、`EcuResetType`、`RoutineControlType`、`CommunicationType`、`AddressingMode`、`DiagnosticAddressing`、`DiagnosticTrace` |
| `Uds.Transport` | `IDiagnosticTransport`（字节级报文交换抽象） |
| `Uds` | `Hex` 工具、`UdsNegativeResponseException`、`UdsProtocolException` |

**两个关键抽象**：

```csharp
// 硬件抽象：厂商适配器实现它
public interface ICanChannel : IAsyncDisposable
{
    bool IsOpen { get; }
    Task OpenAsync(CanChannelConfiguration configuration, CancellationToken ct = default);
    Task CloseAsync(CancellationToken ct = default);
    ValueTask SendAsync(CanFrame frame, CancellationToken ct = default);
    IAsyncEnumerable<CanFrame> ReceiveAsync(CancellationToken ct = default);
}

// 传输抽象：让 UdsClient 不关心是 ISO-TP 还是 DoIP
public interface IDiagnosticTransport : IAsyncDisposable
{
    ValueTask SendAsync(ReadOnlyMemory<byte> message, CancellationToken ct = default);
    Task<byte[]> ReceiveAsync(CancellationToken ct = default);
}
```

**`CanChannelBase`** 提供模板实现：把「厂商 SDK 推送帧」转换成 `IAsyncEnumerable<CanFrame>`，基于 `Channel<CanFrame>`（有界 4096、DropOldest）。子类只需实现 3 个方法：

```csharp
protected abstract Task OnOpenAsync(CanChannelConfiguration configuration, CancellationToken ct);
protected abstract Task OnCloseAsync(CancellationToken ct);
protected abstract ValueTask OnSendAsync(CanFrame frame, CancellationToken ct);
// 收到帧时调用 Publish(frame)，结束流时调用 CompleteIncoming()
```

**`DiagnosticAddressing`** 封装 DoCAN 寻址：物理请求/响应 ID、功能寻址 ID、标准/扩展 ID、普通/扩展寻址模式，并负责构造 `CanFrame` 与剥离地址扩展字节。

### 3.2 层 2：`Uds.IsoTp` — ISO 15765-2

| 类型 | 职责 |
| --- | --- |
| `IsoTpCodec` | PCI 编解码：单帧/首帧/连续帧/流控帧；12 位与 32 位转义长度；STmin 编解码 |
| `IsoTpSegmenter` | 报文 → 帧序列；首帧容量按是否转义长度动态计算 |
| `IsoTpReassembler` | 帧 → 报文状态机；序号校验、超长保护、异常复位 |
| `IsoTpTransport` | 网络层完整实现：流控协商、发送串行化、接收循环 |
| `IsoTpProtocolParameters` | 帧长（8/64）、BS、STmin、填充、N_Bs/N_Cr 超时、最大报文长度 |

**`IsoTpTransport` 的数据流**：

```
发送：SendAsync(报文)
        → Segmenter 分帧
        → 单帧直接发
        → 多帧：发首帧 → 等流控 → 按 BS/STmin 发连续帧

接收：Start() 启动后台接收循环
        → 过滤 ResponseId
        → Codec.Parse 解出 PCI
        → 流控帧 → 唤醒等待中的发送方
        → 数据帧 → Reassembler
            → 首帧 → 主动回送流控帧
            → 完成 → 写入 Channel → ReceiveAsync 返回
```

BS=0 按规范语义表示「后续不再需要流控」，发送方一次发完；BS>0 时每块重新等待流控。事件 `Traced` 输出完整收发报文，`ErrorOccurred` 报告解码或总线错误。

### 3.3 层 3：`Uds.Core` — ISO 14229 客户端

| 类型 | 职责 |
| --- | --- |
| `UdsClient` | 服务封装、请求-响应匹配、NRC 处理、会话状态、保活 |
| `UdsClientOptions` | P2/P2\* 超时、0x78 重试上限、TesterPresent 周期 |
| `MemoryRange` | 地址/长度记录与 ALFID 编码 |
| `DiagnosticTroubleCode` / `DtcStatus` | DTC 与状态位解析 |
| `ISecurityAccessKeyAlgorithm` | 种子-密钥算法接口（+ 委托适配器、XOR 参考实现） |
| `UdsFlashDownloader` | 34/36/37 刷写时序，块计数回绕，失败恢复 |
| `FlashSegment` / `FlashProgress` / `FlashSequenceOptions` | 刷写输入输出模型 |

**`UdsClient` 已封装的服务**：

| 服务 | 方法 |
| --- | --- |
| 0x10 会话控制 | `DiagnosticSessionControlAsync` |
| 0x11 ECU 复位 | `EcuResetAsync` |
| 0x14 清除 DTC | `ClearDiagnosticInformationAsync` |
| 0x19 读 DTC（子功能 0x02） | `ReadDtcByStatusMaskAsync` |
| 0x22 / 0x2E 读写 DID | `ReadDataByIdentifierAsync` / `WriteDataByIdentifierAsync` |
| 0x23 / 0x3D 读写内存 | `ReadMemoryByAddressAsync` / `WriteMemoryByAddressAsync` |
| 0x27 安全访问 | `SecurityAccessAsync` |
| 0x28 通信控制 | `CommunicationControlAsync` |
| 0x31 例程控制 | `RoutineControlAsync` |
| 0x34 / 0x36 / 0x37 下载 | `RequestDownloadAsync` / `TransferDataAsync` / `RequestTransferExitAsync` |
| 0x3E 保持连接 | `TesterPresentAsync` + 自动保活 |
| 0x85 DTC 设置 | `ControlDtcSettingAsync` |
| 任意原始报文 | `RequestAsync` |

**核心行为**：

- **请求串行化**：`SemaphoreSlim(1,1)` 保证同一 ECU 同一时刻只有一个事务。
- **响应待定（NRC 0x78）**：收到后切换到 P2\* 超时继续等待，超过 `MaxResponsePendingCount` 才抛错。
- **超时分级**：首个响应等待 P2，收到 0x78 后改等 P2\*。
- **会话保活**：进入非默认会话后按 `TesterPresentInterval` 发送抑制响应的 3E 00；复位或回默认会话自动停止。

**`UdsFlashDownloader.RunAsync` 时序**：

```
10 (进入编程会话) → 27 (安全访问，可选) → 28 (关闭通信，可选)
→ 85 (禁用 DTC，可选) → 31 (擦除，可选)
→ 34 (请求下载) → 36×N (传数据，块计数 0xFF→0x00 回绕) → 37 (结束传输)
→ 31 (校验，可选) → 11 (复位)
失败时：尽力恢复 28 / 85 状态后重新抛出异常
```

### 3.4 层 4：厂商适配器

#### 统一契约（`Uds.Vendors`）

```csharp
public interface IVendorCanChannel : ICanChannel
{
    CanVendor Vendor { get; }                       // 厂商枚举
    VendorChannelDescription Description { get; }   // 硬件名/SN/通道/位速率
}

public sealed record VendorChannelRequest           // 一份配置，四厂商通用
{
    public required CanVendor Vendor { get; init; }
    public required CanChannelConfiguration Configuration { get; init; }
    public uint DeviceIndex { get; init; }
    public object? VendorOptions { get; init; }     // 厂商专属项，类型由工厂校验
}
```

#### 四个适配器对比

| 项目 | DLL | 接收机制 | 位宽 | 特有配置 |
| --- | --- | --- | --- | --- |
| `Uds.Zlg` | `zlgcan.dll` | **轮询**（驱动无接收回调） | x86/x64 | `ZlgChannelOptions`：设备型号、终端电阻、非 ISO FD、BRS |
| `Uds.Peak` | `PCANBasic.dll` | **事件**（`PCAN_RECEIVE_EVENT`） | x86/x64 | `PcanChannelOptions`：FD 位率串、BRS |
| `Uds.Vector` | `vxlapi64.dll` | **事件**（`xlSetNotification`） | x64 | `VectorChannelOptions`：应用名、AccessMask、配置弹窗、FD 时序 |
| `Uds.Etas` | `dll-apiProxy.dll` | **回调**（OCI `onFrame`） | **宿主须为 x86** | `EtasChannelOptions`：设备 URI、采样点 |

#### 各适配器实现要点

**ZLG**
- 调用顺序：`ZCAN_OpenDevice` → `SetValue(baud_rate)` → `ZCAN_InitCAN` → `ZCAN_StartCAN`（波特率必须在 InitCAN 之前）。
- `can_id` 高三位是 EFF/RTR/ERR 标志，`ZlgFrameConverter` 双向转换并有单测。
- 字符串参数显式 `LPStr` 封送（demo 依赖默认封送，跨位数不一致）。

**PEAK**
- 沿用厂商官方 `PCANBasic.cs`，原样放 `Vendor/` 目录并仅对该目录关闭分析器。
- CAN FD 的 DLC 是 4 位编码，内置长度↔DLC 对照表（有单测锁定 0..15 全表）。
- 事件由 `ThreadPool.RegisterWaitForSingleObject` 等待，事件到达后排空队列。

**Vector**
- 直接 P/Invoke，结构体逐字段对齐手册。
- 已修正两处易错点：`XLeventTag` 实为 **1 字节**（影响 timeStamp 偏移）；联合体不能用托管数组字段（`LayoutKind.Explicit` 含 `byte[]` 会 `TypeLoadException`），改用 `[InlineArray]`。
- **通道掩码解析顺序**：显式 `AccessMask` → Vector Hardware Config 中的应用分配 → 若 `AllowHardwareConfigPopup` 为真，则 `xlSetApplConfig` 建档 + `xlPopupHwConfig` 弹窗等待用户分配后重读 → 否则抛出具可操作信息的异常。
- 产线无界面环境请显式指定 `AccessMask`，或预先在 Hardware Config 完成分配；`AllowHardwareConfigPopup` 默认关闭。

**ETAS**
- 对应仓库 `INCA刷写/API文档`，实际是 ETAS BOA/OCI 接口。
- 调用链：`OCI_CreateCANControllerVersion` → `OCI_OpenCANController` → 建 Tx/Rx 队列 → `OCI_AddCANFrameFilter`。
- **不注册白名单过滤器时 OCI 丢弃所有帧**，适配器默认注册全通过滤器。
- 回调委托保存在字段中防止被 GC 回收。
- **运行库仅 32 位**：`Uds.Etas` 保持 AnyCPU（若钉死 x86 会污染引用它的 x64 宿主），改为在 `OnOpenAsync` 中检测 `Environment.Is64BitProcess`，给出明确修复指引，而不是让加载器抛 `BadImageFormatException`。使用 ETAS 的应用需以 `<PlatformTarget>x86</PlatformTarget>` 构建。

### 3.5 层 5：`Uds.Vendors.Hosting` — 统一装配

```csharp
// 只改 Vendor 和 VendorOptions，上层诊断/刷写代码零改动
await using var link = await DiagnosticLink.OpenAsync(new DiagnosticLinkOptions
{
    Channel = new VendorChannelRequest
    {
        Vendor = CanVendor.Peak,                       // 或 Zlg / Vector / Etas
        Configuration = new CanChannelConfiguration { BitRate = 500_000 },
        DeviceIndex = 1,
        VendorOptions = new Peak.PcanChannelOptions(),
    },
    Addressing = DiagnosticAddressing.CreateWithFunctional(0x7E0, 0x7E8),
});

Console.WriteLine(link.Description);   // Peak PCAN_USBBUS1 ch0 500k
var vin = await link.Client.ReadDataByIdentifierAsync(0xF190);
```

- `CanChannelFactory.Create/OpenAsync`：按枚举分发，校验厂商选项类型，失败时自动释放已开资源。
- `DiagnosticLink`：把「厂商通道 + ISO-TP + UdsClient」装配成单一可释放对象，统一 `Traced` 事件。

---

## 4. 关键设计决策

| 决策 | 理由 |
| --- | --- |
| `Core` 不依赖 `IsoTp` | 传输层可整体替换（DoIP、K-Line 等），避免协议核心被 CAN 绑死 |
| 厂商独立成库 | 只出需要的 DLL；单一厂商升级不影响其他；符合「独立成库」要求 |
| 统一契约放在独立项目 | 适配器互不引用，靠编译期接口约束保证一致性（有测试断言四个适配器都实现契约） |
| 事件优先于轮询 | Peak/Vector/ETAS 均用驱动事件或回调；ZLG 因驱动确实无接收回调 API 才轮询 |
| 原生结构体全 blittable | 联合体用 `[InlineArray]`，避免托管引用导致 CLR 拒绝加载类型 |
| 结构体布局写单测 | P/Invoke 布局错误只在真机暴露，单测用 `Marshal.SizeOf/OffsetOf` 提前拦截 |
| ETAS 不做 `PlatformTarget=x86` | 会通过项目引用传染，导致引用 Hosting 的 x64 宿主无法加载；改为运行期显式检测 |
| 第三方封装原样保留 | `PCANBasic.cs` 不做改写，仅局部关闭分析器，便于对照官方升级 |

---

## 5. 测试策略

**117 个用例**，全部无硬件依赖，按层分布：

| 测试文件 | 覆盖内容 |
| --- | --- |
| `CanAndDataTests` | 帧模型、`Hex`、寻址、DTC 解析 |
| `IsoTpCodecTests` | PCI 编解码、转义长度、STmin 全表、异常输入 |
| `IsoTpSegmenterTests` | 分帧、序号回绕、分帧-重组往返、重组异常 |
| `UdsClientTests` | 会话、NRC、0x78 重试、超时、安全访问、多帧收发 |
| `FlashDownloaderTests` | 完整刷写时序、块大小切分、计数回绕、失败恢复 |
| `VendorAdapterTests` | 契约一致性、工厂路由、结构体布局、DLC 转换、打开前守卫 |
| `ZlgAdapterTests` | can_id 编解码、原生结构体尺寸 |

**测试基础设施**（`tests/Uds.Tests/Infrastructure/`）：

- `LoopbackCanBus`：两个内存 CAN 端点对接，无需硬件。
- `SimulatedEcu`：可编程应答的模拟 ECU（支持静默、NRC 0x78 序列）。
- `DiagnosticBench`：一键装配「测试仪 ↔ 模拟 ECU」全链路。

---

## 6. 扩展指引

### 6.1 接入新厂商

1. 新建 `src/Uds.XXX`，引用 `Uds.Abstractions` + `Uds.Vendors`。
2. 实现 `IVendorCanChannel`（通常继承 `CanChannelBase` 再补两个属性）。
3. 在 `CanVendor` 增加枚举值。
4. 在 `CanChannelFactory` 加一个分支。
5. 补布局/DLC 转换测试。

上层代码无需任何改动。

### 6.2 替换传输层（如 DoIP）

实现 `IDiagnosticTransport` 后直接喂给 `UdsClient`，`Core` 与 `IsoTp` 均无需修改。

### 6.3 新增 UDS 服务

在 `UdsClient` 加方法，内部走 `RequestAsync`，自动获得 NRC 处理、0x78 重试、P2/P2\* 超时。

---

## 7. 交付前检查清单

| 项目 | 说明 |
| --- | --- |
| 驱动运行库 | 按厂商放置对应 DLL，**位数必须与进程一致**；ETAS 仅 32 位 |
| 种子-密钥算法 | 库内 `XorSecurityAccessKeyAlgorithm` 仅为占位示例，生产需实车算法 |
| ECU 参数 | DID / RID / 擦除流程参数通过 `FlashSequenceOptions` 配置 |
| Vector 通道分配 | 无界面环境用 `AccessMask` 显式指定，避免依赖 Hardware Config |
| CAN FD | 通道 `SupportsCanFd` + ISO-TP 侧 `IsoTpProtocolParameters.CanFd` 需配套 |
| 实机验证 | 四厂商的收发热路径未经真机验证（开发环境无硬件），建议先跑 `samples` 的 `vendor` 与 `zlg` 子命令 |

---

## 8. 已知限制

1. **ZLG 接收为轮询**：驱动 47 个导出中无帧接收回调 API，属驱动能力限制。
2. **ETAS 仅支持 32 位宿主进程**：随附 BOA 运行库均为 x86 构建，适配器在 64 位进程中会给出明确提示。
3. **ETAS 的 CAN FD 未实现**：当前仅支持经典 CAN 的 8 字节路径，OCI 的 `OCI_CANMessageEx` FD 分支待补。
4. **CAN FD 的 ISO-TP 单帧容量**：按 62 字节上限实现，未覆盖部分厂商的私有扩展。
5. **Vector/ETAS 路径未经真机验证**：P/Invoke 签名与结构体布局依据官方文档与 demo 推导，并已用布局测试锁定，仍建议首次接入时逐项核对。
