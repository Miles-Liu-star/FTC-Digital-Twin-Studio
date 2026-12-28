# FTC SDK 12.0.0 兼容性 · V2 P2

以当前安装的 RobotCore、Hardware 12.0.0 归档及其源码、字节码为行为依据。每一行的范围限制在所列方法和测试条件。FULLY_SUPPORTED 表示该行语义已实现并通过测试，PARTIALLY_SUPPORTED 表示有边界，NOT_SUPPORTED 表示当前无法提供，NOT_APPLICABLE 表示桌面进程没有对应实体。不能据此推断完整 Android Robot Controller 或 Driver Station 等价性。

代码路径以 [runtime/src/studio](../runtime/src/studio) 为基准。硬件类在 [hardware](../runtime/src/studio/hardware)，服务绑定见 [DesktopServices](../runtime/src/com/qualcomm/robotcore/eventloop/opmode/DesktopServices.java)，平台适配见 [SdkAdapter](../tools/SdkAdapter.java)。测试名对应 [Java 测试](../runtime/test/studio) 和 [WPF Smoke](../desktop/test/Smoke.cs)。

## 生命周期和输入

| SDK 类与方法 | 官方行为 | 实现位置 | 等级 | 缺口和对 TeamCode 的影响 | 验证 |
|---|---|---|---|---|---|
| TeleOp、Autonomous、Utility、Disabled | 识别启用入口与冲突 | TeamProject.refresh / inspect / load | PARTIALLY_SUPPORTED | 检查编译后的 SDK 注解、类型、公开构造器与名称，支持公开静态成员类。未运行手动注册、Kotlin 或注解处理器 | P2Audit、RuntimeTest |
| OpMode.init、init_loop、start、loop、stop | 按阶段调用用户回调 | Session.execute / callback | PARTIALLY_SUPPORTED | 桌面 INIT 和 RUNNING 自动采样，可手动步进。仿真步长 20 ms，非 Android 线程调度 | P2Audit、RuntimeTest、Smoke |
| OpMode.requestOpModeStop | 请求 RC 结束当前实例 | DesktopServices、Session | PARTIALLY_SUPPORTED | 在回调或下一个命令边界处理，失去响应时由父进程隔离 | RuntimeTest、LinearTest |
| LinearOpMode.runOpMode | SDK 执行器调用用户方法并传播失败 | SDK OpModeInternal.internalInit、DesktopPlatform.Worker、DesktopServices | PARTIALLY_SUPPORTED | 使用 JVM 线程池实现平台调用。异常于下一条命令上报。不能暂停、单步或确定性回放 | LinearTest、RuntimeTest.auto、Smoke |
| LinearOpMode.waitForStart | 等待启动通知，STOP 中断等待 | SDK 原方法、DesktopServices.start / stopLinear | FULLY_SUPPORTED | 已验证 INIT 多轮、正常启动和提前停止 | LinearTest |
| LinearOpMode.opModeIsActive、opModeInInit、isStopRequested | 从启动、停止和中断状态判断阶段 | SDK 原方法、Session.close | FULLY_SUPPORTED | 正常返回和用户错误均结束该次会话 | LinearTest |
| LinearOpMode.sleep、idle | JVM 可中断睡眠、让出执行机会 | SDK sleep、SdkAdapter、DesktopPlatform.yield | PARTIALLY_SUPPORTED | sleep 使用真实时间。桌面将 idle 内的 yield 替换为可中断的短暂等待，目标 1 ms。opModeIsActive 也会调用 idle | P2Audit、LinearTest、AutoCreep |
| OpMode.getRuntime、resetRuntime、ElapsedTime | 计量自复位后经过的时间 | DesktopPlatform.nanoTime、SdkAdapter | PARTIALLY_SUPPORTED | 使用步进时钟。Java 系统时钟、Pedro 内部计时和 sleep 仍跟随墙钟，负载可改变执行轨迹 | RuntimeTest、MotionTest |
| Gamepad.copy、按键、摇杆、扳机及边沿 | 两路输入采样、别名与边沿检测 | Gamepads、Session、DesktopServices.iterate | PARTIALLY_SUPPORTED | 已测两路 SDK 数据及 SDL 虚拟设备，未测所有实体手柄、不模拟手柄反馈和网络 | GamepadTest、InputTest、LinearTest |

## 注册、反馈和传感器

| SDK 类与方法 | 官方行为 | 实现位置 | 等级 | 缺口和对 TeamCode 的影响 | 验证 |
|---|---|---|---|---|---|
| HardwareMap.get(Class,String)、tryGet、getAll | 按类型和名称取已有对象，tryGet 未命中返回 null，I²C 按需初始化 | Registry、SDK HardwareMap | FULLY_SUPPORTED | 对已配置的驱动及上述查询验证，严格 get 未命中附库存和配置 | RegistryTest、BioBuzzTest、PinpointTest |
| HardwareMap.dcMotor.get、servo.get | 按名称返回相同设备 | Registry.diagnosticMapping | FULLY_SUPPORTED | 与 typed get 共享实例 | RegistryTest |
| HardwareMap.appContext、序列号查找、LynxModule | Android 上下文、实体 Hub 服务 | Registry、VirtualHardware | NOT_SUPPORTED | Hub 为逻辑接线归属，无 Android context、可操控的 Lynx 板或批量缓存 | RegistryTest 仅测逻辑接线 |
| DcMotor.setPower/getPower、setDirection/getDirection | 截幅并读取逻辑功率，方向作用于轴及反馈 | VirtualMotor | PARTIALLY_SUPPORTED | 功率为命令，未模拟电压、负载与硬件饱和曲线 | HardwareTest、RuntimeTest |
| DcMotorEx.setVelocity/getVelocity、DcMotor.getCurrentPosition | 设置目标速度，报告实际速度与编码器 | VirtualMotor.advance | PARTIALLY_SUPPORTED | 一阶响应与积分，非硬件 PIDF。角速度重载需每转计数，未标定电机明确报错 | HardwareTest、MotionTest |
| DcMotor.setMode、setTargetPosition、isBusy、setZeroPowerBehavior | 重置、位置目标、忙状态及零功率制动或滑行 | VirtualMotor | PARTIALLY_SUPPORTED | 模拟目标容差、过冲截断和不同衰减，未还原 Hub 控制周期 | HardwareTest、MotionTest |
| DcMotorEx.getCurrent、PID/PIDF 系列、getMotorType | 电流、闭环控制系数和电机资料 | VirtualMotor.unsupported | NOT_SUPPORTED | 调用时明确报错，不能用来调 PID 或测电流 | 代码检查，未测试所有重载 |
| Servo.setPosition/getPosition、setDirection、scaleRange | 发送位置命令、方向及范围换算 | VirtualServo | PARTIALLY_SUPPORTED | 首次写入前无指令，快照为 null，不提供机械到位反馈 | HardwareTest、RuntimeTest.shovel |
| DcMotor、Servo.getPortNumber | 返回接线端口 | VirtualDevice.portNumber | PARTIALLY_SUPPORTED | 仅返回配置中已知端口，BioBuzz 未提供实车端口 | RegistryTest、HardwareTest |
| DigitalChannel、LED、AnalogInput | 读写电平、灯光、读取电压 | VirtualIO 和 SDK 设备类 | FULLY_SUPPORTED | 指逻辑信号，不含电气特性 | SensorTest、SensorEditorTest |
| TouchSensor、RevTouchSensor | isPressed、getValue | VirtualIO、Scene | PARTIALLY_SUPPORTED | 探头点接触或手动输入 | SensorTest |
| ColorSensor、ColorRangeSensor、DistanceSensor、NormalizedColorSensor | 强度、归一化颜色和测距 | OpticalSensor 与 SDK 驱动子类 | PARTIALLY_SUPPORTED | 依设备提供接口，量程见 [P1 说明](runtime.md#v2-p1-传感器)。无原始寄存器模拟 | SensorTest、SensorProbe |
| IMU.initialize、resetYaw、getRobotYawPitchRollAngles、getRobotOrientation、getRobotOrientationAsQuaternion、getRobotAngularVelocity | 机器人坐标姿态、航向复位和角速度 | PlanarDrive、VirtualImu | PARTIALLY_SUPPORTED | 可配置安装朝向与 Java 声明，默认跟随 Java。平地俯仰及横滚为零，可配置平面坡度。转速为归一化模型 | MotionTest、RuntimeTest.probe |
| GoBildaPinpointDriver.initialize、setOffsets、setEncoderDirections、setEncoderResolution | 驱动与定位轮配置 | VirtualPinpoint 和 SDK 驱动 | PARTIALLY_SUPPORTED | 支持指定 Pod 分辨率和 V2 寄存器，硬件安装与软件写入的标定独立 | BioBuzzTest、PinpointTest |
| GoBildaPinpointDriver.update、getDeviceStatus、getPosition、getPosX/Y、getHeading、getVelX/Y、getHeadingVelocity | 批量采集、缓存、校验、单位换算 | SDK 驱动和 VirtualPinpoint.read / integrate | PARTIALLY_SUPPORTED | 双轮量化增量与独立积分，保留 SDK 坏读检测。无实体总线和传感器噪声 | PinpointTest、MotionTest、RuntimeTest.auto |
| GoBildaPinpointDriver.setPosition、setHeading、resetPosAndIMU、recalibrateIMU | 改测量参考系或进入校准 | VirtualPinpoint.write | PARTIALLY_SUPPORTED | 校准等待为 0.25 秒仿真时间，重新 INIT 新建设备，不继承上次定位 | PinpointTest、MotionTest |
| GoBildaPinpointDriver.setBulkReadScope、CRC、getPitch、getRoll、getQuaternion | 新固件扩展 | VirtualPinpoint.unsupported | NOT_SUPPORTED | 仅支持固定批量读，当前 BioBuzz 运行路径不需要上述扩展 | PinpointTest 负向检查 |
| Telemetry.addLine、addData、update | 组装并发布给 OpModeServices | SDK TelemetryImpl、DesktopServices.refreshUserTelemetry、Session.snapshot | PARTIALLY_SUPPORTED | 记录最新一次发布，迭代模式允许即时发送，Linear 保留 SDK 节流；桌面可能跳过中间帧，未测所有格式及动作 | RuntimeTest.probe、LinearTest、Smoke |
| Driver Station 配对及无线链路 | 向实体 RC 传输指令与消息 | 本机 Main.serve 与 RuntimeClient | NOT_APPLICABLE | 仅本地双向 JSON Lines，不连接实体 Driver Station | Smoke 只验证本地进程 |

另见[不支持项和排障](UNSUPPORTED_FEATURES.md)、[设备清单](BIOBUZZ_HARDWARE_INVENTORY.md)和[验收记录](M1_6_VALIDATION.md)。
