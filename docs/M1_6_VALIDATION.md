# M1.6 运行环境验收记录

## 结论

本次 12 项基础验收均有对应的桌面仿真验证。原始 BioBuzz 的 4 个 Linear 入口和 2 个迭代式入口均进入 SDK 运行阶段。额外的 AutoPath2 长运行覆盖七段，**原程序报告 P2、P7 超时跳过**。没有把路线完成率、实车精度或完整 SDK 兼容性列为通过项。

打开 [Studio.cmd](../Studio.cmd)，选择 **Diagnostics / Studio · 遥测诊断**，点 **初始化 → 启动 → 系统诊断**。该程序会自动驱动配置中的虚拟左前电机。右侧是 SDK 遥测，左侧是系统状态和设备注册信息。点击停止后发布序号停止增长。要检查原程序，切换到 AutoPath2，初始化并等到 AutoPath2 ready，再启动。普通手动程序可选 go。键盘切换仍是 Ctrl + Shift + F。

## 修复路径

- [修改前诊断](M1_6_ROOT_CAUSE_ANALYSIS.md)记录原始调用路径、实测值和根因。原来的迭代程序已经有动态遥测，但未配置的定位器、固定 IMU 和未执行的 Linear 程序无法提供新测量值。
- TeamProject 识别和编译两个入口类型。Session 向 SDK 绑定环境。Linear 复用原版 OpModeInternal.internalInit、internalStart、internalOnEventLoopIteration、internalStop 和异步异常检查。SDK 的 waitForStart、isStopRequested、opModeIsActive、sleep 和 idle 原样使用。平台适配只处理 JVM 与 Android 的差异，不修改 SDK 归档或 TeamCode。
- Registry 继承 SDK HardwareMap。typed get、tryGet、getAll 与传统映射共享设备。查询缺失或错型时记录上下文，驱动初始化失败有单独报错。重新初始化会重新读配置和创建硬件。逻辑 Hub 和端口连接可由配置声明，实际接线未知项留空。见[完整清单](BIOBUZZ_HARDWARE_INVENTORY.md)。
- 电机命令先经过动态响应，再积分轴位移。PlanarDrive 根据四轴实际增量解算局部前进、左移和转向。平移速度尺度取自原 Pedro 配置，转向用单位轮差每秒一弧度的归一化测试尺度，未推断轮距。VirtualImu 生成姿态和角速度。VirtualPinpoint 仅接收局部增量，依据安装偏移、方向、量化和驱动校准独立积分。写入坐标不改变车体真值。SDK 原驱动处理读缓存和异常校验。
- TelemetryImpl → DesktopServices.refreshUserTelemetry → 不可变发布记录 → Session.snapshot → Main 的 UTF-8 JSON 行 → RuntimeClient → Dashboard 和 SystemDiagnostics。序号随实际发布增长，界面刷新不增加计数。迭代程序当轮已显式发布则跳过额外的隐式发布。STOP 封存最后一份遥测。

## 实际验证

在 Windows 上使用本机 Android Studio JBR、Java 17 编译目标、FTC SDK 12.0.0、Pedro 3.0.2 与 .NET Framework WPF。未改变原工程的 Gradle、AGP、Java 或 SDK 版本。原始 TeamCode/src 的 40 个文件在集成测试前后按 SHA-256 比较一致。未重新执行 Android 工程的 Gradle 构建或实机部署。

~~~powershell
.\Studio.cmd -Mode Build
.\Studio.cmd -Mode Test
~~~

使用默认相邻 BioBuzz 工程或分别传入 -Project 指向原工程根目录。测试依赖见[运行说明](runtime.md)。Test 的 29 行 PASS 是分组结果，其中包括 125 帧桌面输入、78 帧 SDK 手柄专项、WPF 和回放。实际采样时刻可受机器负载影响。

| 验收项 | 本机结果与测试 |
|---|---|
| 1、2、11 · 生命周期和重启 | LinearTest 覆盖 INIT 等待、提前 STOP、START、双手柄、idle、短睡眠、30 秒睡眠中断、重复 INIT、异常、正常返回和重启。RuntimeTest.bench 覆盖迭代式 250 步及主动停止。 |
| 3、4 · 设备和错误 | BioBuzzTest 查找 17 个设备。RegistryTest 覆盖双 Hub、冲突、卸载和重载。RuntimeTest.missingSensor 确认 go 捕获缺失 odo 后诊断仍能显示。 |
| 5、6、7 · 反馈 | HardwareTest 验证速度、位置、制动、方向、到位和未支持计数。MotionTest 验证实际轴增量、坡度、IMU、零偏、独立坐标和停止。PinpointTest 验证初始化失败、正常读、复位、方向、错标定漂移及坏读恢复。 |
| 8 · 原始 Linear | RuntimeTest.auto 对 AutoCreep、AutoPath、AutoPath2、AutoPath3 分别等待原程序 ready、启动、停止并检查工作线程结束。只有 AutoPath2 额外断言路径坐标和编码器变化。 |
| 9、10 · 动态遥测 | RuntimeTest.probe 连续 60 帧逐项与硬件快照比对。WPF Smoke 读取真实文本控件，确认 6 字段变化、STOP 冻结、实际 AutoPath2 等待/启动/停止。 |
| 12 · 回归 | 工作目录和独立干净源码副本的构建及 Test 都以 0 退出。真实 go、ShovelCheck、三模式输入、桌面渲染和迭代回放通过。 |

### 诊断 OpMode 的两次 SDK 发布

| 循环 | 时间（秒） | 功率命令 | 编码器 | IMU 航向 | Pinpoint X/Y（毫米） |
|---:|---:|---:|---:|---:|---:|
| 1 | 0.020 | 0.34993 | 0 | 0.0000° | 0.000 / 0.000 |
| 60 | 1.200 | 0.12683 | 855 | −4.3735° | 152.315 / −131.456 |

第 1 帧刚下发功率，编码器还未移动。第 60 帧已经积累轴位移。桌面测试独立观察到循环 4 → 16、编码器 15 → 199、航向 −0.0746° → −1.0161°。诊断页截图由 WPF Smoke 生成在 .build/desktop-check/diagnostics.png。

### 额外长运行

在同一配置下用 serve 运行原 AutoPath2，INIT 每约 20 ms 发送一次 step，收到 ready 后 START，约每 18 ms 加上通信往返时间发送一次 step，每步仿真时间 20 ms。每 20 步采样并保留最后的 STOP。下表记录程序最后发布的位置，可能早于同一帧的硬件快照。

| tick | 发布序号 | 原程序 X / Y（英寸） | 阶段 | 左前编码器 |
|---:|---:|---|---|---:|
| 104 | 7 | 56 / 11.4 | 首段前 | 0 |
| 144 | 10 | 44.4548 / 21.4234 | P1 | 321 |
| 204 | 15 | 8.9958 / 11.404 | P1 | 2032 |
| 404 | 30 | 28.3282 / 108.747 | P2 | 441 |
| 804 | 61 | 31.1901 / 88.6903 | P4 | 2621 |
| 1204 | 91 | 31.44 / 123.3448 | P6 | 4927 |
| 1372 | 105 | 15.7891 / 94.9898 | P7 超时后退出 | 7319 |

长运行两次均出现 P2、P7 超时。没有修改路径、时间上限或控制器参数来消除超时。不能仅凭本次运行将超时归因于某一物理参数。建议先取得 RC 活动接线配置、实测直行/横移/原地转向数据和同时刻 Pinpoint、编码器、IMU 日志，再比较速度响应、航向比例和第三方库时基。详见[兼容性](SDK_COMPATIBILITY.md)及[未支持项](UNSUPPORTED_FEATURES.md)。

## M1.6 文件变更

| 位置 | 新增或修改 |
|---|---|
| 启动与适配 | 修改 studio.ps1、desktop/build.ps1、tools/SdkAdapter.java、config/biobuzz.json |
| runtime/src/studio | 修改 DesktopPlatform.java、Main.java、Session.java、TeamProject.java，新增 diagnostics/TelemetryProbe.java |
| runtime/src/com/qualcomm/robotcore/eventloop/opmode | 修改 DesktopServices.java |
| runtime/src/studio/hardware | 新增 PlanarDrive.java、Registry.java、SimDevice.java、VirtualImu.java、VirtualPinpoint.java，修改 VirtualHardware.java、VirtualDevice.java、VirtualMotor.java、VirtualServo.java，移除已替代的 StationaryImu.java |
| desktop | 新增 SystemDiagnostics.cs，修改 Main.xaml、Studio.cs、RuntimeClient.cs、Dashboard.cs、test/Smoke.cs |
| runtime/fixtures/linear | 新增 src/main/java/fixture/LinearProbe.java |
| runtime/test/studio | 新增 LinearTest.java 和 hardware 下的 BioBuzzTest.java、PinpointTest.java、RegistryTest.java、MotionTest.java，修改 RuntimeTest.java、hardware/HardwareTest.java |
| 文档 | 新增本报告、M1_6_ROOT_CAUSE_ANALYSIS.md、BIOBUZZ_HARDWARE_INVENTORY.md、SDK_COMPATIBILITY.md、UNSUPPORTED_FEATURES.md，更新 docs/runtime.md 和 readme.md 的运行说明 |
