# Stage 0 · BepuPhysics 独立宿主验证

2026-12-31 · Windows x64 · Studio 基线 `d6e87fc` · [选型评估](BEPUPHYSICS_EVALUATION.md)

**建议进入隔离的 Stage 1 台架验证。** 两个 2.4.0 包在 .NET 10 进程中完成自由落体、盒地碰撞和接触冲量读取。实测静态支撑力 19.620001 N，与 2 kg 盒体的理论重量 19.62 N 一致。100 个活跃盒体平均 199.9923 Hz，仍有 3 步完成时已过下一步截止时间。两次独立通信测试中的一次出现 42.2001 ms 的控制往返。暂不把 200 Hz 或 20 ms 截止时间视为硬实时保证。

### 范围与构建

| 检查项 | 结果 |
|---|---|
| 原项目 | `studio.ps1 -Mode Build` 生成根启动器和 `.build/Studio.exe`。桌面脚本沿用 Framework64/v4.0.30319/csc.exe、C# 5、x64 和 WPF 引用，没有修改目标框架。Java 仍用原有 javac --release 17 构建，Session.java 有既有弃用提示。 |
| 独立进程 | Win 10.0.26300 x64，Intel Core Ultra 5 125H，18 个逻辑处理器。SDK 10.0.405、MSBuild 18.9.25、Microsoft.NETCore.App 10.0.16。Release 构建 0 警告、0 错误。框架依赖部署，使用本机 x64 .NET 10。 |
| 还原 | 从 NuGet 官方源禁用 HTTP 缓存还原成功，随后锁定模式还原成功。两项直接引用均用精确范围 `[2.4.0]`，锁文件记录版本和内容哈希。检查 nuspec、lib、依赖锁、deps.json 及实际输出。两个输出 DLL 的程序集版本均为 2.4.0.0，SHA-256 分别与包内 DLL 一致。 |
| 兼容性 | 两个库仅提供 lib/net6.0 DLL 和 XML，无额外引擎原生库。BepuPhysics 的 net6.0 组要求 BepuUtilities ≥ 2.4.0，后者的依赖组为空。无其他 NuGet 库。宿主成功加载并执行，无需安装 .NET 6。 |
| 执行环境 | 受限环境中 SDK 查询 Windows 服务、NuGet DNS 和命名管道连接曾分别报拒绝访问、NU1301 和 UnauthorizedAccessException。获得对应系统访问后操作成功。未降低管道访问限制。 |

在仓库根目录使用 PowerShell 复现。运行 ipc-test 会另启本项目的 serve 子进程，自动测试并退出。

```powershell
.\studio.ps1 -Mode Build
dotnet restore .\PhysicsHost --locked-mode --source https://api.nuget.org/v3/index.json
dotnet build .\PhysicsHost -c Release --no-restore
dotnet list .\PhysicsHost package --include-transitive --no-restore
$exe = '.\PhysicsHost\bin\Release\net10.0\win-x64\PhysicsHost.exe'
& $exe test
& $exe ipc-test
& $exe benchmark 15
.\studio.ps1 -Mode Test -Project runtime/fixtures/lifecycle
```

需要手动接入时，单独运行 `& $exe serve FTCPhysicsStage0`，使用下文的管道协议，Ctrl+C 或 shutdown 退出。Studio 仍从原启动器启动。两个程序互不启动或引用对方。分发测试宿主时保留整个输出目录。

### 新增文件与职责

| 文件 | 职责 |
|---|---|
| [PhysicsHost.csproj](../PhysicsHost/PhysicsHost.csproj)、[packages.lock.json](../PhysicsHost/packages.lock.json)、[.gitignore](../PhysicsHost/.gitignore) | SDK 工程、版本锁、忽略 bin 与 obj |
| [Program.cs](../PhysicsHost/Program.cs) | 命令行分派、取消、失败退出码 |
| [PhysicsSettings.cs](../PhysicsHost/Physics/PhysicsSettings.cs)、[PhysicsWorld.cs](../PhysicsHost/Physics/PhysicsWorld.cs) | SI 单位、固定参数、BufferPool、Simulation、形状、积分和世界释放 |
| [ContactProbe.cs](../PhysicsHost/Physics/ContactProbe.cs) | 单盒体流形采样和约束冲量提取 |
| [FixedStepClock.cs](../PhysicsHost/Physics/FixedStepClock.cs)、[PhysicsDiagnostics.cs](../PhysicsHost/Diagnostics/PhysicsDiagnostics.cs) | 绝对截止时间、采样、分位数及进程资源 |
| [PhysicsProtocol.cs](../PhysicsHost/Communication/PhysicsProtocol.cs)、[PhysicsServer.cs](../PhysicsHost/Communication/PhysicsServer.cs) | 帧、消息和命令校验、单连接管道服务 |
| [PhysicsTests.cs](../PhysicsHost/Tests/PhysicsTests.cs)、[PipeTest.cs](../PhysicsHost/Tests/PipeTest.cs) | A/B/C 和时钟断言、跨进程客户端与 RTT 测量 |
| [THIRD-PARTY.md](../PhysicsHost/THIRD-PARTY.md)、本报告 `docs/STAGE0_PHYSICS_VALIDATION.md` | 宿主独立归属声明和验证记录 |

唯一修改的既有文件是 [installer/windows/THIRD-PARTY.md](../installer/windows/THIRD-PARTY.md)。未改原评估报告、安装构建逻辑、WPF 与渲染器、机器人模型、Direct Hardware Binding、PlanarDrive、VirtualHardware、VirtualMotor、Java Runtime 或 TeamCode。未加入轮系或赛场动力学。

### A / B / C 实测

单线程、Z 向上，地面为 32 × 32 × 1 m 静态盒，顶面 z = 0。动态立方体边长 0.5 m、质量 2 kg、初始质心高度 2 m。按实际积分 dt 施加 −9.81 m/s²，无额外阻尼。摩擦系数 0.7，最大恢复速度 2 m/s，SpringSettings(30, 1)，8 次速度迭代、1 个求解子步。禁用睡眠以持续读取接触。参数仅服务本次验证。

**A · 自由落体通过。** 前 100 步逐步对比解析解。速度误差须小于 0.0001 m/s，高度误差上限按半隐式欧拉的 g·t·dt/2 加 0.0001 m 浮点余量确定。

| t (s) | 实测 z (m) | 实测 vz (m/s) | 高度绝对误差 (m) |
|---:|---:|---:|---:|
| 0.1 | 1.948497 | −0.981000 | 0.002453 |
| 0.2 | 1.798895 | −1.961999 | 0.004905 |
| 0.3 | 1.551193 | −2.943001 | 0.007358 |
| 0.4 | 1.205390 | −3.924003 | 0.009810 |
| 0.5 | 0.761487 | −4.905000 | 0.012263 |

**B · 碰撞通过。** 跑 2,000 步共 10 s。最低竖直速度 −5.787898 m/s，第 120 步发生明显减速。用四元数计算旋转盒体沿竖直方向的支撑半径，得到最大瞬时角点穿透 8.07282 mm，低于本测试的 10 mm 上限。后 1,000 步底部距地面最大绝对偏差 0.276119 mm，竖直速度绝对值持续小于 0.001 m/s。最终 z = 0.2497239 m，vz = −7.37607 × 10⁻⁷ m/s。存在软约束压入，未观察到持续下沉。

**C · 接触数据通过。** 按上游 v2.4.0 [源码树](https://api.github.com/repos/bepu/bepuphysics2/git/trees/v2.4.0?recursive=1)（树 SHA `9beac0122935a1d292dc0b5f81f58f59c4e36ffe`）查验，再用公开接口对实际 NuGet 程序集编译运行。nuspec 没有构建 commit，未做可复现源码构建比对。

1. 求解前从 [INarrowPhaseCallbacks](https://github.com/bepu/bepuphysics2/blob/v2.4.0/BepuPhysics/CollisionDetection/INarrowPhaseCallbacks.cs) 的 ConfigureContactManifold 获得 CollidablePair，调用 [GetContact](https://github.com/bepu/bepuphysics2/blob/v2.4.0/BepuPhysics/CollisionDetection/ContactManifold.cs) 取首点相对 A 的偏移、法向和深度。当时的 A 位置加偏移得到世界坐标。法向由 B 指向 A。预测接触可有负深度，不能据点数推断支撑力。
2. 每次完整 Timestep 结束后从当前 BodyReference.Constraints 取有效 ConnectingConstraintHandle，调用 [NarrowPhase.TryExtractSolverContactData](https://github.com/bepu/bepuphysics2/blob/v2.4.0/BepuPhysics/CollisionDetection/NarrowPhase.cs#L139-L168)。该版本也有 TryExtractSolverContactPrestepAndImpulses。这里选前者以同时核对动态句柄。[Accessor](https://github.com/bepu/bepuphysics2/blob/v2.4.0/BepuPhysics/CollisionDetection/ContactConstraintAccessor.cs#L310-L333) 已将目标 SIMD 通道偏移到索引 0。只在回调内读取 [凸接触接口](https://github.com/bepu/bepuphysics2/blob/v2.4.0/BepuPhysics/Constraints/Contact/ContactConvexCommon.cs) 的 GetPenetrationImpulseForContact 和 GetTangentFriction，保存标量。
3. 单动态体约束不携带静态句柄。通过单盒体、单地面、单约束的断言和同一步流形补齐地面身份。两种句柄有独立编号空间。多静态体要另建配对映射，禁止沿用单对假设。凸流形共享一次二维切向冲量。只测模长，未还原世界切向向量、扭转冲量、逐迭代内部量、双动态体或非凸接触。若缺少可读约束，可扣除已知外冲量，用动量差估计**净**接触响应，无法分解为各点载荷。

| 读数 | 实测与交叉验证 |
|---|---|
| 第 600 步 | Dynamic:0 与 Static:0，4 点，首点 (−0.2500011, −0.25000006, −2.98×10⁻⁸) m，法向约 (0, 0, 1)，深度 0.276089 mm |
| 碰撞 | 第 119、120 步总法向冲量分别为 0.319309、8.451641 N·s。第 120 步 m·Δvz + mg·dt 为 8.451643 N·s。全部采样接触步的最大绝对残差 2.921×10⁻⁶ N·s |
| 静态支撑 | 第 600 步合计 0.0981000 N·s。第 401–600 步按各步净冲量求和除以 1 s 得 19.620001 N |
| 横向响应 | 第 601 步先向 +X 施加 1 N·s，再记录步前速度。求解后切向冲量模和水平动量变化模均为 0.0171643 N·s，动量变化朝 −X |

### 时间调度与 Benchmark

世界只接受固定 5 ms 的完整 Timestep。模拟时间按 64 位步号乘 5 ms 计算。没有渲染或 UI 驱动。两种推进方式分别验证以下行为。

- Benchmark 用 Stopwatch 单调时钟，按起点加 ceil(n × Frequency / 200) 计算第 n 步截止时间，乘法用 Int128。未到期用 [Windows 高分辨率等待计时器](https://learn.microsoft.com/en-us/windows/win32/api/synchapi/nf-synchapi-createwaitabletimerexw) 等待，到期后重新检查。积压保留，逐步追赶，不丢步、不增大 dt。实测 100 次普通 Sleep(1) 共 1,567 ms，因此未采用它调度。365 天时刻的整数运算断言通过，实际连续运行时长见下表。长暂停后可能积压大量工作，尚无超载暂停策略。
- serve 等待客户端控制。一次有效 step 推进 4 个完整物理步，模拟时间增加 20 ms，状态查询、空闲、断线均不推进。ipc-test 额外由外部客户端以同一时钟按 20 ms 发出请求。该模式下 4 步在一批内连续计算，墙钟节奏由客户端决定。

**纯物理实测。** Release x64，同一进程依次跑 1、10、50、100 箱，间隔 1 m，均与同一地面接触。每组新建世界，快速预热 600 步后再定时预热 200 步，正式采样 15 s × 200 Hz = 3,000 步。结束逐箱确认清醒、存在约束和高度正常。计时仅包围 world.Step，不含睡眠、IPC、接触探针和渲染。Stopwatch 10 MHz，分位数按最近秩计算。操作系统抢占可能计入单步墙钟耗时。

| 活跃箱数 | 平均 μs | P95 μs | P99 μs | 最大 μs | 实际 Hz | CPU 单核 / 整机 | 工作集 / 私有 MiB |
|---:|---:|---:|---:|---:|---:|---:|---:|
| 1 | 75.885 | 152.8 | 215.7 | 623.6 | 199.9965 | 1.562% / 0.087% | 39.28 / 18.57 |
| 10 | 96.016 | 214.8 | 321.0 | 745.6 | 199.9967 | 3.021% / 0.168% | 38.84 / 18.02 |
| 50 | 163.155 | 250.9 | 818.6 | 2436.1 | 199.9951 | 1.562% / 0.087% | 39.27 / 18.49 |
| 100 | 214.755 | 320.5 | 437.1 | 2035.5 | 199.9923 | 4.271% / 0.237% | 40.70 / 19.57 |

CPU 单核百分比 = 进程 TotalProcessorTime 增量 / 实测墙钟时间 × 100%，整机值再除以 18。包含进程调度与运行时成本，短窗口下受系统计时粒度影响。内存取各组结束时的进程快照，包含前组保留的堆空间，不代表峰值或单箱增量。

| 箱数 | 总秒数 | 完成延迟 P95 μs | 最大完成延迟 μs | 完成时已过下一截止时间的步数 |
|---:|---:|---:|---:|---:|
| 1 | 15.000260 | 684.6 | 2379.6 | 0 |
| 10 | 15.000249 | 688.5 | 1587.5 | 0 |
| 50 | 15.000364 | 756.9 | 3915.6 | 0 |
| 100 | 15.000578 | 804.5 | 15089.1 | 3 |

完成延迟从该步计划开始时刻算到计算结束，包含唤醒延迟和积压。100 箱最大计算耗时 2.0355 ms，最大完成延迟 15.0891 ms。仅凭此数据无法把延迟归因于某一系统组件。未测堆叠、复杂碰撞、机器人、低配机或长时间内存增长。

### Named Pipe 与协议 v1

适用于本轮 Windows 同一用户、本机单客户端验证。使用 `NamedPipeServerStream`、`NamedPipeClientStream`、CurrentUserOnly 和异步字节流，无 TCP 端口。服务端串行处理请求，单帧读写超时 30 s。断线或超长帧关闭当前连接后继续监听，同一宿主保留世界。连接串为 `\\.\pipe\<pipeName>`。没有实现跨重启会话身份或真实 Java 客户端。

每帧为 4 字节小端有符号 Int32 长度加 UTF-8 JSON，正文限制 1–4096 字节。一个请求对应一个回复。拒绝重复或未知字段。测试客户端见 [PipeTest.cs](../PhysicsHost/Tests/PipeTest.cs)。

| 请求正文 | 动作 |
|---|---|
| `{"version":1,"op":"ping"}` | 返回 version 1 和 status pong |
| `{"version":1,"op":"state"}` | status ok，state 含 steps、timeMs、position (m)、orientation (x,y,z,w)、linearVelocity (m/s)、angularVelocity (rad/s) |
| `{"version":1,"op":"step","tick":1,"impulseZ":2}` | tick 从 1 连续递增，向唯一动态盒施加一次可选 Z 冲量，范围 ±10 N·s，默认 0。返回 4 步后的状态 |
| `{"version":1,"op":"shutdown"}` | 返回 bye，宿主退出 |

- 两个实际进程完成连接、Ping、状态、控制、错误恢复、断开重连与正常退出。首条 +2 N·s 命令后得到 steps = 4、timeMs = 20、z = 2.0175476 m、vz = 0.8038001 m/s。重复 tick 1、跳至 3 返回 wrong_tick，前后状态一致。
- 不兼容版本、未知操作、损坏 JSON、过大冲量分别返回 unsupported_version、unknown_op、bad_request、bad_impulse。4097 字节声明触发断线，重连仍为第 4 步。若回包丢失，先查 state 检查步号。进程重启后不能沿用旧会话假设。
- 每种命令连续预热 200 次，随后测 2,000 次串行往返，含双方 JSON、帧、系统调度及命令分派。ping 和 state 均无物理推进，step 含一次控制和四次 Timestep。数据直接报告，不用不同样本的分位数相减估算求解耗时。

| 轮次 | 请求 | 平均 μs | P95 μs | P99 μs | 最大 μs |
|---:|---|---:|---:|---:|---:|
| 1 | ping | 291.972 | 410.6 | 585.1 | 3187.7 |
| 1 | state | 343.578 | 448.0 | 637.0 | 3271.3 |
| 1 | step | 867.912 | 1110.2 | 1533.2 | 42200.1 |
| 2 | ping | 283.351 | 391.3 | 562.1 | 3824.6 |
| 2 | state | 331.326 | 420.0 | 632.1 | 2972.5 |
| 2 | step | 807.380 | 1029.7 | 1260.2 | 4320.3 |

每轮另发 250 个按 20 ms 调度的控制周期，逐次核对步号和模拟时间。第一轮 49.9828 Hz、等效物理 199.9312 Hz，1 次完成时已过下个控制周期。第二轮 49.9874 Hz、等效物理 199.9497 Hz，0 次超期。连续往返组与定时组独立采样，无法认定两者延迟峰值源自同一事件。

### 分发与原项目回归

[BepuPhysics](https://www.nuget.org/packages/BepuPhysics/2.4.0) 和 [BepuUtilities](https://www.nuget.org/packages/BepuUtilities/2.4.0) 均由 Ross Nordby 编写，© Bepu Entertainment LLC。[标签许可](https://github.com/bepu/bepuphysics2/blob/v2.4.0/LICENSE.md) 与包内表达式为 Apache-2.0。两包均没有附带独立 LICENSE 或 NOTICE。递归树未截断，仅发现 LICENSE.md。现有 [Apache-2.0.txt](../installer/windows/licenses/Apache-2.0.txt) 与 Apache 官网全文去除空白后一致。Release 输出已核对独立 THIRD-PARTY.md 和 licenses/Apache-2.0.txt 与仓库文件哈希一致。

按 [Apache 2.0 第 4 条](https://www.apache.org/licenses/LICENSE-2.0#redistribution)，分发时提供许可全文。保留这两个包的署名。若修改上游文件，在文件内显著标示变更。分发派生源码保留适用的版权、专利、商标及归属声明。若以后引入带 NOTICE 的版本，按条款提供所需可读归属。当前没有修改上游代码。未发布自包含运行时或更改安装包，后续自包含版本须按实际 runtime pack 复核许可与第三方声明。

Studio 开发前和完成后构建成功。用仓库 lifecycle 测试工程及独立配置启动 .build/Studio.exe，窗口标题 FTC Digital Twin Studio，响应正常，关闭退出码 0。原脚本第一次回归在 ConfigureTest.Apply 的第二次保存后报 Cannot return to Robot Configurations。未改桌面代码，原样复跑退出码 0，日志 136 条 PASS，涵盖 FTC 生命周期、硬件、传感器、运动、WPF 配置、模型及回放。失败原因未定位。场地缓存有写入权限警告，仍成功解码 13 个模块。缺少 FTC_STAGE3_PROJECT 和 FTC_STAGE3_CONFIG，脚本跳过外部 go A/B。没有运行用户队伍的实际工程或实车。

### Stage 1 建议

1. 保持隔离，先补世界重置、重复创建与销毁、复合刚体质心偏移和偏心撞击。验证角速度符号和重置后回放一致性。
2. 扩展到多静态面和两个动态体，显式关联碰撞对、约束与步号。分别验证法向冲量守恒、世界切向方向、休眠唤醒与不同步长下的压入误差。
3. 对 100 / 200 / 400 Hz 在多负载下重复长时采样。分段计时定位 42 ms 尾延迟和调度积压，再决定超载、暂停、断线和重启策略。加会话代号和超时恢复测试。
4. 另行安排离线自包含发布、干净机器及真实 Java 控制链路验证。在这些门槛通过前保留现有后端和默认执行路径。
