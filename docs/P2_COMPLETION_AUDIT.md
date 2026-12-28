# FTC Digital Twin Studio — V2 P2 Completion Audit Report

2026-12-28 · Windows · 本机工作树，基线提交 `5fa7e7e`，包含开始审计时已有的未提交修改

## 1. 总体结论

**PASS WITH LIMITATIONS**。在当前 Windows、Java 注解入口、SDK 12.0.0 兼容层和虚拟硬件范围内，P2 的核心运行链路通过。建议进入**受控 V2 Beta 外测**。仅导入可信 Java 工程。尚未验证实机、原生 Android 端对照、全新外部电脑和实体双手柄，不能把结果外推到这些环境。

本次直接运行了两套原始 TeamCode、内置 bench、专用故障程序和 WPF 窗口。判断依据包括实际回调次数、SDK 对象读数、线程存活、进程退出码、状态帧、视图内容和录制回放。检查本地 RobotCore 12.0.0 中的 `AnnotatedOpModeClassFilter`、`OpModeMeta`、`OpModeManagerImpl`、`OpModeInternal`、`LinearOpMode` 和 `TelemetryImpl` 字节码，核对注册、计时、等待、停止和发布行为。保留现有桌面适配层，未改 SDK 归档或原机器人源码。

## 2. 模块完成度

表中 PASS 仅覆盖“测试证据”列描述的行为。所有测试程序均通过项目编译器、SDK 和 Session 执行。WPF 测试使用实际 XAML、Dispatcher、输入路由和 Java 子进程。指定的三个程序名来自隔离的测试工程，在回调中读取实际 Java 类名。

| 模块 | 检查项目 | 结果 | 测试证据 |
|---|---|---|---|
| A | OpMode Scanner | PASS | BioBuzz 识别 4 个 Autonomous、2 个 TeleOp，另有内置诊断。P2Audit.scanner / iterative 验证常量名称和组、嵌套类、Utility、Disabled、同名注解、重名、无效类、依赖失败、改名改类和删除 |
| A | 自定义手动注册、Kotlin、Blocks、仅二进制入口 | NOT SUPPORTED | 第 6 节列出边界 |
| B | OpMode Selection | PASS | Smoke.StationFailures 连续确认 Auto Pass 1 → Test1 → Auto Pass 3，中间不 INIT。最终 INIT 与 RUNNING 遥测均来自 AutoPass3。另逐一执行三个程序，检查分组、取消、切换锁和 STOP 后重选 |
| C | Iterative Lifecycle | PASS | P2Audit.iterative 实测 init、init_loop、start、loop、stop 分别为 1、25、1、25、1 次。WPF 未点单步也观察到多次等待回调。EncoderBench 自停于第 250 个运行步 |
| C | Linear Lifecycle | PASS | LinearTest 检查 SDK flags、等待、恢复、正常返回、异常、长睡眠中断。P2Audit.threads 检查 OpModeExecutor 身份、idle 和自停。额外运行原始 PinpointXYTeleOp |
| D | Exception Handling | PASS | P2Audit.faults 的 15 个故障分别核对 ERROR、程序、阶段、堆栈、线程和断电。WPF 验证错误面板、暂停期间异常、重试和历史 |
| E | STOP | PASS | 阻塞的 30 秒迭代 init 被中断并执行 stop。Linear 等待和睡眠可取消。普通子线程退出。故意拒绝中断的程序返回 ERROR 并退出隔离 JVM，未报告正常 STOP |
| E | RESET ROBOT | PASS | 40 次 reset，另从 IDLE、INIT、RUNNING、STOPPED、错误状态恢复。两个 Hub、端口、改名后的 Flywheel、配置文件字节和再次运行结果一致 |
| F | Runtime Diagnostics | PASS | Java 回传 current、lifecycle、duration、thread、设备表和 lastError。25 个等待步未计入运行时间，25 个运行步为 0.50 s，总时钟 1.00 s。STOP 冻结，RESET 清零 |
| Integration | HardwareMap | PASS | 查询当前配置、缺设备、错类型、IMU 初始化异常、驱动不支持、运行中关闭、配置损坏和恢复。原始 go 缺少 odo 时由程序捕获并保留诊断 |
| Integration | Gamepad | PASS | 两路 INIT 与实时输入、切换、释放、重新绑定。既有 130 个桌面到 SDK 样本及 SDL3 虚拟设备、WPF 键盘测试，STOP 后旧 SDK 输入回中 |
| Integration | Telemetry | PASS | 双 update 共 106 次实际发布，另有 60 个 SDK 动态样本。对照编码器、航向和里程计，检查暂停、终止、切换后的序列与文本 |
| Integration | Virtual Robot | PASS | go 驱动、吸球、飞轮和舵机，ShovelCheck 双手柄边沿，AutoPath2 的 Pedro 运动与 Pinpoint 反馈。STOP 后电机禁用、CRServo 归零、旧舵机拒绝写入 |
| Integration | Driver Station | PASS | WPF 确认唯一选择、运行身份、INIT、START、STOP、RESET、异常、时间、诊断、暂停、单步和录制回放 |

## 3. 发现的问题与修复

| 问题及影响 | 修复与复测 |
|---|---|
| 原扫描只解析顶层声明和字面量，错误类、同名自定义注解或多注解可能被当成可运行程序，常量和 Utility 会漏识别 | AST 只筛候选，内存编译后按真正的 SDK 注解、类型、公开无参构造器和 SDK 名称规则校验。禁止在扫描时初始化用户类。编译失败按源文件隔离，监控页显示不可用原因 |
| 重名和重新构建可能留下旧注册，选中名称与后来编译出的类可能不符 | 以类全名标识，显示名冲突按 SDK 规则追加简名，再冲突禁用。list 和 INIT 比较源文件内容，注册发生变化时阻止沿用旧选择。每次运行使用新类加载器 |
| 原选择只在 WPF 存在，Runtime 接收任意 INIT 目标 | 新增 select 确认和身份核对。显式选择后拒绝不一致的 INIT，保留原 JSONL 按类名一步初始化的入口 |
| 原迭代 INIT 等待阶段没有自动调度，且首帧没有手柄 | 桌面自动发步进帧，手动单步仍可用。绑定 SDK Gamepad 后再进入 init 或 runOpMode。恢复迭代前后钩子 |
| 重复 INIT 触发整场 abort，下一次 START 报 Cannot start in IDLE。并发启动、停止缺少底层互斥 | 区分命令拒绝与程序失败，串行化生命周期，STOP 等待在途命令，清理期间拒绝新启动。重复点击和并发测试通过 |
| 用户普通子线程的异常与存活不受原 SDK 执行器检查。等待不响应的线程可能卡死 | 每次 INIT 建立线程组，拦截未捕获异常，停止时中断和等待退出。清理失败禁止复用 JVM，测试验证退出码 125。SDK idle 在 Windows 上增加可中断短等待 |
| 串行管道无法打断阻塞中的初始化，早期 STOP 可能等待很久 | 为卡住的回调增加独立中断通知，随后仍走正常 STOP 或 RESET。桌面保留超时断开保护，被中断的回调不导出确定性回放 |
| 错误主要写入 stderr，状态回退 IDLE，缺少原始阶段、堆栈或停止后输出证据 | 保留 ERROR、原始异常、清理异常、OpMode、阶段和最终硬件帧。新的选择或成功重置清除当前错误，保留带时间戳的历史。缩小对 Pedro 中断的例外处理 |
| 暂停后缺少对子线程失败的检查。节流渲染会让暂停瞬间的 tick 停留在较早帧 | 增加不推进时钟的 status，暂停时先同步最后一帧，暂停期间继续检查。用文件触发真实子线程在暂停后抛错，核对 tick 未变化 |
| 驾驶站显示含 INIT 的总时钟，选择更换和配置失效可能残留旧状态 | 单独计算 START 后时长，监控页保留总仿真时间。清理旧输入、实例与遥测上下文。失效的活动配置不再沿用原设备表，修复后可在同一会话重跑 |
| 新诊断字段导致旧录制在第 0 帧失配 | 识别完整的原七字段诊断格式，使用原 SDK 线程语义逐字段校验。实际旧格式 7 帧通过，篡改遥测序号的副本按预期失败。新录制检查完整新结构 |

## 4. 测试结果

### 最终运行记录

按日志中以 `PASS ` 开头的检查组计数，一个组可能包含多次运行和多条断言。各轮有重复覆盖，不合并为独立用例总数。失败数量指最终未通过的断言或测试组。负向场景要求观察到预期失败和安全清理。

| 运行 | 通过 | 失败 | 跳过与解释 | 本机证据 |
|---|---:|---:|---|---|
| 修复前默认工程 | 51 | 0 | 原套件未覆盖重复 INIT 后的状态等问题 | [基线](../.build/p2-before.log)、[重复 INIT 实际错误](../.build/p2-before-err.txt) |
| 修复后 BioBuzz 完整 Test | 78 | 0 | 无跳过，退出码 0 | [主日志](../.build/p2-bio-verified.log)、[WPF 录制](../.build/p2-bio-replay.jsonl) |
| 修复后 examples/bench 完整 Test | 66 | 0 | 1 个 BioBuzz 专属分支按工程条件跳过，已在上一行执行。退出码 0 | [bench 日志](../.build/p2-bench-verified.log) |
| P2Audit 加原始 Linear TeleOp 工程 | 24 | 0 | 含 22 组 P2 检查、1 组原程序运行和 1 组源码指纹对照 | [Linear 日志](../.build/p2-linear.log) |
| 原格式录制兼容 | 2 | 0 | 7 帧原样回放及 1 个篡改副本被准确拒绝 | [旧录制](../.build/p2-legacy/go.jsonl)、[差异定位](../.build/p2-legacy/mismatch.log) |

另有 **5 类 NOT VERIFIED**，详见第 6 节。所有要求的 14 类桌面压力场景均已执行。正式 [Build](../.build/p2-build.log) 和 [桌面环境准备](../.build/p2-prepare.log) 成功。构建存在 SDK 内部回调钩子的 Java 弃用提示。工作树 `git diff --check` 通过。

### 可追溯的运行观察

- 主日志第 1–15 行覆盖输入、双手柄和 Linear 生命周期。第 16–35 行覆盖扫描、阶段、异常和自停。第 56–58 行覆盖 RESET、清理期拒绝、并发 START/STOP。第 59–91 行包含故意拒绝中断的子进程异常堆栈和退出断言。
- 第 92–111 行覆盖硬件、配置、传感器、XML 相关接口、时间和遥测。第 112–129 行为原始 BioBuzz。第 130–148 行为 WPF、配置重启、SDK XML 和回放。WPF 实测 Loop 4 → 17，编码器 15 → 217。普通配置下 AutoPath2 第 135 步读到第 9 次发布、路径 x 为 53.8548、lf 为 9 ticks、虚拟 odo X 为 1353.7374 mm。这是运动联动检查，未验证整条路线精度。
- 原始 BioBuzz 工程为 `1BIOBUZZ_25787-master`，原始 Linear TeleOp 工程为 `FtcRobotController-master - new`。运行前后分别比对 TeamCode/src 的 40、45 个文件，均无变化。第二个工程按其实际查找的设备名，用临时副本将 lf、lb、rf、rb、odo 映射至 0、1、2、3、pinpoint。该次运行电机 0 编码器为 420，收到 Hub IMU 和 Pinpoint 遥测。该映射只用于虚拟联调。
- 修复过程中，原 LinearTest 在重复 INIT 后尝试再次初始化，暴露了其对原中止行为的依赖。现先断言原实例仍处于等待阶段，再启动和停止。另修正了程序选择确认期间的旧错误提示、首次加载与配置重启的时序冲突。Linear 默认 250 ms 传输间隔依据 SDK 字节码验证，等待阶段先推进 13 步再检查首次发布。[暂停回归失败日志](../.build/p2-biobuzz.log) 中的偶发帧差在两套最终回归中均未重现。
- 旧格式证据通过把基线提交中的 Session、Main 和 TeamProject 编译到独立目录，沿用当前硬件层，执行 `examples/go.jsonl` 生成。篡改副本只把第一帧 telemetrySequence 从 1 改为 9001，回放在 tick 0 报 diagnostics 不匹配。
- 主日志 SHA-256 为 `AD9610B4D5FAC7AB996BE2F53D942C5FB6ECAEF0271CD1CCA67BFC01609E8DE4`。bench 日志为 `F2B11725246B202E7333780F53A6846FDEDA46121506334570175D8874523778`。Linear 日志为 `592922E96F589E47EEDE14B6498F473E45A74B1842AB83459B304E8979ACDBB7`。日志和构建产物位于被 Git 忽略的本机 `.build`，跨机器复核请重跑。

### 压力和异常覆盖

| 用户场景编号 | 实际验证 | 结果 |
|---|---|---|
| 1、2、3 | WPF 各连续触发 13 次 INIT、START、STOP 按钮事件。Java 端分别重复 25 次并检查回调计数、线程和末帧 | PASS |
| 4 | INIT 发出后立即停止，另用文件标记确认已经进入 30 秒阻塞 init，再停止并验证清理 | PASS |
| 5 | Linear 立即 START/STOP 20 轮，另用屏障发起 30 轮同时 START 与 STOP，核对每次 stop 仅一次 | PASS |
| 6、7 | 30 秒 sleep 中 STOP，waitForStart 中 STOP，检查中断、标志、关闭输出和线程退出 | PASS |
| 8、9、12 | 故障注入覆盖 init、init_loop、start、loop、stop、runOpMode、后台线程、SDK 遥测和硬件。确认 ERROR 后再次成功运行 | PASS |
| 10、13 | 连续选择 3 个程序，STOP 后立即切换，核验唯一类名、空遥测和新输入 | PASS |
| 11 | 重复重置，检查子线程、黑板、硬件状态、位姿、已保存配置、改名设备和 Hub 端口 | PASS |
| 14 | stop 回调进入清理后以 CountDownLatch 通知，清理期间尝试 INIT、START、RESET 均被拒绝，真正退出后重跑成功 | PASS |

### 复现

本机使用 Android Studio JBR 25.0.4，Java 编译目标 17，android-34，RobotCore 和 Hardware 12.0.0。以下命令从 Studio 根目录运行。默认 Test 已接入 P2Audit，不要求另一套外部工程。最后一条为本机额外 Linear 验证。源码指纹的第二次对照为测试外的单独 PowerShell 检查。

~~~powershell
$env:JAVA_HOME = 'D:\AndroidStudio\jbr'
$env:ANDROID_HOME = 'D:\AndroidStudio-SDK'
$bio = '..\..\java\FTC\25787-guangzhou1\1BIOBUZZ_25787-master'
.\Studio.cmd -Mode Build
.\Studio.cmd -Mode Test -Project $bio
.\Studio.cmd -Mode Test -Project .\examples\bench
$cp = ".build\classes;.build\lib\*;$env:ANDROID_HOME\platforms\android-34\android.jar;.build\tests"
& "$env:JAVA_HOME\bin\java.exe" '-Dfile.encoding=UTF-8' -cp $cp studio.P2Audit (Resolve-Path config\biobuzz.json).Path 'D:\AndroidStudioProjects\FtcRobotController-master - new'
~~~

## 5. 修改文件

下表仅列本轮实际编辑的文件。已有 P0、P1 工作树改动保留。构建脚本重新生成根目录启动器、`.build/Studio.exe`、测试程序、SDK 覆盖类和本地证据。

| 文件 | 修改原因 |
|---|---|
| [TeamProject.java](../runtime/src/studio/TeamProject.java) | 校验编译类、名称、冲突、变更和无效入口 |
| [Session.java](../runtime/src/studio/Session.java) | 统一选择、命令互斥、状态机、输入、清理、错误帧、时长和旧回放结构 |
| [RunThreads.java](../runtime/src/studio/RunThreads.java) | 新增每次运行的线程归属、超时、中断和退出检查 |
| [Main.java](../runtime/src/studio/Main.java) | 管道中断通知、异常详情、拒绝回执和隔离进程兜底 |
| [DesktopServices.java](../runtime/src/com/qualcomm/robotcore/eventloop/opmode/DesktopServices.java) | SDK 等待检查和 STOP 异常边界 |
| [DesktopPlatform.java](../runtime/src/studio/DesktopPlatform.java)、[SdkAdapter.java](../tools/SdkAdapter.java) | 检查实际 SDK 等待栈，适配 Windows idle |
| [Studio.cs](../desktop/Studio.cs) | 选择确认、INIT 自动调度、暂停同步、指令排队和异常恢复 |
| [RuntimeClient.cs](../desktop/RuntimeClient.cs) | 首帧输入、类名、错误详情、中断通知、回放隔离 |
| [DriverStation.cs](../desktop/DriverStation.cs)、[Main.xaml](../desktop/Main.xaml)、[SystemDiagnostics.cs](../desktop/SystemDiagnostics.cs) | 显示真实运行时长、线程、状态和错误，禁用无效入口 |
| [Programs.java](../runtime/fixtures/p2/src/main/java/fixture/Programs.java)、[P2Audit.java](../runtime/test/studio/P2Audit.java) | 新增真实 SDK 程序、故障场景、扫描重建、竞态和子进程测试 |
| [LinearTest.java](../runtime/test/studio/LinearTest.java)、[ConfigureRobotTest.java](../runtime/test/studio/ConfigureRobotTest.java) | 重复 INIT 不销毁实例，验证配置重建、失效与恢复 |
| [Smoke.cs](../desktop/test/Smoke.cs)、[ConfigureTest.cs](../desktop/test/ConfigureTest.cs)、[SensorEditorTest.cs](../desktop/test/SensorEditorTest.cs) | WPF 端到端验证，配置和传感器用例等待 Java 确认选择 |
| [studio.ps1](../studio.ps1) | 将新增审计接入常规 Test |
| [runtime.md](runtime.md)、[SDK_COMPATIBILITY.md](SDK_COMPATIBILITY.md)、[UNSUPPORTED_FEATURES.md](UNSUPPORTED_FEATURES.md)、本报告 | 更新协议、操作方式、兼容边界与证据 |

## 6. 剩余限制

| 范围 | 结果 | 外测影响 |
|---|---|---|
| 实体双手柄、真实 USB 热插拔 | NOT VERIFIED | 已测 SDL3 虚拟设备、键盘和 SDK。需实体控制器复核掉线、重新绑定和抢占 |
| 实机电机、传感器、控制器故障及整条自动路线精度 | NOT VERIFIED | 虚拟台架未做实车标定，不能据此确认实际功率、制动距离或路线命中率 |
| 原生 Android RC 与 Driver Station 同程序逐项对照 | NOT VERIFIED | 本次以本地 SDK 字节码和真实桌面执行为依据。调度、idle、仿真时间、网络和遥测节流有平台差异 |
| 人工鼠标、键盘和多 DPI 交互验收 | NOT VERIFIED | WPF 用例采用真实控件事件、命中测试和离屏渲染。未执行完整人工验收 |
| 全新无缓存外部电脑安装与启动 | NOT VERIFIED | 仅验证当前机器及现有依赖。分发前还需干净环境安装测试 |
| 手动注册和非 Java 源码入口 | NOT SUPPORTED | 未运行 @OpModeRegistrar、OpModeRegister、Kotlin、Blocks 和外部二进制注册。内置 Utility 类别通过监控页选择。重名首选项按类全名排序，可能与 Android 扫描次序不同 |
| 任意共享线程池、显式脱离线程组的线程、外部进程或自定义异常接管 | NOT SUPPORTED | 普通子线程和 SDK 执行器已测。JVM 不是权限沙盒。无法保证任意第三方任务的回收和异常上报。拒绝退出时需重新加载，无法保证用户 finally 一定执行 |
| Linear 确定性回放与暂停 | NOT SUPPORTED | 仅支持迭代式正常运行的确定性录制。SDK sleep 和第三方计时使用墙钟。手动 JSONL 客户端需要持续发送 step 或 status 才能收到异步退出和故障 |

## 7. 最终结论

- **P2 是否完成**　受测桌面范围的核心验收通过，整体为 PASS WITH LIMITATIONS。完整 FTC 平台等价性仍未证实。
- **能否外测**　可以面向使用受支持 Java 注解入口、可信 TeamCode 和虚拟台架的测试者开展受控 Beta。
- **是否有发布阻断**　在上述范围内未发现未解决的 P2 阻断缺陷。若要宣称任意 FTC 工程都可运行、实车行为等价或可直接在任意外部电脑安装，当前证据不足。
- **后续工作**　优先安排干净 Windows 环境与实体双手柄验收，再对照原生 RC / DS 和实机日志核对时间、停止及传感器反馈。涉及手动注册和独立线程池的工程应单独验证后再扩大支持范围。
