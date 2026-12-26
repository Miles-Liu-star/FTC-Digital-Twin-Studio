# BioBuzz 硬件清单与配置依据

核对工程为 `1BIOBUZZ_25787-master`。下文 Java 文件均以该工程的 `TeamCode/src/main/java/org/firstinspires/ftc/teamcode/` 为根目录，子系统类位于 `subsystems/`。依据包括各构造器的硬件查询、`RobotConstants.java`、`pedro/Constants.java`、工程根目录的 `build.dependencies.gradle` 和本地 Gradle 缓存中的 `revhub-3.0.2-sources.jar`。归档、SDK 示例和调参向导中供用户填写的名称未计入比赛配置。

Studio 使用独立的 [biobuzz.json](../config/biobuzz.json)。按名称去重后共有 **17 个设备，含 8 台电机、7 个位置舵机、1 个 IMU、1 个 Pinpoint**。旧配置注册 16 个设备，缺少 `odo`。下面的注册列说明映射关系。是否已执行具体初始化、传感器是否就绪，取决于本次加载的 OpMode 和运行阶段。

## 设备与初始化

表中方向为 TeamCode 调用 SDK 设置的逻辑方向。底盘电机按 `DriveSubsystem` 的手动初始化列出，Pedro 自动程序的差异见下节。所有位置舵机在子系统构造时只获取引用，未调用 `setDirection`。表内的初始位置是 `Robot.start()` 引发的指令，不能据此假定通电时的真实角度。

| HardwareMap 名称 | 用途及查询位置 | SDK 类型 | 初始化和反馈 | 旧版 → M1.6 |
|---|---|---|---|---|
| `lf` | 左前轮，DriveSubsystem:21 | DcMotorEx | REVERSE，RUN_WITHOUT_ENCODER，BRAKE | VirtualMotor → VirtualMotor |
| `lb` | 左后轮，DriveSubsystem:22 | DcMotorEx | FORWARD，RUN_WITHOUT_ENCODER，BRAKE | VirtualMotor → VirtualMotor |
| `rf` | 右前轮，DriveSubsystem:23 | DcMotorEx | REVERSE，RUN_WITHOUT_ENCODER，BRAKE | VirtualMotor → VirtualMotor |
| `rb` | 右后轮，DriveSubsystem:24 | DcMotorEx | FORWARD，RUN_WITHOUT_ENCODER，BRAKE | VirtualMotor → VirtualMotor |
| `bigshooter1` | 大球飞轮 1，BigShooterSubsystem:23 | DcMotorEx | FORWARD，RUN_WITHOUT_ENCODER，FLOAT，写入负功率 | VirtualMotor → VirtualMotor |
| `bigshooter2` | 大球飞轮 2，BigShooterSubsystem:24 | DcMotorEx | REVERSE，RUN_WITHOUT_ENCODER，FLOAT，写入正功率，读取 getVelocity 计算大球 RPM | VirtualMotor → VirtualMotor |
| `smallshooter` | 小球飞轮，SmallShooterSubsystem:21 | DcMotorEx | FORWARD，RUN_USING_ENCODER，FLOAT，setVelocity 与 getVelocity 使用 ticks/s | VirtualMotor → VirtualMotor |
| `intake` | 吸球、反转和供弹，IntakeSubsystem:30 | DcMotorEx | REVERSE，RUN_WITHOUT_ENCODER，BRAKE，setPower | VirtualMotor → VirtualMotor |
| `bts1` | 大云台 1，GimbalSubsystem:54 | Servo | START 回到 0.5，随后写入 bigPos | VirtualServo → VirtualServo |
| `bts2` | 大云台 2，GimbalSubsystem:55 | Servo | START 回到 0.5，跟随同一 bigPos | VirtualServo → VirtualServo |
| `sts` | 小云台，GimbalSubsystem:56 | Servo | START 回到 0.5，随后写入 smallPos | VirtualServo → VirtualServo |
| `cz1` | 铲子 1，ShovelSubsystem:19 | Servo | 收起 0.36，打开 0.76 | VirtualServo → VirtualServo |
| `cz2` | 铲子 2，ShovelSubsystem:20 | Servo | 通常写入 1 − pos，收起 0.64，打开 0.24，可独立调试 | VirtualServo → VirtualServo |
| `bigblocker` | 大球挡板，IntakeSubsystem:35 | Servo | 关闭 0.78，打开 0.59 | VirtualServo → VirtualServo |
| `smallblocker` | 小球挡板，IntakeSubsystem:36 | Servo | 关闭 0.64，打开 0.45 | VirtualServo → VirtualServo |
| `imu` | 底盘航向，DriveSubsystem:38 | IMU | RevHubOrientationOnRobot 的 Logo 朝 RIGHT、USB 朝 UP，初始化和 START 时 resetYaw，读弧度 | StationaryImu → VirtualImu |
| `odo` | 定位，PinpointSubsystem:30 与 Pedro PinpointLocalizer | GoBildaPinpointDriver | 写入偏移，两轴均 REVERSED，按调用方配置或重定位 | 未注册 → VirtualPinpoint |

吸球和供弹共用 `intake` 电机以及两只挡板。现用 TeamCode 中没有独立的中转电机或 `CRServo` 查询。没有为需求中的示例名 `LeftFront`、`shooter0`、`Intake` 等添加别名。调试程序 `teleop/ShovelCheck.java:16` 单独查询 `cz2`，不能用该程序判断其他舵机是否已执行 START 指令。

## 手动与自动的设备路径

- `teleop/go.java:56,71` 先创建 `Robot` 的七个子系统，再调用 `Robot.start()`。构造阶段按名称查询所有 17 个设备。`PinpointSubsystem` 捕获查询或配置异常并将引用置空，所以只看到程序界面的“未找到”无法区分缺设备、类型错误和初始化失败。诊断时需同时查看 Studio 的设备状态、配置路径和错误原因。
- `AutoCreep`、`AutoPath`、`AutoPath2`、`AutoPath3` 均通过 `pedro/Constants.create` 组合 PinpointLocalizer、Mecanum 与 Foresight。自动定位使用 `odo`，不要求初始化 `imu`。`AutoCreep` 只需该定位器和四台底盘电机。三个 AutoPath 程序还构造飞轮、吸球、铲子和云台子系统。例如 `AutoPath2.java:88–104` 先设置起点、更新定位并发布就绪遥测，再进入 waitForStart。
- 两条底盘路径共享 `RobotConstants` 中的四个方向开关。Pedro revhub 3.0.2 的 `Mecanum` 构造器设置 FLOAT，自动驱动时也使用 FLOAT。手动驱动或停车时可根据 `manualBrakeMode` 切换为 BRAKE。`CachedMotor` 写入方向、零功率行为和功率。此路径无需 `VoltageSensor`、`getMotorType()` 或 `LynxModule`。独立的 `Mecanum.currentAmps()` 才会读取电流，当前四个自动入口未要求电流反馈。

## Pinpoint 驱动和单位

工程使用 `org.firstinspires.ftc:Hardware:12.0.0` 中的 `com.qualcomm.hardware.gobilda.GoBildaPinpointDriver`。虚拟实现继承该类，允许按原类型查询。SDK 库版本无法证明实体设备的固件版本。

1. `RobotConstants.java` 指定 `PINPOINT_NAME = "odo"`，X、Y 偏移分别为 −84.0 mm 和 −160.875 mm，两轴编码器均反向。`PinpointSubsystem` 直接以毫米传递偏移，初始化时不重置坐标、不指定分辨率。每轮先调用 update，再判断 getDeviceStatus。只有 READY 时才读取 getPosition 的英寸坐标和 getHeading 的度数。
2. 手动程序以 setHeading 重设航向，或以 setPosition 写入 Pose2D。resetPose 实际使用 `RESET_X_IN = 7.46`、`RESET_Y_IN = 15.35 / 2` 和 `RESET_HEADING_DEG = 0`，与该类头部旧注释中的坐标不同。原程序希望沿用设备当前位姿，Studio 每次新建虚拟硬件时不能假定上一次自动程序的定位数据仍在。
3. `pedro/Constants.java:41–53` 将偏移除以 25.4 后使用英寸，指定 `goBILDA_4_BAR_POD`。Pedro 默认调用 recalibrateIMU 并等待约 500 ms，随后更新读数。setPose 通过 setPosition 写入英寸和弧度。update 读取 getPosX/Y、getVelX/Y、getHeading 和 getHeadingVelocity，单位分别为英寸、英寸每秒、弧度和弧度每秒。定位器写入的坐标属于测量参考系，不能将机器人在场地中的真值随之移动。

## 参数可信范围

- 飞轮换算由 `RobotConstants.TICKS_PER_REV = 28.0` 与大小飞轮子系统的 RPM 公式支持。没有将该值套用到底盘或吸球电机。舵机位置取自 `RobotConstants`、`GimbalSubsystem.startPosition` 和 `ShovelSubsystem` 的配对写入逻辑。
- 平移速度参考 `pedro/Constants.java` 中 Foresight 的 `maxAchievableForwardVelocity` 和 `maxAchievableStrafeVelocity`，分别约为 81.105 和 64.765 英寸每秒。来源是该工程控制器的配置，尚无本次实车复测。测试台中的 2800 ticks/s 及响应、制动、滑行时间常数 0.10、0.025、0.40 秒沿用 Studio 合成模型。
- 工程内未找到与这 17 个名称匹配的 Robot Controller 活动接线 XML。具体 Hub 归属、端口、序列号、I²C 总线、实体 IMU 芯片型号均待实车配置确认。虚拟注册 ID 只标识软件实例。RegistryTest 的双 Hub 和端口号只用于合成测试。
- 轮径、轮距、减速比、底盘与吸球电机每转计数、各电机动态响应和实车定位误差均缺乏本次可核实的标定。配置中的测试台速度上限、响应常数及仿真运动尺度仅用于软件回归。TeamCode 中的控制器调参值和舵机指令不能替代这些机械测量。
