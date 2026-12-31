# Windows runtime guide

## 快速上手

首次在项目根目录运行 `Studio.cmd -Mode Build`，之后双击 **FTC Digital Twin Studio.exe**。首次启动显示 **无项目**，不创建机器人配置或注册示例程序。点击右上角 **Workspace** 选择含 TeamCode 的工程根目录或模块目录。仅运行可信代码，导入的 Java 程序拥有当前用户的本机权限。

桌面端在项目成功加载后才把用户选择写入 `%USERPROFILE%\AppData\LocalLow\FTC Digital Twin Studio\config\workspace.path`。下次启动会恢复该路径。路径失效时回到无项目状态 并提示重新选择。首次读取时兼容旧版 `workspace.txt`。点击项目旁的 × 会关闭当前项目并清除恢复选择。右上角 EN / 简体按钮可切换语言，偏好保存在同目录的 ui-language.txt。`-Project` 和 `FTC_PROJECT` 可覆盖本次启动，不改写历史。

未选择配置时显示 **Not Configured**。在 Configure Robot 中导入或创建并激活配置后才可初始化。已激活的有效硬件显示 **Configured**，加载失败显示 **Configuration Error**，可在驾驶站查看错误并重新导入或激活配置。

### Windows 入口与图标

在项目根目录选择需要的操作。快捷方式仅对当前 Windows 用户生效。重复创建会更新指向本目录的同名快捷方式。

~~~powershell
# 创建桌面和开始菜单快捷方式
powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File .\Create-Shortcuts.ps1
# 移除上述快捷方式
powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File .\Create-Shortcuts.ps1 -Remove
# 仅生成 GUI 启动器
powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File .\desktop\build.ps1 -LauncherOnly
# 在 .build 内的独立副本验证原生 ICO、元数据和增量构建
powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File .\desktop\test\Branding.ps1
~~~

在开始菜单搜索 **FTC Digital Twin Studio**，右键选择 **固定到任务栏**。如果之前固定了旧版脚本或临时程序，请先取消旧固定。移动项目之前先移除快捷方式，移动后重新创建并固定。启动器、主窗口和快捷方式共用 `FTCDigitalTwinStudio.Desktop`。

更换品牌时替换 `desktop/assets/Studio.ico` 并运行 `Studio.cmd -Mode Build`。EXE 使用原生多尺寸 ICO，窗口、页眉和启动画面读取同一文件的嵌入资源。`Studio.png` 留作源图。启动器已在运行时，新图标会在下次启动时显示。

GUI 每个项目目录仅启动一个实例。启动器在后台检查环境并构建桌面程序，等待 Java 返回程序列表和 WPF 完成首帧渲染。准备阶段限时 180 秒，桌面启动阶段限时 60 秒。启动器随后隐藏并管理本次子进程，主窗口退出后一起结束。日志保存在 `%LOCALAPPDATA%\FTC Digital Twin Studio\Logs\`。启动失败时可重试、复制详情或打开日志目录。开发调试仍使用 `Studio.cmd`，支持 Desktop、Build、List、Serve、Replay、Test 和 InputTest。

1. 在 **输入设置** 选择输入模式，观察两个 Gamepad 的输入来源。选择 OpMode，点 **初始化**。迭代式程序自动执行 `init_loop()`。点 **单步** 后改为手动推进等待阶段，START 后恢复自动调度。LinearOpMode 自动采样，待程序提示 ready 后再启动。
2. 点 **启动**。仅键盘模式中按 **W** 可看到左摇杆 Y 变为 +1，按 **J** 可看到 A 亮起。用 **Ctrl + Shift + F** 切换键盘归属。完整说明见[三模式手柄指南](gamepads.md)。
3. 迭代式程序点 **暂停** 后，按住按键并点 **单步**，每步推进 20 毫秒。编码器反映上一个时间段内的运动，当前功率作用于下一个时间段。
4. 迭代式程序点 **停止** 后可 **导出回放**。重新初始化、切换工程或重新加载前请先保存。下一次初始化会检查源码变化并按需重新编译。

### Virtual Driver Station（V2 P2）

默认按 Tab 打开驾驶站，点击顶部当前模式按钮可在 **Driver Station** 与 **Output Monitor** 之间切换。红条中央只显示一个当前 OpMode。左侧三角打开 **Select Auto**，只列出 `@Autonomous`，右侧三角打开 **Select TeleOp**，只列出 `@TeleOp`。即使 `group="Test"`，也按实际注解分类。可搜索名称或类名，点击列表项或确认后替换当前程序。搜索、关闭和按 Esc 都保留原选择。监控页和驾驶站共用 Java 确认的同一个 INIT 目标，初始化与运行期间锁定选择。`@Utility` 从场地控制栏下拉框启动。禁用的条目可悬停查看原因。编辑过注册名称或类型时请重新加载项目。

1. **INIT** 会重新读取硬件配置、创建 HardwareMap、检查程序注册和源文件变化，并把两个手柄的初始采样送入程序。LinearOpMode 会启动独立线程，进入 INIT 只说明已调度，请结合程序遥测确认准备情况。
2. 点击绿色三角形 **START** 运行。驾驶站计时从 START 开始，监控页总时钟和遥测时间包含 INIT 等待阶段。两者均按仿真步长推进。右侧显示 Java 发布的遥测、发布序号、仿真时间和本机收到该帧的时间。底部的两个 Gamepad 与监控页共用输入设置。切回监控页可以暂停或单步执行迭代式程序。
3. **STOP** 在初始化或运行中均可停止程序。停止后保留最后一帧，迭代式程序可导出回放。
4. **RESET ROBOT** 在当前 JVM 中先停止活动程序，再清空本次运行的仿真时钟、黑板、遥测和未导出的回放，按当前配置重建虚拟设备。已保存的文件、键位、输入模式及当前选择保留。要更换 Java 进程、重新扫描项目，请使用顶栏的 **重新加载**。

**Robot Connected** 表示已连接本机 Java 虚拟机器人。硬件注册数和就绪数分别显示，部分传感器需要程序初始化后才就绪。右下角 **Runtime Errors** 自动展开新错误，保留本次窗口中最近 50 条记录。点击标题可收起或展开。若程序阻塞且无法在停止期限内响应，Studio 会终止无响应的进程并报告断线，此时需重新加载。

点击右上角 **系统诊断** 查看注册表和执行状态。LinearOpMode 的 START 和 STOP 由 SDK 处理，不提供暂停、单步或确定性回放。电机响应和转向模型未实车标定，IMU 与虚拟 Pinpoint 由平面运动驱动。请勿据此调整实车 PID、判断自瞄精度或预测比赛路线。

### Configure Robot

点击驾驶站右上角的 **Configure Robot**。如果 OpMode 仍在初始化或运行，Studio 会先请求 STOP，等待当前程序退出后再打开编辑器。需要保留这次运行的回放时，请在应用新配置前导出。

1. **Robot Configurations** 列出启动文件和配置库中的文件。**Edit** 打开草稿，**Duplicate** 复制文件，只有 **Activate** 或 **Save & Activate** 才会切换机器人。启动配置和当前配置受删除保护，其他配置删除前需要确认。
2. **New Configuration** 创建空草稿。点击 **Add Control Hub + IMU** 后可以继续添加 Expansion Hub。点击 Hub 进入设备分类，在 **Hub Settings** 改名、查看标识和编辑场景。移除所有外接设备和下级 Hub 后可以删除最后一个 Control Hub。
3. 在 **Device Categories** 选择 DC Motors、Servos、Continuous Rotation Servos、Digital Devices、Analog Devices 或 I2C Devices，再点具体端口。Servo 与 CR Servo 分开计数，共用 S0–S5。在详情中设置设备类型、名称及传感器专属参数。所属 Hub 和端口由上级节点决定。电机方向和每转计数在「当前机器人模型 → 硬件接线」中编辑。点击底部错误可定位冲突。
4. **Done** 返回上一层并保留草稿。**Back** 或 Esc 逐级返回，离开未保存的配置前会询问是否放弃修改。**Reload** 从磁盘重新加载。**Save** 只写入文件。驾驶站提示未应用时，需显式激活要使用的配置才能 INIT。对已激活文件的修改即使重启也需要重新激活。
5. **Activate** 让现有 Java 进程按文件重建 HardwareMap，成功后回到 IDLE。返回驾驶站，检查配置名、Hub 数和硬件注册数，再选择程序并 INIT。名称区分大小写。改名并激活后，旧名称不再可用。Studio 不会修改 TeamCode。设备找不到或类型不符时，在 Runtime Errors 查看详细信息。

启动配置受保护。旧配置缺少 Hub 时，点击 **Review Wiring** 检查虚拟接线建议，核对后用 **Save As** 保存副本。直接在列表中激活原文件仍使用原始接线。默认配置库位于 `config/robots/default/`，指定其他启动文件时位于该文件旁的 `robots/<启动文件名>/`。使用命令行回放时，通过 `-Config` 指定录制时使用的 JSON。

**Import Configuration** 将 FTC XML 或 Studio JSON 载入为独立草稿。可从 Hub 列表点击 **Import**，让 XML 沿用当前草稿的匹配参数。**Export** 可导出 FTC XML 接线或包含仿真参数的 Studio JSON。导出旧版接线前请先核对迁移建议。

配置沿用运行时 JSON。版本 2 用 `hubInfo` 记录 Hub 类型和虚拟标识，`connections` 按设备名保存标识、Hub 和端口。同 ID 同类型的电机改名后，接线随设备更新。更换 ID 后请重新接线。旧 drive 轮位和速度不生效，保存时移除，保留坡度。新建机器人使用未标定的虚拟台架。CR Servo 提供功率和方向反馈，未模拟实体转速和位置。旧配置中的 IMU、Pinpoint 参数可保留。

#### V2 P1 传感器

在 Hub 的设备分类页选择传感器类型。配置库中的新文件用 `sensorVersion: 1` 标记扩展字段。另存已有配置时请核对设备名称、模型绑定和 Pod 标定。全新空配置没有底盘几何或轮位。

| 分类 | 录入与运行 |
|---|---|
| Digital Devices | D0–D7 按通道分配。Digital Channel 可由 Java 切换 INPUT/OUTPUT。REV Touch 使用低有效输入，LED 使用低有效输出。STOP 熄灯并撤销输出。 |
| Analog Input Devices | A0–A3 支持 0–3.3 V，按电压给定或关联场景。场景距离 0–2000 mm 对应 3.3–0 V，超出后为 0 V。 |
| I2C Devices | 每个 Hub 独立显示 P0–P3，接口直连对应编号的 Bus。外设行下方可在同一总线继续添加不同地址的设备。地址由驱动确定，显示 7 位十六进制。 |
| 内置 IMU | 点击 P0 的 Built-in Device 改名、选 Bosch BHI260AP 或 BNO055、设置 Logo 和 USB 方向。新建的虚拟 Control Hub 默认选 BHI260AP。没有实测安装信息时跟随 Java 的初始化参数。 |
| goBILDA Pinpoint | 新建名称建议为 `pinpoint`。按实车填写 X/Y 方向、偏移量和 ticks/mm。新建初值是虚拟 4-Bar 和 0 mm 偏移，需核对。Java 的方向、偏移和分辨率写入只改变读数标定，保留虚拟安装参数。 |

**实时输入** 在运行中点击「返回监控」，通过虚拟硬件面板的开关和滑块修改输入。取消「跟随场景」可临时接管，恢复勾选后重新按几何采样。变化在下一次 START 或 STEP 发送，暂停时可单步验证。驾驶站下方独立显示设备状态，原程序的 Telemetry 保持独立。命令行也可在 start/step 帧附加 `"inputs":{"pot":1.25,"limit":true,"switch":false}`。键必须是配置的设备名，值为电压或布尔值，设为 null 恢复原输入源。迭代式录制保留输入变化。

**编辑场景** 在「Hub Settings → 二维传感器场景」输入全局物体列表。每行用空格分隔 X、Y、半径和 #RRGGBB。坐标单位为 mm，初始底盘中心为原点，+X 向前、+Y 向左，正角度为逆时针。默认目标是 `320 0 80 #F04432` 和 `0 700 120 #2770E8`。初始探头在前方 180 mm，首个红色目标距探头 60 mm。触碰按探头是否进入物体判断，光学探头沿安装角读取最近交点。模型没有碰撞阻力、环境光或噪声。

| SDK 类型 | 地址 | 模拟范围 |
|---|---|---|
| IMU | 0x28 | 平面运动、坡度投影、角速度和 resetYaw。平地正确安装时 Pitch 和 Roll 为零。 |
| GoBildaPinpointDriver | 0x31 | SDK 12 V2 批量读和坐标重置，位置和速度缓存随 update 刷新。 |
| RevColorSensorV3 / LynxI2cColorRangeSensor | 0x52 / 0x39 | 简化光学量程分别为 150 / 100 mm，支持 ColorRangeSensor、NormalizedColorSensor 和 DistanceSensor。 |
| Rev2mDistanceSensor | 0x29 | 模拟 30–2000 mm，超出返回 DistanceSensor.distanceOutOfRange。 |
| AdafruitI2cColorSensor | 0x29 | 只测颜色，不能按 DistanceSensor 查询。 |
| HuskyLens | 0x32 | Configuration Only。保留接线和 XML，缺少视觉模型，不进入 HardwareMap。 |

颜色的 RGBA 强度随距离衰减，监控色号按主通道归类为 1 红、2 绿、3 蓝、0 无主色。REV SDK 未提供 colorNumber()。Fully Simulated 指已覆盖的逻辑信号操作，Basic Simulation 表示依赖简化模型，未知设备标为 Not Supported。Studio 按 P1 约束保留 Control Hub P0。[真实 Hub 的外部 Port 0 与 IMU 共享总线](https://ftc-docs.firstinspires.org/en/latest/tech_tips/tech-tips/tech-tip-hub-tips/tech-tip-hub-tips.html)。

**FTC XML** 导入后先检查草稿再保存并应用。支持含内置 Control Hub 的 Robot / LynxUsbDevice / LynxModule 配置。保留模块地址、Portal 序列号、设备标签、名称、port 和 bus。SDK 的 I2C port 表示条目序号，实际通道来自 bus，旧文件没有 bus 时回退到 port。未支持的设备或属性、非法接线和解析失败会中止导入，原草稿及已应用文件不变。导出仅写 SDK 字段。安装方向、输入初值、场景和 Pod 标定保留在 Studio JSON 中。导入时沿用当前配置中同名同类型设备的仿真参数。轮位和绑定只在机器人模型中配置。

**复测** 在项目根目录运行 `Studio.cmd -Mode Test`。通过后可用 `Studio.cmd -Project runtime\fixtures\configure -Config .build\desktop-check\p1.json` 运行 Sensor probe。将 pot 滑块调至 2 V 以上，或令 limit 为按下状态，检查 LED。测试生成的 FTC 接线文件位于 `.build/desktop-check/p1.xml`。

## Setup

Use 64-bit Windows with Windows PowerShell 5.1, .NET Framework 4.8 including WPF and its C# compiler, a full JDK 17+ and Android SDK Platform 34 or newer. This build was tested with Android Studio's JBR 25 and Platform 34. No Android emulator, ADB, robot hardware or .NET SDK is required.

The launcher checks JAVA_HOME, Android Studio's bundled JDK and javac on PATH. It looks for Android platforms via ANDROID_HOME, ANDROID_SDK_ROOT, the selected project's local.properties and common install paths. Set **FTC_PROJECT** or pass **-Project** to override workspace restoration. Without a project the OpMode list is empty.

~~~powershell
.\Studio.cmd -Project "C:\FTC\MyTeam"
.\Studio.cmd -Mode Build -Jdk "C:\Program Files\Android\Android Studio\jbr" -AndroidSdk "C:\Android\Sdk"
~~~

Builds use local Gradle artifacts and the SDL3 cache by default. If packages are missing, **.\Studio.cmd -Mode Build -Fetch** fetches the pinned FTC SDK, Gson and ASM artifacts from Maven Central and the Windows SDL3 release from GitHub. Studio checks SHA-256 before use. A locked desktop executable can stay open. The build selects a free slot under **.build/** when needed. Use the root GUI launcher or Studio.cmd to supply the Java executable, classpath, project and both profiles. The GUI accepts `-Project`, `-Config`, `-InputConfig`, `-Jdk`, `-AndroidSdk` and `-Fetch`. Relative GUI paths resolve from the Studio root.

| Local dependency | Purpose |
| --- | --- |
| RobotCore and Hardware 12.0.0 | Official FTC interfaces, hardware map, gamepads, base classes, navigation and telemetry |
| Pedro core and revhub 3.0.2 | For programs that use Pedro Pathing, resolve the original project dependencies locally or supply core-3.0.2.jar and revhub-3.0.2.aar in .build/dependencies. Studio verifies the local files. |
| Android platform android.jar | Type definitions for loading the SDK on a JVM |
| ASM 9.8 | Build the local SDK overlay |
| Gson 2.11.0 | Profile validation and JSON messages |
| SDL3 3.2.28 x64 | Physical gamepad discovery, normalization and Guide detection |

## Controls

See the [gamepad guide](gamepads.md) for all key bindings, device assignment, controller limitations, screenshots and tests. **Enter** sends the gamepad Start button. The separate Studio **启动** button starts the OpMode. The monitor shows live inputs even while simulation time is paused. A slow PC can advance slower than wall time.

## Reproduce a run

Run these commands from the Studio directory. Hardware tests read a separate fixture under `runtime/test`. Replay requires a project, profile and recording.

~~~powershell
.\Studio.cmd -Mode List -Project "C:\FTC\MyTeam"
.\Studio.cmd -Mode Test
.\Studio.cmd -Mode Replay -Project $env:FTC_PROJECT -Config .\robot.json -Replay .\recording.jsonl
~~~

Replace the last filename with the file exported by **导出回放**. The app buffers the current run in memory up to 64 MiB. It disables export on overflow. A recording contains the inputs, the SDK version, step size, loaded hardware profile, motor and sensor snapshots, and program telemetry. Keep the corresponding TeamCode revision separately. Playback compiles the local project and checks each recorded response, reporting the first different tick and fields. A mismatch fails the command. [The regression recording](../runtime/fixtures/lifecycle.jsonl) uses the isolated lifecycle fixture.

**Serve** uses UTF-8 JSON Lines over standard input and output. Each command receives one reply. The desktop can send an advisory `{"signal":"interrupt"}` during a blocked callback. This signal has no reply and is followed by a normal stop or reset command. TeamCode console output goes to standard error. There is no network listener. A minimal session looks like this.

~~~jsonl
{"cmd":"list"}
{"cmd":"select","className":"example.EncoderBench"}
{"cmd":"init"}
{"cmd":"step"}
{"cmd":"status"}
{"cmd":"start"}
{"cmd":"step","gamepad1":{"left_stick_y":0.5}}
{"cmd":"step","gamepad2":{"x":true}}
{"cmd":"stop"}
{"cmd":"reset"}
~~~

`select` confirms a single entry in `diagnostics.current`. Older clients may still select and initialize atomically with `init` and `className` until they use `select`. A conflicting INIT or repeated START is rejected without aborting the active instance. `status` checks worker completion and failures without advancing time. `reset` also works during INIT and RUNNING. It returns a fresh IDLE snapshot. An execution failure reports `error`, `errorCategory`, `errorType`, `opMode`, `stage` and `stackTrace`. `diagnostics.lastError` persists until a new selection, initialization or successful reset. Reload the process if `reloadRequired` is true. If a hardware profile fails registration during `list`, the reply still includes the discovered programs and the registration error so that INIT can retry after correction.

Init, start and step accept two complete gamepad samples. Unspecified controls return to neutral. Stick axes range from −1 to 1 and triggers from 0 to 1. For iterative programs INIT steps execute init_loop and RUNNING steps execute loop. For LinearOpMode the SDK worker starts in INIT. Keep sending steps during INIT and RUNNING to deliver gamepad samples, advance simulation time and collect asynchronous results. Each step advances the previous motor commands by 20 ms, then updates the SDK clock, copies the inputs and calls the program. Pausing sends no steps. An ERROR invalidates the current run. Initialize again after correcting the cause.

## Compatibility and evidence

See the [SDK support matrix](SDK_COMPATIBILITY.md) and [known limits](UNSUPPORTED_FEATURES.md).

**Import and lifecycle.** [TeamProject](../runtime/src/studio/TeamProject.java) compiles annotated Java candidates and their dependencies in memory, then verifies live SDK annotations and registration constraints without running static initializers. Invalid sources are isolated and reported when possible. A new TeamCode class loader and hardware registry are created on each initialization. The SDK and TeamCode archives are unchanged. The platform overlay redirects desktop clock, thread pool, idle yield, log, Hub detection and matrix initialization calls. LinearOpMode uses the SDK executor lifecycle. Wall-clock sleeps and third-party threads can diverge from simulated time.

**Configuration.** Select a hardware profile with **-Config**. No hardware configuration is created automatically. Each device has a generated type/name ID unless an explicit ID is supplied in connections. The optional hubs array declares logical Hub names. A connections entry uses the device name as its key and can specify id, hub and port. A port requires a declared hub. Duplicate names, IDs and same-kind ports on the same Hub are rejected. The [registry test](../runtime/test/studio/hardware/RegistryTest.java) includes a complete two-Hub fixture. Reinitialize to load edits. The input profile stays separate.

**Motion and measurements.** Only gradeX and gradeY are read from the legacy drive section. The model must explicitly enable a drive and assign distinct motor bindings and wheel part IDs to each slot. Mecanum uses four slots in front-left, back-left, front-right, back-right order. Differential uses left and right wheels sharing the same longitudinal position. The runtime integrates signed motor shaft travel using the configured wheel radii and part centers. Frames expose `drivetrain`, `bindingTargets`, `unbound`, and, when wiring is installed, `outputs` keyed by part ID and `wiringWarnings`. Motor output is shaft travel in degrees, Servo output is normalized position, and CRServo output is signed power. Recordings containing the retired articulated model must be re-recorded. The pose field reports local world coordinates in mm and radians. The independent Pinpoint device reports mm and degrees in its own resettable frame. The SDK driver caches data until update. The diagnostics object carries a publication sequence, simulation timestamp, controller and thread state, device reports and unsupported-operation count. A nonzero sequence with unchanged text may mean the user program published the same values again.
