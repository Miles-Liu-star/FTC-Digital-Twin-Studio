# Windows runtime guide

## 快速上手

在 Studio 目录双击 **Studio.cmd**。本机默认选择 25787 BioBuzz，找不到对应目录时会打开随附的单电机示例。也可点 **切换项目** 选择含有 TeamCode 的工程根目录。只运行可信代码，导入的 Java 程序拥有当前用户的本机权限。

1. 选择 **go**，点 **初始化**。舵机显示横线表示尚未收到位置指令。此时点 **单步** 会执行一次 init_loop。
2. 点 **启动**，按住 **W** 观察四轮功率和编码器，按住 **R** 观察吸球，按 **Z** 切换铲子。点击界面上的手柄按键也可以操作。
3. 点 **暂停** 后，按住按键并点 **单步**，每步推进 20 毫秒。编码器反映上一个时间段内的运动，当前功率作用于下一个时间段。
4. 点 **停止** 后可 **导出回放**。重新初始化、切换工程或重新加载前请先保存。下一次初始化会重新编译选中的源码。
5. 也可以选择 **ShovelCheck - cz2**。启动后按 **Z** 切换 0.30 和 0.65，二号手柄的 **3 / 4 / 2** 分别对应 0.50、0.65 和 0.30。

这里的电机响应采用合成测试参数，IMU 静止，Pinpoint 未接入。请勿据此调整实车 PID、判断自瞄精度或预测比赛路线。

## Setup

Use 64-bit Windows with Windows PowerShell 5.1, .NET Framework 4.8 including WPF and its C# compiler, a full JDK 17+ and Android SDK Platform 34 or newer. This build was tested with Android Studio's JBR 25 and Platform 34. No Android emulator, ADB, robot hardware or .NET SDK is required.

The launcher checks JAVA_HOME, Android Studio's bundled JDK and javac on PATH. It looks for Android platforms via ANDROID_HOME, ANDROID_SDK_ROOT, the selected project's local.properties and common install paths. Set **FTC_PROJECT** or pass **-Project** to override the default sibling checkout under java/FTC/25787-guangzhou1. The fallback example is in [examples/bench](../examples/bench).

~~~powershell
.\Studio.cmd -Project "C:\robots\BioBuzz"
.\Studio.cmd -Project .\examples\bench
.\Studio.cmd -Mode Build -Jdk "C:\Program Files\Android\Android Studio\jbr" -AndroidSdk "C:\Android\Sdk"
~~~

Builds use local Gradle artifacts by default. If packages are missing, **.\Studio.cmd -Mode Build -Fetch** opts into fetching only the missing, pinned artifacts from Maven Central. Studio checks SHA-256 before use. Close the desktop app before a forced rebuild of its executable. All build outputs live under **.build/**. Launch through Studio.cmd so the process receives the Java executable, classpath, project and profile.

| Local dependency | Purpose |
| --- | --- |
| RobotCore and Hardware 12.0.0 | Official FTC interfaces, hardware map, gamepads, base classes, navigation and telemetry |
| Android platform android.jar | Type definitions for loading the SDK on a JVM |
| ASM 9.8 | Build the local SDK overlay |
| Gson 2.11.0 | Profile validation and JSON messages |

## Controls

| Virtual input | Gamepad 1 | Gamepad 2 |
| --- | --- | --- |
| Left stick and turn | W A S D and Q E, left Shift scales to 40% | — |
| A B X Y | Z X C V | 1 2 3 4 |
| LT RT | F R | I O |
| LB RB | G T | K L |
| Back, Guide, Start | U J H | — |
| D-pad | — | Arrow keys |

These are keyboard and mouse controls. Use JSON inputs for continuous analog values. The gamepad Start key is separate from the Studio lifecycle control. The dashboard samples the simulation at a lower rate than the control loop. A slow PC can advance slower than wall time.

## Reproduce a run

Run the commands from the Studio directory in PowerShell. Substitute the reference robot's root or set FTC_PROJECT. For the bundled bench, use **-Project .\examples\bench** with Test. It explicitly skips the two BioBuzz tests.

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

Start and step accept two complete gamepad samples. Unspecified controls return to neutral. Stick axes range from −1 to 1 and triggers from 0 to 1. Steps in INIT execute init_loop. Steps in RUNNING execute loop. Each step advances the previous motor commands by 20 ms, then updates the SDK clock, copies the inputs and calls the program. Pausing sends no steps. An ERROR invalidates the current run. Initialize again after correcting the cause.

## Compatibility and evidence

| Program or interface | Verified behavior and limits |
| --- | --- |
| Team 25787 go | Original Robot and seven subsystems initialize. Tests check wheel mixing, intake priority, flywheel feedback, servo commands, shooter disable and shutdown. The program uses its own missing-Pinpoint branch. |
| Team 25787 ShovelCheck | No initial servo write. A toggles on a rising edge. Gamepad 2 X, B and Y override the target. Telemetry appears without an explicit update. |
| Bundled EncoderBench | Iterative Autonomous using the SDK timer, init_loop, forward, reverse, coast and requestOpModeStop after 250 running ticks. |
| AutoCreep, AutoPath, AutoPath2, AutoPath3 | Discovered and marked unavailable. These require LinearOpMode and Pedro Pathing. No autonomous path on the competition robot has been validated. |
| Desktop | Offscreen WPF test loads the project, initializes, starts, pauses, single-steps, renders, stops and exports. Test also replays the saved frames through the Java process. |

**Import.** [TeamProject](../runtime/src/studio/TeamProject.java) parses public top-level Java declarations in TeamCode/src/main/java or a module's src/main/java. It skips disabled and abstract modes. The list flags direct LinearOpMode subclasses. Other entries are candidates until compilation and initialization succeed. Each init compiles the chosen source and referenced Java sources into memory with annotation processing off. No project Gradle tasks run. The BioBuzz regression compares SHA-256 for every TeamCode/src file before and after the tests. The separate JVM isolates failures but does not sandbox user code.

**SDK boundary.** [SdkAdapter](../tools/SdkAdapter.java) redirects four specific SDK classes' calls in a local build overlay. OpMode and ElapsedTime use the simulation clock. HardwareMap skips the Android Control Hub check. OpenGLMatrix uses a desktop identity matrix initializer. The original archives and TeamCode files stay intact. [DesktopServices](../runtime/src/com/qualcomm/robotcore/eventloop/opmode/DesktopServices.java) binds SDK telemetry and stop requests. Studio calls the iterative lifecycle directly, enables immediate telemetry and clears the SDK blackboard on init. Android app services, Driver Station networking, controller effects, generated registries, Kotlin and third-party SDK plugins are outside this build.

**Hardware.** [biobuzz.json](../config/biobuzz.json) names eight motors, seven servos and a stationary IMU. The three shooter motors use 28 ticks per revolution from RobotConstants. Drive and intake ticks per revolution remain unset. Each motor approaches a bounded target speed with a first-order response and integrates position over each step. The test speed ceiling and response, brake and coast constants are synthetic. A profile can be selected with **-Config**. Encoder data follows SDK direction, while shaftEncoder and shaftVelocity retain shaft sign. RUN_TO_POSITION and setVelocity are simplified. Servo positions represent commands. There is no measured servo travel, current sensing, hardware PIDF, port metadata, CRServo, Pinpoint, chassis motion, collision, CAD or field simulation.

**Timing.** Only the adapted SDK clocks advance with steps. System time, threads, sleep, files and external randomness can break replay determinism. Avoid loops that wait for an SDK timer inside a callback. The desktop can stop an unresponsive child after 1.2 seconds. The Java command watchdog exits after 20 seconds without a completed command. A forced termination cannot guarantee a user stop callback.
