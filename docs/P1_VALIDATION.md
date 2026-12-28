# FTC Digital Twin Studio V2 P1 验收记录

在 Windows 本机使用 FTC SDK 12.0.0、Pedro core/revhub 3.0.2 和项目现有 WPF 构建脚本验证。[操作说明与设备能力表](runtime.md#v2-p1-传感器)列出了信号来源、单位、模型范围和 XML 边界。

## 复测入口

在 Studio 根目录执行以下命令。测试使用临时配置库，不替换当前配置。

```powershell
.\Studio.cmd -Mode Build
.\Studio.cmd -Mode Test
.\Studio.cmd -Project runtime\fixtures\configure -Config .build\desktop-check\p1.json
```

第三条启动由桌面测试生成的独立样机，选择 **Sensor probe** 后初始化并启动。返回监控，将 pot 从 0.75 V 调到 2.5 V，或取消 limit 的「跟随场景」并按下开关。Java 应点亮 light，STOP 后熄灭。该配置的 Pinpoint 名为 tracking、IMU 名为 heading，专用于验证改名。原始 BioBuzz 使用 odo 和 imu。

## 验收项目

| 项目 | 操作与结果 | 可复查的测试 |
|---|---|---|
| Digital | 在 WPF 创建、改名、移除设备并阻止数字端口冲突。SDK 读取触碰与高低电平、切换模式、驱动输出和 LED。撤销手动输入后恢复场景。 | SensorEditorTest、SensorTest、SensorProbe |
| Analog | 拒绝 3.31 V，验证 0、1.25、2.5、3.3 V 等输入与场景距离联动。类型错误和缺失名称走统一诊断。 | SensorEditorTest、SensorTest |
| IMU | 验证自动创建、P0 保护、改名、型号切换、安装轴冲突、正确及不匹配的安装变换、坡度投影、角速度、取样时间、航向复位。 | MotionTest、SensorTest、SensorEditorTest |
| Pinpoint | P1 接口可用，Control Hub P0 被拒绝。检验编码器极性、分辨率、偏移、位姿与速度、SDK 缓存、校准、重置及坏读状态。 | PinpointTest、MotionTest、SensorTest |
| I2C | 不同地址共用同一 Bus。重复地址在同一 Hub 同一 Bus 上被拒绝，不同 Hub 可复用。三种 REV 设备按真实驱动查询，Adafruit 不提供测距，HuskyLens 不进入 HardwareMap。 | SensorTest、SensorProbe |
| 场景 | 共用底盘轴运动积分。默认场景初始目标 60 mm，靠近时电压和红色强度增加，进入目标后触发 Touch，离开视线后测距越界。 | SensorTest.motion |
| 保存与重启 | 子进程保存并应用 2 个 Hub 和 10 个设备。关闭后由独立桌面实例按活动配置重建，核对名称、Hub、端口、地址和 Java 反馈。 | ConfigureTest、SensorEditorTest |
| XML | WPF 导出并重新导入，保留标签、设备、端口及总线，验证旧版无 bus 回退。拒绝未知标签、额外属性、重名及保留接口冲突。用 FTC SDK 注解和原版 DeviceConfiguration、LynxI2cDeviceConfiguration 的属性读取方法核对桌面导出。 | SensorEditorTest、XmlTest |
| 原始程序 | go 与 AutoPath2 在补齐虚拟接线并增加 9 个传感器的配置上运行，验证移动、编码器、Pinpoint 和 Pedro 遥测变化。原配置另测 ShovelCheck、AutoCreep、AutoPath、AutoPath3。源目录 40 个文件运行前后哈希一致。 | RuntimeTest |
| 回归 | 驾驶站、键盘和 SDL 虚拟手柄、SDK Gamepad、迭代式与 LinearOpMode 生命周期、Telemetry、STOP、配置切换、传感器输入回放及 WPF 回放。 | studio.ps1 的 Test 模式 |

原始 TeamCode 没有直接查询本次新增的数字、模拟与颜色设备。对应 SDK 调用在独立 FTC OpMode 中验证，原项目只读。自动程序验证到准备、启动、指定运动采样及停止，未对整条路线的时间和落点作实车判断。

## 新增文件

| 文件 | 用途 |
|---|---|
| desktop/SensorProfile.cs、desktop/ConfigureSensors.cs | 类型目录、默认值、P0 迁移、校验、编辑面板、场景输入及 XML 按钮 |
| desktop/FtcXml.cs、desktop/SensorView.cs | FTC 接线文件读写、监控俯视图 |
| runtime/src/studio/hardware/SensorSpec.java、Scene.java | 设备参数、信号接口、目标与射线交点 |
| runtime/src/studio/hardware/VirtualIO.java、OpticalSensor.java | SDK 数字和模拟设备、光学驱动适配 |
| runtime/fixtures/configure/src/main/java/fixture/SensorProbe.java | 仅使用 FTC SDK 的测试 OpMode |
| runtime/test/studio/SensorTest.java、XmlTest.java、desktop/test/SensorEditorTest.cs | Java 信号、XML 与桌面交互验收 |
| docs/P1_VALIDATION.md | 本记录 |

## 修改文件

| 文件 | 用途 |
|---|---|
| desktop/ConfigureRobot.cs、ConfigureRobot.xaml、RobotProfile.cs | 沿用原草稿和端口表，增加分类、设备与验证 |
| desktop/Dashboard.cs、Main.xaml、RuntimeClient.cs、Studio.cs、SystemDiagnostics.cs | 显示实时信号，传递输入帧，显示总线与诊断 |
| runtime/src/studio/hardware/Registry.java、VirtualHardware.java | 同一 SDK HardwareMap 中的端口验证、初始化、场景采样和生命周期 |
| runtime/src/studio/hardware/VirtualImu.java、VirtualPinpoint.java | 安装变换、设备型号、分辨率和连接信息 |
| runtime/src/studio/Session.java | 接收输入、发布静态几何、构建替换映射 |
| tools/SdkAdapter.java、runtime/src/studio/DesktopPlatform.java | 让 SDK XML 类型枚举在没有 Android Application 的桌面环境加载，保留原版属性读取逻辑 |
| desktop/build.ps1、studio.ps1、desktop/test/ConfigureTest.cs | 接入新增验证和桌面进程重启测试 |
| runtime/test/studio/ConfigureRobotTest.java、RuntimeTest.java、hardware/PinpointTest.java | 内置 IMU 计数、原项目 P1 联动和 Pod 测试 |
| docs/runtime.md、SDK_COMPATIBILITY.md、UNSUPPORTED_FEATURES.md | 操作步骤、设备分级与限制 |

未改动原机器人源码、现有比赛参数、Pedro 版本、P0 执行器核心、手柄映射或用户已保存的机器人配置。

## 范围限制

- 没有连接实体 Hub。XML 交叉验证覆盖设备标签与属性，不等同于 Android Robot Controller 整机导入。桌面只接受含 Control Hub 的支持范围内的拓扑。SDK 文件不承载 Studio 的虚拟场景及安装标定。
- 按 P1 要求禁止外接设备使用 Control Hub Port 0。[FIRST 对真实硬件的说明](https://ftc-docs.firstinspires.org/en/latest/tech_tips/tech-tips/tech-tip-hub-tips.html)表明该外接口实际与内置 IMU 共享总线。
- IMU 走 Universal IMU 接口，两种芯片共用运动学模型。平面运动无跳跃或翻滚。Pinpoint 模拟 V2，未实现 V3 CRC、可变读包或三维扩展。
- 触碰是点与圆形目标的接触判断，光学为简化射线和强度模型。没有实体碰撞响应、光照校准、原始 I2C 总线时序及通用寄存器模拟。虚拟端口、Pod 初值和现场物体均不能当作实车测量。
