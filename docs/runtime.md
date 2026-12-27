# Windows runtime guide

## 快速上手

首次在项目根目录运行 `Studio.cmd -Mode Build`。之后双击 **FTC Digital Twin Studio.exe**，请保留项目目录和下方列出的开发环境。默认选择相邻的 25787 BioBuzz，找不到对应目录时会打开随附的单电机示例。也可点 **切换项目** 选择含有 TeamCode 的工程根目录。只运行可信代码，导入的 Java 程序拥有当前用户的本机权限。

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

GUI 每个项目目录仅启动一个实例。启动器在后台运行 `studio.ps1`，等待 Java 返回程序列表和 WPF 完成首帧渲染。准备阶段限时 180 秒，桌面启动阶段限时 60 秒。启动器随后隐藏并管理本次子进程，主窗口退出后一起结束。日志保存在 `%LOCALAPPDATA%\FTC Digital Twin Studio\Logs\`。启动失败时可重试、复制详情或打开日志目录。开发调试仍使用 `Studio.cmd`，支持 Desktop、Build、List、Serve、Replay、Test 和 InputTest。

1. 在 **输入设置** 选择输入模式，观察两个 Gamepad 的输入来源。选择 OpMode，点 **初始化**。迭代式程序可点 **单步** 执行一次 init_loop。LinearOpMode 自动采样，待程序提示 ready 后再启动。
2. 点 **启动**。仅键盘模式中按 **W** 可看到左摇杆 Y 变为 +1，按 **J** 可看到 A 亮起。用 **Ctrl + Shift + F** 切换键盘归属。完整说明见[三模式手柄指南](gamepads.md)。
3. 迭代式程序点 **暂停** 后，按住按键并点 **单步**，每步推进 20 毫秒。编码器反映上一个时间段内的运动，当前功率作用于下一个时间段。
4. 迭代式程序点 **停止** 后可 **导出回放**。重新初始化、切换工程或重新加载前请先保存。下一次初始化会重新编译选中的源码。

选择 **Diagnostics / Studio · 遥测诊断** 可独立检查 SDK 发布和硬件反馈。点击右上角 **系统诊断** 查看注册表和执行状态。LinearOpMode 的 START 和 STOP 由 SDK 处理，不提供暂停、单步或确定性回放。电机响应和转向模型未实车标定，IMU 与虚拟 Pinpoint 由平面运动驱动。请勿据此调整实车 PID、判断自瞄精度或预测比赛路线。

## Setup

Use 64-bit Windows with Windows PowerShell 5.1, .NET Framework 4.8 including WPF and its C# compiler, a full JDK 17+ and Android SDK Platform 34 or newer. This build was tested with Android Studio's JBR 25 and Platform 34. No Android emulator, ADB, robot hardware or .NET SDK is required.

The launcher checks JAVA_HOME, Android Studio's bundled JDK and javac on PATH. It looks for Android platforms via ANDROID_HOME, ANDROID_SDK_ROOT, the selected project's local.properties and common install paths. Set **FTC_PROJECT** or pass **-Project** to override the default sibling checkout under java/FTC/25787-guangzhou1. The fallback example is in [examples/bench](../examples/bench).

~~~powershell
.\Studio.cmd -Project "C:\robots\BioBuzz"
.\Studio.cmd -Project .\examples\bench
.\Studio.cmd -Mode Build -Jdk "C:\Program Files\Android\Android Studio\jbr" -AndroidSdk "C:\Android\Sdk"
~~~

Builds use local Gradle artifacts and the SDL3 cache by default. If packages are missing, **.\Studio.cmd -Mode Build -Fetch** fetches the pinned FTC SDK, Gson and ASM artifacts from Maven Central and the Windows SDL3 release from GitHub. Studio checks SHA-256 before use. A locked desktop executable can stay open. The build selects a free slot under **.build/** when needed. Use the root GUI launcher or Studio.cmd to supply the Java executable, classpath, project and both profiles. The GUI accepts `-Project`, `-Config`, `-InputConfig`, `-Jdk`, `-AndroidSdk` and `-Fetch`. Relative GUI paths resolve from the Studio root.

| Local dependency | Purpose |
| --- | --- |
| RobotCore and Hardware 12.0.0 | Official FTC interfaces, hardware map, gamepads, base classes, navigation and telemetry |
| Pedro core and revhub 3.0.2 | For BioBuzz autonomous programs, resolve the original project dependencies locally or supply core-3.0.2.jar and revhub-3.0.2.aar in .build/dependencies. Studio verifies the local files. |
| Android platform android.jar | Type definitions for loading the SDK on a JVM |
| ASM 9.8 | Build the local SDK overlay |
| Gson 2.11.0 | Profile validation and JSON messages |
| SDL3 3.2.28 x64 | Physical gamepad discovery, normalization and Guide detection |

## Controls

See the [gamepad guide](gamepads.md) for all key bindings, device assignment, controller limitations, screenshots and tests. **Enter** sends the gamepad Start button. The separate Studio **启动** button starts the OpMode. The monitor shows live inputs even while simulation time is paused. A slow PC can advance slower than wall time.

## Reproduce a run

Run the commands from the Studio directory in PowerShell. Substitute the reference robot's root or set FTC_PROJECT. For the bundled bench, use **-Project .\examples\bench** with Test. It explicitly skips the imported BioBuzz programs.

~~~powershell
.\Studio.cmd -Mode List -Project "C:\robots\BioBuzz"
.\Studio.cmd -Mode Test -Project "C:\robots\BioBuzz"
.\Studio.cmd -Mode Replay -Project "C:\robots\BioBuzz" -Replay .\examples\go.jsonl
.\Studio.cmd -Mode Replay -Project "C:\robots\BioBuzz" -Replay .\replay-20261226-120000.jsonl
~~~

Replace the last filename with the file exported by **导出回放**. The app buffers the current run in memory up to 64 MiB. It disables export on overflow. A recording contains the inputs, the SDK version, step size, loaded hardware profile, motor and sensor snapshots, and program telemetry. Keep the corresponding TeamCode revision separately. Playback compiles the local project and checks each recorded response, reporting the first different tick and fields. A mismatch fails the command. [The short go example](../examples/go.jsonl) contains inputs alone and prints fresh results.

**Serve** uses UTF-8 JSON Lines over standard input and output. Each line receives one reply. TeamCode console output goes to standard error. There is no network listener. A minimal session looks like this.

~~~jsonl
{"cmd":"list"}
{"cmd":"init","className":"org.firstinspires.ftc.teamcode.teleop.ShovelCheck"}
{"cmd":"start"}
{"cmd":"step","gamepad1":{"a":true}}
{"cmd":"step","gamepad2":{"x":true}}
{"cmd":"stop"}
~~~

Start and step accept two complete gamepad samples. Unspecified controls return to neutral. Stick axes range from −1 to 1 and triggers from 0 to 1. For iterative programs INIT steps execute init_loop and RUNNING steps execute loop. For LinearOpMode the SDK worker starts in INIT. Keep sending steps during INIT and RUNNING to deliver gamepad samples, advance simulation time and collect asynchronous results. Each step advances the previous motor commands by 20 ms, then updates the SDK clock, copies the inputs and calls the program. Pausing sends no steps. An ERROR invalidates the current run. Initialize again after correcting the cause.

## Compatibility and evidence

See the [M1.6 test report](M1_6_VALIDATION.md), [SDK support matrix](SDK_COMPATIBILITY.md), [hardware inventory](BIOBUZZ_HARDWARE_INVENTORY.md) and [known limits](UNSUPPORTED_FEATURES.md). These describe the tested Java programs, supported SDK surface and timing differences.

**Import and lifecycle.** [TeamProject](../runtime/src/studio/TeamProject.java) parses public Java source declarations and compiles only the selected dependency tree in memory. Discovery does not prove that every dependency is available. A new TeamCode class loader and hardware registry are created on each initialization. The SDK and TeamCode archives are unchanged. The platform overlay redirects desktop clock, thread pool, log, Hub detection and matrix initialization calls. LinearOpMode uses the SDK executor lifecycle. Wall-clock sleeps and third-party threads can diverge from simulated time.

**Configuration.** Select a hardware profile with **-Config**. The default [biobuzz.json](../config/biobuzz.json) has eight motors, seven servos, an IMU and Pinpoint. Each device has a generated type/name ID unless an explicit ID is supplied in connections. The optional hubs array declares logical Hub names. A connections entry uses the device name as its key and can specify id, hub and port. A port requires a declared hub. Duplicate names, IDs and same-kind ports on the same Hub are rejected. The [registry test](../runtime/test/studio/hardware/RegistryTest.java) includes a complete two-Hub fixture. Reinitialize to load edits. The input profile stays separate.

**Motion and measurements.** The optional drive section specifies four wheel names, shaft signs, forward and lateral velocity scales in inches per second and optional gradeX/gradeY gradients. Position is integrated from simulated shaft travel. The pose field reports local world coordinates in mm and radians. The independent Pinpoint device reports mm and degrees in its own resettable frame. The SDK driver caches data until update. The diagnostics object carries a publication sequence, simulation timestamp, controller and thread state, device reports and unsupported-operation count. A nonzero sequence with unchanged text may mean the user program published the same values again.
