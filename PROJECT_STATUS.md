# FTC Digital Twin Studio

## 2026-12-31 · 移除 Joint System，核对 REV Hub 原始材质

**当前用法**　先激活机器人配置，在「当前机器人模型」选好模型。进入「硬件接线」，点击左侧已配置的电机或舵机端口，再点击右侧目标零件并保存。车轮在「模型编辑器 → 底盘结构」中直接选择。详见[模型与接线说明](docs/V3_BIOBUZZ.md#配置自己的模型)。

### 模型、接线与旧存档

- 移除了机械树、测试机构创建、Fixed / Revolute / Prismatic、关节属性、ID、轴线及限位、运动预览、硬件到关节的绑定，以及 Java 正向运动学和按关节更新碰撞体的路径。旧字段只用于识别和迁移文件。
- 保留模型库、可编辑默认机器人、零件增删与组合、父子层级、局部位置/旋转/缩放、CAD 导入、碰撞体拟合与编辑、保存、加载和选择。父节点传递空间变换。碰撞点使用完整层级变换，随整车参与原场地碰撞求解。
- `Wiring.cs`、`WiringPicking.cs`、`ActuatorBinding.cs` 和 Java `PartWiring` 使用端口对应的虚拟设备 ID 和零件 `NodeId`。选中网格直接命中该零件。测试连接读取真实虚拟设备输出。电机报告轴转角，Servo 报告归一化位置，CRServo 报告功率。普通零件不再随执行器做机械动画。显式车轮保留转动显示，`WheelDrive` 按轴行程、轮心和半径计算底盘运动。未改 TeamCode。
- `RobotModelStore.cs` 读取时按旧记录的子节点 ID 迁移，覆盖前备份并校验原件。安装偏移、非零初始位姿、矛盾或缺失的映射等不能安全转换时，保留原文件并提示核对。旧版带非空 `mechanism` 的 JSONL 无法等价回放，运行时会明确拒绝，需重新录制。
- 已在本机 `config/robots/default/models` 迁移两份实际存档。默认模型 8 个节点、7 个碰撞体，去掉 4 个固定关节。`Stage3_Test_Robot` 7 个节点、6 个碰撞体，去掉 5 个关节。已重载并逐字段比对两份原件的 Nodes、Collisions、ModelId、DisplayName、Selected，全部一致。原件分别在原目录的 `.bak` 文件中。旧 Servo 的设备 ID 在当前配置中对应 Control Hub 的 Servo 4（`cz2`），已指向 `Rotating Arm` 零件。原清单缺少绑定 ID 和确认过的 HardwareMap 名称，按旧规则保持停用，需在接线页重新确认。

### STEP 和渲染结果

下载目录内的两份 STEP 均与 `tools/HubCad.cjs` 固定的 SHA-256 一致。对照原文件的样式引用和 OCCT 的逐面输出，均未找到贴图、材料物性、透明度或橙黄色外壳涂装。

| 文件 | 源数据 | 实际处理 |
| --- | --- | --- |
| Control Hub · REV-31-1595.STEP | AP214，33 个实体，6,276 条样式中 6,242 条指向面。共 11 种面色。外壳主体为 `#404040` 和 `#595959`，黄色 `#DDDD0D` 只在一个小件的 19 个面上。文件头原名为 REV-31-1152.STEP | 旧脚本按网格序号覆盖源色。现按 `brep_faces` 的三角形范围在各实体内分色，线性 RGB 转为 WPF 所需的 sRGB，得到 65 批、55,226 个三角形。已恢复源面色，未添加橙黄涂装 |
| Expansion Hub · REV-31-1153.STEP | AP203，32 个实体，5,180 个面，零颜色和样式记录，OCCT 也没有返回零件色或面色 | 保留原有 7 色显示配色和原资源。重新转换后解压数据逐字节一致，共 50,156 个三角形。没有可恢复的原始涂装 |

桌面实际加载内嵌的 GZip 网格。两个模型转换前后所有三角形的坐标和绕序一致。转换脚本加 `--glb` 可同时输出有原始颜色的 Control Hub。已逐三角形核对 `.build/hub-check/REV-31-1595.glb` 的几何与颜色，再用 Studio CAD 导入器读回 65 个网格批次和 11 种不透明材质。

在 WPF 接线窗口渲染两款 Hub，检查 `.build/hub-1595-{0,1}.png` 和 `.build/hub-1153-{0,1}.png`，可见深灰外壳和不同颜色的接口，未见整体发黑、透明或材料错位。每款 26 个端口在初始视角和旋转、缩放后均通过投影拾取。测试调用鼠标拖动共用的相机方法、WPF 滚轮事件和实际拾取函数。未逐口用实体鼠标或实物丝印复核。

### 验收记录

- `studio.ps1 -Mode Build` 成功，根目录启动器 `-PrepareOnly` 返回 READY。日志为 `.build/part-hub-build.log` 和 `.build/part-hub-launcher.log`。
- 清理阶段回归 132 条 PASS，未启用外部工程。最终 `studio.ps1 -Mode Test` 使用广州原工程和现有配置，退出码 0，139 条 PASS、0 条 SKIP。覆盖 WPF 模型编辑、模型管理与重启、CAD、配置树和激活、XML、接线与独立测试、场地编辑、碰撞、麦克纳姆与差速、IMU、Pinpoint 和新录制回放。详见 `.build/part-pre.log` 和 `.build/part-hub-full.log`。
- 随后补充设备改名、同名替换、共享配置、设备/零件删除、旧方向和 537.7 每转计数、写入失败后运行状态保护。专项 `--wiring` 退出码 0，13 条 PASS，见 `.build/part-hub-wiring.log`。专项与完整回归有重叠。
- 原版广州 `go` 相同输入 10 步，未绑定时 X 为 0 mm，四轮绑定后 X 为 135.859406 mm，Y、航向为 0，四个编码器均为 162。缺一路时底盘保持静止。使用 48 mm 测试轮半径和 360 ticks/转，非实车标定。
- 部分隔离测试目录过长，场地缓存写入被跳过，日志显示从资源解码 13 个模块后渲染通过。未修改缓存逻辑。未验收实体设备、新安装包或其他显卡。

<details>
<summary>历史记录 · 以下为移除前的 Stage 3 开发与验收资料，旧操作入口和测试数据已失效</summary>

1. **模型编辑器** 保留几何、CAD、层级、机械关节、碰撞体、可编辑默认机器人。车轮、轮心、半径和底盘类型在「机械结构 → 底盘结构」。移除了设备选择和电机设置。第一阶段已构建并通过关节、层级、预览、保存和重开测试。完整回归还覆盖默认模型、CAD 和碰撞编辑。
2. **机器人配置** 设备设置沿用上级 Hub 和端口，保留类型、设备名和传感器专属设置。移除手工修改 Hub、端口、方向和每转计数的入口。第二阶段已构建，验证旧 REVERSE 和 537.7 经同一设备 ID 迁移两次仍保持一致。旧文件中的原参数保留，未迁移的连接或新建连接在匹配时读取，已保存的接线属性优先，包括显式留空。完整回归验证配置树、设备改名、激活、重启、XML 和 Java 注册。
3. **硬件接线窗口** 先激活配置，在「当前机器人模型」中选中模型，再点「硬件接线」。复用 RobotPreview 和 RobotScene。左侧按当前配置切换 Hub，右侧读取已选模型。第三阶段已构建，WPF 验证两套 CAD 网格、切换和独立相机。
4. **连接交互** 端口以 Hub ID、类别和通道号标识，零件使用场景网格拾取。已配置的电机、Servo 和 CRServo 可连接到启用的旋转关节。已有映射由投影线显示。第四阶段已构建，WPF 测试通过 Motor 0 的投影点和机械臂网格创建 LeftFront 连接。补测独立滚轮缩放、连线端点重投影和缩放后拾取通过。
5. **属性与保存** 选线显示侧栏，设备信息只读。电机可改安装方向和每转计数。可断开、取消选择、独立测试连接并保存。第五阶段已构建，测试覆盖无效数值拒绝、小数、留空、选线、取消、断开和重载。
6. **FTC Runtime** 复用 HardwareMap、VirtualMotor、Mechanism、WheelDrive 和原碰撞求解。方向作为机械安装符号，SDK setDirection 保持独立，镜像轮轴按底盘坐标换算。填写每转计数时按实际关节角度和限位约束反馈计数，编码器复位保留机械位置。第六阶段已构建，Java 测试覆盖 28 和 537.7、双向运动、限位、SDK 反向、复位和断开。镜像轮轴正反向直行也通过。
7. **持久化与回归** 每个模型沿用自己的清单和 Bindings，复用模型库锁、版本检查与原子写入。使用稳定设备 ID 引用配置，安装时重新解析名称和端口。另一个配置仍使用的设备不会被全局删除。编辑配置删掉最后一份设备引用后清理模型接线。遇到损坏的配置时保守推迟磁盘清理，安装时仍排除不匹配的连接。旧记录缺少确认信息时不按同名设备猜配。测试覆盖独立模型、跨 WPF 和 JVM 重启、同名替换、设备改名及设备、零件、关节删除。

### 验证与范围

- `studio.ps1 -Mode Test` 在设置广州工程 `FTC_STAGE3_PROJECT` 和现有 `BioBuzz_Config JSON 1.json` 为 `FTC_STAGE3_CONFIG` 后退出码为 0。日志 `.build/wiring-full.log` 有 164 条 PASS，无 SKIP。其后增加的双相机滚轮测试与结构测试单独通过，见 `.build/wiring-structure.log`。根目录启动器 `-PrepareOnly` 返回 READY，见 `.build/wiring-launcher.log`。接线窗口截图见 `.build/hardware-wiring.png`。
- 原始广州 `go` 同输入第 10 步，未接线时 X 为 0 mm，四轮接线后 X 为 135.859406 mm，四个编码器均为 162。缺一轮时只有其余三轮转动，底盘静止。这里使用测试轮半径 48 mm、360 ticks/转，不代表实车标定。原始 `ShovelCheck` 的 cz2 输出 0.65 和 0.30 对应测试关节 13.5° 和 −18°，碰撞探针同步变化。未修改 TeamCode 或用户保存的机器人。
- `tools/HubCad.cjs` 以毫米转换用户提供的 REV-31-1595.STEP（Control Hub，55,226 个三角面）和 REV-31-1153.STEP（Expansion Hub，50,156 个三角面）。重复转换与内嵌的解压网格逐字节相同。材质颜色为显示配色。端口位置依据 CAD 和 [REV 端口资料](https://docs.revrobotics.com/duo-control/control-system-overview/port-pinouts) 布置，未逐口对照实物丝印。运行时无需 STEP、Node 或网络。
- WPF 验证使用窗口、控件、路由滚轮事件和投影拾取函数，未逐项进行人工鼠标拖动验收。传感器端口展示配置，电源、通信线和传感器没有机械驱动映射。没填每转计数时保留旧台架映射，新电机连接沿用 1 虚拟计数对应 1° 的测试比例，不提供已标定的角速度。未做实物接线、真机运动、发布安装包或安装测试。

## Stage 3 · 恢复默认机器人编辑与持久化

2026-12-31 · 从「当前机器人模型 → 默认机器人 → 编辑」进入现有 Robot Model Editor。Stage 1 和 Stage 2 状态保持不变，Stage 4 继续暂停。[编辑、保存与底盘配置说明](docs/V3_BIOBUZZ.md#stage-1-机器人模型)

### 修复内容

- 原来卡片将编辑和删除共用同一个显示条件，内置模型加载时也只有预设外观。现在 `desktop/Main.xaml` 和 `RobotModels.cs` 分开控制编辑、选择和管理操作。内置 ID 仍为 `builtin:default`，禁止删除，保留模型名即覆盖保存，改名保存为普通副本。非当前模型保存后仍需点「选择」。
- `desktop/DefaultRobotTemplate.cs` 给原始外观和编辑器提供相同的七个盒体，包含车身、四个轮块和两个标记。七个碰撞体保留。初始关节和绑定为空，底盘未配置。`SimulationViewport.cs` 继续使用原始外观，保存后使用实际装配。沿用原编辑器的零件树、固定/旋转/移动关节、硬件绑定和碰撞编辑。
- `RobotModelStore.cs` 将用户改动写到当前配置库的 `models/builtin/default.json`，原始模板独立。保存、选择、恢复时检查版本。覆盖当前模型会先验证并安装运行配置，重启、重新选择和删除当前普通模型回退时均读取用户版本。只有确认「恢复默认」才清除该版本。
- `desktop/DrivetrainConfig.cs` 和 `runtime/src/studio/hardware/WheelDrive.java` 支持显式四轮麦克纳姆和双轮差速。配置经 `RobotModel`、`ActuatorBinding` 和 Java `Mechanism` 传递。保留既有显式四轮清单兼容性。未启用或缺轮不积分。旧硬件配置里的 `drive` 轮名和速度继续忽略。运动来自 FTC 电机轴行程、关节限位后的角增量、轮半径与轮位，再经过碰撞求解并反馈至 WPF、IMU 和 Pinpoint。

### 实测与证据

`desktop/test/Smoke.cs` 和 `MechanicalDefaultTest.cs` 使用隔离配置库。自动化触发实际 WPF 卡片和模态编辑器控件，添加四个圆柱轮、四个 Revolute 关节、四条 DcMotor 绑定（lf、lb、rf、rb），选择各轮与电机，启用 Mecanum，保存并重开。第二次改车身名并保存，节点与绑定 ID 保持不变。新 WPF 进程和独立 JVM 读回车身名称、11 个碰撞体、四条绑定及四个轮位。从重启录制文件逐点对照 `drive.json`，原七盒的 56 个角点全匹配。

以下为增强重复保存检查后的专项测试。直接运行广州工程原版 `org.firstinspires.ftc.teamcode.teleop.go`，通过驾驶站 INIT、START、键盘映射产生的 1 号手柄输入和 STOP，未修改 TeamCode。采样时刻随桌面刷新而变化，逐帧核对角度、编码器和位移。轮半径 50 mm、360 ticks/转为本次验证参数。

| 场景 | 采样步 | 左前功率 / 编码器 | 四轮关节读数 | 底盘 X |
| --- | ---: | ---: | --- | ---: |
| 原始模板 | 5 | 1.00 / 42 | 无 | 0 mm |
| 卡片编辑并两次保存 | 4 | 1.00 / 42 | 各 41.6673° | 36.3615 mm |
| 新进程重启 | 6 | 1.00 / 103 | 各 103.0062° | 89.8899 mm |
| 确认恢复原始模板 | 6 | 1.00 / 42 | 无 | 0 mm |

- 观察到 WPF 车轮变换和底盘位姿变化。普通模型与默认模型可来回选择。取消恢复保留存档，确认恢复不改变普通模型，过期版本写回被拒绝。重启会话逐帧回放退出码 0。未在日用配置库写入测试车或绑定。
- 全量 `studio.ps1 -Mode Test` 退出码 0，**157 条 PASS，0 条 SKIP**，包括导入模型、机械关节、舵机、缺绑定停驶、碰撞、场地、驾驶站和回放。随后增加重复保存断言，重编译并单独复跑 `--default-model` 通过。双轮差速已验证编辑器配轮、启用、移除，Java 已测直行、转向、偏置轮轴及缺轮停驶。原版 `go` 端到端验收使用麦克纳姆。根目录 EXE 执行 `-PrepareOnly` 重建桌面程序并返回 READY。未做实车标定或安装包安装测试。
- 本机证据在 `.build/default-edit-regression.log`、`.build/default-editor.log`、`.build/default-replay.log`、`.build/default-editor-launcher.log`、`.build/default-card.png`、`.build/default-card-saved.png`、`.build/default-restored-editor.png`。重启录制见 `.build/desktop-check/default-8796a858bcaf4f219fe651d0a7eb86e0/default-go.jsonl`。回放需沿用录制时的配置绝对路径以匹配诊断字段。

## Stage 3 · 显式硬件绑定与车轮驱动修复

2026-12-31 · Stage 1 和 Stage 2 状态保持不变。Stage 4 暂停。以下为前一次显式绑定修复记录，默认模型编辑和差速支持见上方。操作见[显式配置麦克纳姆底盘](docs/V3_BIOBUZZ.md#显式配置麦克纳姆底盘)。

### 原因与修复

1. **复现**　选中项为 `builtin:default`。广州原版 `go.init()` 通过 Robot 初始化底盘，`loop()` 调用 `DriveSubsystem.driveFieldCentric` 并向 SDK 电机写功率。已激活的 `BioBuzz_Config JSON 1` 带有独立于模型的 `drive`，指定 lf、lb、rf、rb 及两前轮反向。旧版 `VirtualHardware.load` 直接把这些电机交给 `PlanarDrive`，每步读取归一化轴行程和预设速度。未安装机械模型也会运行。未发现按 OpMode 名、变量名或四电机数量猜底盘。相同的 0.6 前进输入，10 步后修复前默认车 X 为 119.314814 mm，修复后为 0。
2. **绑定**　模型编辑器中的「硬件配置」提供草稿和当前运行实例两种状态。选关节后可增删绑定、切换已注册设备和 SDK 接口、改目标、开关、方向、编码器方向、映射及偏移。独立测试用相同配置新建 Java 虚拟硬件实例，通过 SDK 发指令，推进 10 步，不改变当前运行时钟或硬件。已选模型保存时预检并重新安装，另存新模型后仍需选择。模型切换保留场地位姿，重新挂载关节。
3. **迁移**　内置车、新建模型和独立测试机构均无预绑定。旧硬件 JSON 的轮名、反向和速度不再参与运动，保存该配置时移除，保留地面坡度。XML 不复制轮位。旧模型缺少绑定 ID 或注册名的记录保留参数并停用，在编辑器重选设备确认。实际匹配要求设备 ID、区分大小写的 HardwareMap 名称和兼容类型一致。无持久 ID 的配置用注册表提供的类型/名称标识，仍需显式创建绑定。设备改名或 ID 变化会使旧绑定失效。未改写用户原配置、原模型或 TeamCode。
4. **运动链路**　FTC 回调 → SDK HardwareMap → VirtualMotor 响应、制动和轴行程 → Mechanism 绑定、限位和运动学 → 车轮角增量 → Mecanum 按半径、轮心坐标及轴向求解 → PlanarDrive 碰撞扫掠 → 实际位姿、IMU 和 Pinpoint → WPF。仅四个明确指定的独立电机、轮节点、旋转关节和轮位完全有效且启用时积分。其余情形保留各自有效的执行器动作。编码器复位不产生车轮位移。

### 本轮验收

原版 `org.firstinspires.ftc.teamcode.teleop.go` 在 Java Session 内实际运行。每组均经过 INIT、START、10 个 20 ms 步和 STOP。输入为模拟手柄，使用当前硬件注册表。B 的四个圆柱轮和关节由独立测试夹具创建，通过 WPF 控件逐个添加四条 DcMotor 绑定、选轮和启用底盘，再从隔离模型库重载。半径 48 mm，轮心 X、Y 各为 ±160 mm，360 ticks/转是验证用映射，未当作实车参数。

| 测试 | 实测结果 |
| --- | --- |
| A · 默认长方体 | RUNNING，15 个执行器未绑定。左前功率 0.600，速度 1402.298 ticks/s，编码器 162 ticks。无关节，X、Y、航向均为 0 |
| B · 四轮前进 | 四轮均为 162.1702°，四路编码器均为 162 ticks。X 增加 135.859406 mm，Y 和航向均为 0 |
| B · 横移、转向与组合输入 | 右移 Y 为 −135.859406 mm，右转航向为 −0.424561 rad。组合输入得到四个不同角度，X 为 92.298 mm，Y 为 −53.690 mm，航向为 0.10614 rad |
| 缺失、断开和冲突 | 删除右后一条绑定后其余三轮转动，车体静止。检查四绑定无底盘、停用、大小写不符、重复轮位、重复绑定、无效关节、旧清单停用、运行时换车与移除设备 |
| 硬限位与反馈 | 满功率下到达 15° 限位后位姿保持，速度为零。单独反转编码器改变读数和速度符号，前进距离不变。Servo、CRServo、DcMotorEx 台架及原版 ShovelCheck 回归通过 |

**完整回归退出码 0，共 150 条 PASS，未报告 SKIP。** 已覆盖场地编辑、独立 Start Pose、实时模型切换、碰撞、驾驶站与 Monitor、键盘与 SDL 虚拟手柄、配置激活、XML、跨进程恢复和 JSONL 回放。根目录 EXE 以 `-PrepareOnly` 启动检查返回 `READY`。本机证据在 `.build/phase1-go.jsonl`、`.build/phase3-go.jsonl`、`.build/go-motion-check.jsonl`、`.build/hardware-editor.png`、`.build/explicit-regression.log` 和 `.build/explicit-launcher.log`。完整回归使用 `studio.ps1 -Mode Test -Jdk D:\AndroidStudio\jbr -AndroidSdk D:\AndroidStudio-SDK`，设置 `FTC_STAGE3_PROJECT` 为广州工程根目录，`FTC_STAGE3_CONFIG` 为激活的硬件 JSON 路径。缺少任一变量时外部 go 对照测试会报告 SKIP。内置 MotionFeedback 测试夹具的 Pinpoint Y 偏移已对齐测试清单的 −100 mm，保留原有碰撞和里程计容差。

### 改动和边界

- 模型和编辑器涉及 `desktop/ActuatorBinding.cs`、`MecanumConfig.cs`、`RobotBindingEditor.cs`、`RobotMechanicalEditor.cs`、`MechanicalSample.cs`、`RobotModel*.cs`。配置和通信涉及 `RobotProfile.cs`、`FtcXml.cs`、`RuntimeClient.cs`、`SimulationRuntime.cs`、`Studio.cs`。
- Java 运行时涉及 `Session.java` 和 `hardware/{VirtualHardware,VirtualMotor,Mechanism,Mecanum,PlanarDrive}.java`。新增测试在 `desktop/test/MechanicalDriveTest.cs` 和 `runtime/test/studio/hardware/WheelFixture.java`，原运动、碰撞、传感器和界面回归改用显式装配或断言未绑定静止。
- 当前支持固定底盘下的直接子轮、平行机器人 Y 轴的轮轴和 X 型 45° 麦克纳姆布局。保留旋转关节限位，长行程需要手动扩展。未模拟轮地摩擦、负载扭矩或整车惯性。未验收实车标定、实体手柄、整车 CAD 和新安装包。

## Stage 3 · 机械关节与执行器（修复前记录）

2026-12-31 · 在当前 Windows 工作区按四个阶段依次构建并测试。**已通过六零件台架和现有 FTC OpMode 的闭环验收**。操作步骤见[机械结构与独立示例](docs/V3_BIOBUZZ.md#stage-3-机械关节与执行器)。Stage 1 保持原有完成状态。Stage 2 仍沿用下方小型模型、平面运动与几何近似的验收范围和待办事项。

### 分阶段结果

- [x] **3.1 关节与正向运动学**　节点树仍由 `RobotNode.Parent` 决定。模型清单增加可选的 `Joints` 和 `Bindings`，旧清单缺少字段时按空列表处理。关节以 GUID 关联父子节点，记录名称、Fixed / Revolute / Prismatic 类型、枢轴、轴向、相对旋转、初值、上下限、偏移、方向和启用状态。当前值属于相互隔离的编辑器或运行实例。验证了重复边、缺失父级、循环、零轴、任意轴、偏心旋转、固定末端、滑轨和多分支限位。
- [x] **3.2 编辑器**　沿用原 WPF 模型编辑器、模型树、视口、模型库和存储。真实控件测试覆盖新增、删除、父子重选、修改轴与枢轴、数值输入、滑块、复位、预览碰撞层和保存。38° 预览未写入初始值。新桌面进程及 JVM 恢复所选模型、父子关系、绑定、原始限位和初始碰撞位置。截图在本机 `.build/mechanical-editor.png`。
- [x] **3.3 执行器**　沿用 SDK HardwareMap 和 Registry。绑定以持久设备 ID、设备类型、关节 ID、模式、方向、输入输出范围、偏移和开关描述。设备名只供显示与 FTC SDK 名称查询。老配置仍能运行，按名称合成的旧 ID 不可用于绑定。测试覆盖 Servo 的 SDK 方向及 scaleRange、映射与限幅，DcMotor / DcMotorEx 的功率、反向、目标、速度、编码器复位、限位和 BRAKE / FLOAT，以及 CRServo 的非对称正反速度和停止。缺失设备、类型错误或冲突会给出诊断。测试了运行中切换写盘失败时保持原关节状态。
- [x] **3.4 碰撞同步**　按启用碰撞体顺序传送所属节点索引与节点局部毫米顶点，索引由本次安装的 GUID 树编译得到。Java 将固定部分合成一组，运动节点各自缓存一组。只为世界变换改变的组更新凸体和高度截面，沿用 Stage 2 扫掠、场地障碍、边界与滑移。无关节车型继续使用原来的整车顶点，未配置碰撞体时沿用默认底盘。实测旋转臂带动固定末端、升起滑块改变底梁接触位置、120 组复合运动与整体重建结果一致。

### 时间步与闭环证据

旧节点安装变换先缩放、按 XYZ 旋转再平移。旋转关节在父坐标系围绕 Pivot 旋转，直线关节沿归一化轴移动，固定关节叠加安装偏移和相对旋转。按父在前的顺序计算 `World = Local × Parent.World`，场地位姿仍由原有 PlanarDrive 和视口外层变换负责。Java 是运行时钟，WPF 只消费绝对位置，复用冻结网格及材质。连续驱动每 20 ms 处理上个回调的功率、轴行程和限位，更新运动学与碰撞后执行底盘扫掠。当前回调的 Servo 绝对位置在返回该帧前单独提交，耗时为零个仿真步，不重复积分电机或 CRServo。暂停查询不推进时间，STOP 保持末帧，INIT / RESET 重建初始状态。

1. 编辑器按需生成 `Stage3_Test_Robot`，底座、电机外壳、支架、机械臂、滑轨和滑块均为独立节点，五个关节、六个自动拟合体。分别用 `testServo`、`testMotor`、`testCRServo` 保存和运行，均为单设备绑定。摇杆输入 0.4 时第 8 步依次为 36.0000°、4.6555°、10.0800°。反向达到 −90°，电机停在 −90 ticks，速度为 0。台架仅用于软件测试。
2. 在离屏 WPF 中通过模型编辑器删除并重建旋转关节，绑定真实 Java 注册表中的 `gripper`，设置 0…1 映射 −45°…+45°，保存并选用。通过驾驶站启动已有 `fixture.Programs$Count`。其首个循环调用 `setPosition(0)`，机械臂转至 −45°，实际 WPF 臂中心 XY 为 (−13.431, −16.569) mm。用半径 1 mm 探针检查距轴 150 mm、高 130 mm 的两个点，同一会话运行前后，0° 位置从占用转为空闲，−45° 位置从空闲转为占用。查询使用原有 Java 场地接口，在启动前和 STOP 后读取，运行中连续步进另由 Java 运动测试覆盖。
3. 使用广州工程现有 `org.firstinspires.ftc.teamcode.teleop.ShovelCheck`，用隔离测试配置把同一设备 ID 的名称改为 `cz2`。模拟 2 号手柄 Y、B，分别在发出指令的当步得到 0.65 → +13.50°、0.30 → −18.00°。末帧碰撞探针确认臂尖随动。没有改动用户 TeamCode、比赛硬件配置、输入映射、CAD 或场地文件。

### 回归与实测性能

本轮在项目根目录运行 `studio.ps1 -Mode Test -Jdk D:\AndroidStudio\jbr -AndroidSdk D:\AndroidStudio-SDK`，测试进程的 `FTC_STAGE3_PROJECT` 指向广州工程 `1BIOBUZZ_25787-master`。**退出码 0，144 条 PASS**，日志为本机 `.build/stage3-regression.log`。未设置该环境变量时跳过外部 ShovelCheck，仓库自带的完整 Count 闭环和三种驱动测试仍会运行。原有底盘与场地、Robot Models、场地编辑、Driver Station / Monitor 20 次切换、Tab、键盘与 SDL 虚拟手柄、FTC 生命周期、XML 和回放通过。单独复放新机械 JSONL 也逐帧匹配硬件、关节和程序遥测。根目录 EXE 带示例工程执行 `-PrepareOnly`，重建桌面端并返回 READY，见 `.build/stage3-launcher.log`。

| 同一轮本机测量 | 平均 | P95 |
| --- | ---: | ---: |
| Java 固定盒 + 移动盒，预热 250 次后，1,000 次单组更新及底盘复合运动 | 0.1440 ms | 0.2337 ms |
| 六碰撞体，CRServo 持续运动，预热 50 步后，300 次桌面与 Java 的 step 往返 | 1.4491 ms | 2.4920 ms |

第二项包含 OpMode、虚拟硬件、运动学、变化组的碰撞截面、遥测和 JSONL，不含 20 ms 定时等待及 WPF 绘制。这是小型台架的实测结果，不能外推到完整比赛车。

### 文件索引

| 范围 | 新增 | 修改 |
| --- | --- | --- |
| `desktop/` 模型与视口 | `MechanicalJoint.cs`、`ActuatorBinding.cs`、`MechanicalSample.cs`、`JointGuide.cs` | `RobotModel.cs`、`RobotScene.cs`、`CollisionScene.cs`、`RobotModels.cs` |
| `desktop/` 编辑与运行 | `RobotMechanicalEditor.cs`、`RobotBindingEditor.cs` | `RobotModelEditor.cs`、`RobotCollisionEditor.cs`、`RuntimeClient.cs`、`SimulationRuntime.cs`、`Studio.cs` |
| `runtime/src/studio/` | `hardware/Kinematics.java`、`hardware/Mechanism.java`、`hardware/MovingBodies.java` | `Session.java` 和 `hardware/` 下的 `FieldCollision.java`、`Registry.java`、`VirtualHardware.java`、`VirtualMotor.java`、`VirtualServo.java`、`VirtualCRServo.java` |
| `desktop/test/` | `MechanicalJointTest.cs`、`MechanicalEditorTest.cs`、`MechanicalRuntimeTest.cs` | `Smoke.cs` |
| `runtime/test/studio/hardware/` | `KinematicsTest.java`、`MechanismTest.java`、`MovingCollisionTest.java` | — |
| 示例、构建与文档 | `examples/stage3/robot.json`、`examples/stage3/src/main/java/fixture/Stage3Bench.java` | `desktop/build.ps1`、`studio.ps1`、`docs/V3_BIOBUZZ.md`、`PROJECT_STATUS.md` |

### 限制和后续计划

- 当前支持三类执行器驱动旋转关节。直线滑轨通过编辑器和运动学测试驱动。碰撞几何按关节位姿更新，未对关节自身在两步间扫过的空间做连续检测，没有自碰撞、机械臂碰撞反力或推球。场地与曲面近似沿用 Stage 2。
- 尚未验收完整 BioBuzz CAD、大规模同时运动关节的长时负载、实车标定、实体手柄、不同显示缩放或新安装包。键盘和 SDL 虚拟手柄为自动化回归范围。
- Stage 4 保留齿轮、皮带、链条和多级联动。Stage 5 保留刚体、质量惯性、重力、摩擦、负载、翻倒和机械碰撞响应。Stage 6 保留规划占位，当前任务与原状态文件没有指定其范围。

</details>

## Field Editor · 场地编辑与机器人初始位姿

2026-12-30 · 本次改动在当前 Studio 工作区完成。原始场地资产、`drive.json`、TeamCode、机器人清单与输入映射未改写。

### 2026-12-30 · 修复默认球位与常驻提示

- **根因**　上一版在 `FieldBall.Default()` 中将机器人地板边界用于所有比赛球，重新分配了场外、柱内和地面球，还调整了高处花蜜的位置。v1 每次都保存全部球位，所以只保存机器人起点也会把错误布局一并写入。碰撞查询还会把原装配中接触凸包或位于围栏外的球判为非法。
- **原始场景**　直接使用校验过的 `field_config.json` 的 `structures[].centerMm` 和原装配节点。未编辑球的渲染变换为单位矩阵。与实际 CAD 数据逐项比对 56 个球，含场外边线 16 个、场外托盘 10 个、四个花朵柱内 16 个、蜂巢内 6 个、地面角部 8 个。初始化与恢复默认均不重排。
- **用户存档**　v2 只记录有位移的球，恢复球位默认并保存后清空球位覆盖，保留各模型起点。载入 v1 时在内存中逐 ID 对照旧算法，剔除旧默认值，保留其他位置和起点。下次显式保存才写 v2。v1 没有编辑标志，手动放置恰好与旧默认值一致时无法区分。使用当前工作区存档副本分别测试原文件和手动改变一个球的情况，实际得到 0 和 1 条球位覆盖，起点均保持原值。原存档 SHA-256 在测试前后一致。
- **界面**　删除两种编辑模式的常驻操作说明、空选提示和保存成功说明。保留选中对象、模型名、坐标与朝向输入。错误栏默认折叠，仅发生错误时显示。核对了中英文 WPF 截图。
- **验证**　完整 `studio.ps1 -Mode Test` 退出码 0，`.build/field-layout-regression.log` 含 119 条 PASS。覆盖悬停、拖动、低位拦截、升高越过围栏、取消、写失败保护、跨进程恢复、恢复原布局、位姿输入和旋转、INIT 与 RESET、切换模型和原有回归。另见 `.build/field-migration-check.log` 和 `.build/field-layout-launcher.log`。根目录 EXE 以 `-PrepareOnly` 重新构建桌面端并返回 READY。本次只修复 Field Editor，未启动 Stage 3。
- **涉及文件**　`desktop/FieldAsset.cs`、`desktop/FieldLayout.cs`、`desktop/FieldEditor.cs`、`desktop/Main.xaml`、`runtime/src/studio/hardware/PieceSweep.java`、`desktop/test/CollisionFieldEditorTest.cs` 与本状态文件。

### 操作与保存

- 首页右侧为「重新加载 / 场地编辑 / 项目」。取消系统诊断与导出回放的导航和按钮，保留诊断采集、录制、文件保存与回放验证。编辑模式复用 WPF 的 `World` 和当前模型，临时收起手柄面板并暂停输入路由。初始化、运行、暂停或命令处理中禁止进入。再次点场地编辑、点退出或按 Esc 会放弃未保存内容并还原实时视图。
- **选择与移动**　指向球体显示青色轮廓，选中与拖动用不同颜色。按住左键移动，松开或丢失捕获时结束。滚轮每格升降 20 mm，Shift 微调 2 mm，Ctrl + 滚轮缩放，右键平移。球心高度持续保留。选择与移动模式下空白处左拖可旋转相机。
- **初始位姿**　单击或拖动放置当前模型，圆柄旋转。X、Y 为毫米，朝向显示为度，正向绕 +Z 逆时针。输入非法时禁用保存。恢复默认只重置当前工具对应的球体布局或本车起点，取消撤销整份未保存草稿。两个保存入口都提交同一份布局。编辑和保存不写入运行位姿，只有 INIT 或明确 RESET 使用所选模型的保存值。
- **文件**　每个 ProfileStore 库使用 `fields/biobuzz.json`，无启动配置时为 `config/robots/default/fields/biobuzz.json`。版本 2 用场地源摘要绑定 CAD 版本。`objectsMm` 只为改动过的球按 `node-<装配节点号>` 保存球心 [X,Y,Z]，同一库共享。`starts` 按模型 ID 记录 `xMm, yMm, headingRad`，内置车为 `builtin:default`，未配置默认零位。复用 `ProfileStore.Write` 同目录临时文件、原子替换，写成功才替换内存快照。

### 场地、碰撞与边界

- 从校验通过的 13 个冻结模块中按连续独立索引范围拆出 40 个花粉球和 16 个花蜜球。用原始装配中心匹配并核对顶点范围，保留三角形、材质和稳定节点号。每窗口只给可编辑对象附加位移，高亮在独立的屏幕覆盖层绘制。
- 球体的原始装配位置可保留与机构碰撞近似的既有接触，移动后仍要检查障碍物、机器人和相邻球。外侧球允许在原侧场外停放，过栏时球底必须高于 CAD 围栏顶面。场内球仍受边界限制。柱内球可能受现有封闭凸棱柱限制，未改变场地碰撞模型。
- 相机射线按首个球面交点拾取。以按下时的偏移量在球心高度平面移动。WPF 合并待处理的连续目标，现有 Java 会话串行执行只读 `fieldEdit` 查询，既不步进也不追加回放。使用 `FieldCollision` 的地板范围和 725 个 CAD 凸棱柱，以 35.7 / 46.2 mm 包络球连续扫掠，通过最近点支撑面保守推进，碰撞后保留切向分量，越界或失败保留合法位置。球间用半径和，球与自定义车用各凸体的高度范围和投影，倾斜部件可能提前接触。
- 起点使用当前 Java 碰撞体检查旋转后的完整占地与场地障碍，再检查与球体的重叠。现有配置没有独立联盟起始区，允许范围为整块地板内的合法区域。沿用原模型未配置碰撞体时的默认底盘。仅编辑球体和起点，固定场地、未注册碰撞的蜂巢外壳与托盘不新增碰撞。正常运行未新增动态球体、重力、推球或球体传感器反馈。

### 测试与限制

- `desktop/test/CollisionFieldEditorTest.cs` 使用离屏 WPF 窗口和真实 Java 会话。验证 56 个唯一 ID、全部球的初始位置与俯视射线拾取（同柱重叠投影取前方球）、斜视拾取、偏心按下、连续移动、滚轮、松开、丢失捕获、输入与圆柄、越界及底梁拒绝、取消、恢复默认、锁文件写入失败保留旧布局、新进程恢复、INIT 与运行中隔离、RESET。鼠标坐标由测试直接送入视口交互处理，滚轮、释放、丢失捕获走 WPF 路由事件。未做真人鼠标拖出窗口、跨屏 DPI 或实体手柄验收。
- `runtime/test/studio/hardware/CollisionTest.java` 覆盖高速跨梁拦截、沿梁滑动、抬高越障、垂直下降触梁、地板和四边范围、球间高速接触和旋转起点。`drive_colliders.py --check` 通过，工作区与 Java 类路径内的场地文件 SHA-256 一致。
- 另用 `fixture.MotionFeedback` 直接检查 RESET 和 INIT，均为 (−1050, 300) mm、π/2 rad，IMU 90°，Pinpoint 保留本地 (0, 0)。运行到第 2 tick 时世界位姿约 (−1049.79, 300.33) mm，里程计约 (0.31, −0.18) mm。未对用户实车或实际比赛程序做硬件验证。
- 修复前第一版的 `studio.ps1 -Mode Test` 最终退出码 0，日志 `.build/field-regression.log` 含 118 条 PASS。包括默认及自定义模型切换与独立起点、Robot Model Editor、碰撞生成、Driver Station / Monitor 的 20 次切换与 Tab、键盘和 SDL 虚拟手柄、配置与传感器、FTC 生命周期及两种回放。回归中修复了测试对可被渲染计时器取空的最新帧的直接解引用，坐标重启断言使用浮点容差，RESET 测试等待实际 RUNNING 状态。
- 修复后布局截图在本地 `.build/desktop-check/field-93256e8be6134910b404d247e9927dbb/`，旧存档副本的中英文验证截图在 `.build/desktop-check/audit-195b77ad613343d8b0c4f4901fd08855/`。未制作安装包。

## Stage 2 · Automatic Collision Generation

2026-12-30 在 Windows 工作区完成代码集成。按本阶段指定的小型测试模型、平面运动学和允许的几何近似，验收通过。使用方法见[模型与碰撞说明](docs/V3_BIOBUZZ.md#stage-2-自动生成碰撞体)。

### Completed

- [x] **数据与保存**　沿用 Stage 1 的模型清单和网格库，新增版本 1 的 `Collisions`。每项保存 ID、所属节点 GUID、名称、类型、局部位置与旋转、尺寸或凸包、启用与预览、自动或手动来源、调整标记、拟合参数及几何摘要。验证了同名节点、父级旋转和非均匀负缩放、删除分支、重命名、尺寸变化、保存及新进程恢复六个碰撞体。旧清单缺少该字段时仍能加载。
- [x] **拟合**　支持 Box、Sphere、Cylinder、Capsule 和 ConvexHull。基础体按尺寸生成，网格通过位置焊接、连通分量、规则表面识别、内凹切分和有限方向的极值点拟合。胶囊由用户添加。已验证框架、平放与立放 U 形、单片 U 形、不同高度的独立零件、倾斜四面体和 30 种空心轮圈组合。Fast、Balanced、Accurate 的默认切分深度上限为 2、3、5，支持方向数为 14、26、64。默认 Balanced。
- [x] **编辑器**　导入 OBJ 与创建基础体自动拟合。整车、节点、分组和未配置节点四个范围，视觉、碰撞、组合三种视图。真实 WPF 控件测试涵盖选中高亮、增删改名、实时变换、独立启用与预览、凸包顶点编辑、保护用户调整、一次性显式覆盖和失效提示。五类预览填充网格都与发送到 Java 的顶点逐项比对。
- [x] **失败处理**　后台拟合复用已解码网格和弱引用模板缓存。对 131,072 个三角面的网格，WPF 调度器可在生成期间处理取消。513 个盒体超预算时保留原有碰撞体。测试还覆盖退化面、无效尺寸、共面凸包、损坏或丢失网格、损坏清单和写入失败。
- [x] **当前模型与 Runtime**　加载、切车、覆盖当前模型、删除当前模型均走现有 JVM 会话。按机器人局部毫米发送启用凸体，Java 检查原点与当前位姿的重叠，串行写盘期间不推进仿真。实测重叠拒绝和写入失败回滚。RESET、应用硬件配置及 INIT 后仍使用所选碰撞几何。未配置或全部禁用时使用原七盒底盘。默认车不可删除，原三层碰撞数据逐项比对一致，未引入默认配置或测试程序。
- [x] **场地运动**　从实际 BIOBUZZ GLB 提取四个花粉柱和支架的 245 个零件，形成 725 个带高度的凸棱柱。斜腿与斜板按 10 mm 分段。模型切换时按重合高度裁剪机器人凸体，预计算二维截面。逐步使用扫掠包围范围、分体包围圆、连续分离轴检测、旋转细分和切向滑移。通过四边、四柱、双侧底梁、四条斜腿不同高度、顶梁、倾斜凸体、整圈旋转、高速平移及混合运动测试。默认车 5,000 次独立 Java2D 对照，自定义车 800 次复合运动与 400 次角部保持通过。
- [x] **端到端**　使用已有的 `fixture.MotionFeedback` 和隔离的 `motion.json`。前伸件在底梁 X 约 577.85 mm 处受阻，车体原点 X 为 26.902 mm。切回默认车时位姿和 tick 不变，继续运行 20 步后 X 为 70.439 mm。已比对 IMU、Pinpoint、驱动轴编码器、遥测和两类回放。通过 Robot Models 页面、Driver Station、Monitor、Tab 及 20 次视图切换、键盘与 SDL 虚拟手柄回归。

### 实测数据

同一次 `studio.ps1 -Mode Test` 回归的单机测量。网格拟合取已解码输入，绕过模板缓存，预热后七次取中位数，不含磁盘读取、界面绘制和 Java 绑定。

| 网格 | 模式 | 结果 | 时间 |
| --- | --- | --- | ---: |
| U 形，28 面，RTM 2,364 B | Fast / Balanced / Accurate | 均为 3 盒，24 点 | 0.027 / 0.028 / 0.027 ms |
| 椭球，9,216 面，RTM 223,500 B | Fast | 1 盒，8 点 | 2.913 ms |
| 同一椭球 | Balanced | 1 凸包，26 点 | 3.465 ms |
| 同一椭球 | Accurate | 1 凸包，64 点 | 4.590 ms |

| 运行时测试 | 平均 | P95 |
| --- | ---: | ---: |
| 12 盒、96 点，绑定 4.672 ms，预热 500 次后执行 2,000 次 `FieldCollision.move` | 0.0376 ms | 0.1466 ms |
| 5 个启用碰撞体、305 点，预热 50 步后测 300 次桌面到 Java 的 `step` 往返，含 OpMode、硬件、遥测和 JSONL | 0.9262 ms | 1.5771 ms |

仿真步长仍为 20 ms。往返时间不含定时等待和 WPF 绘制。五体几何 JSON 数组 17,268 B，场地文件 312,084 B。单独重放 66 帧时观测到 Java 进程峰值工作集 186,773,504 B，包含 JVM、SDK、编译和整个仿真会话，无法用它单独估算碰撞模块的内存。

### 复核入口

- `Studio.cmd -Mode Test` 对应的 PowerShell 测试入口本次退出码为 0，日志有 110 条 PASS。原始本地日志在 `.build/stage2-regression.log`，生成与编辑测试在 `desktop/test/Collision*Test.cs`，真实页面与重启在 `desktop/test/RobotModelTest.cs`，运动测试在 `runtime/test/studio/hardware/CustomCollisionTest.java`。
- `python assets/fields/biobuzz_2026_2027/blender/drive_colliders.py --check` 通过。工作区与 Java 类路径中的 `drive.json` 校验和一致。
- 根目录 `FTC Digital Twin Studio.exe -PrepareOnly` 返回 READY。WPF 交互验收使用同源编译的离屏测试进程，测试数据保留在本地 `.build/desktop-check`。

### To Do

- [ ] 用实际比赛整车 CAD 和更多异形薄壁件评估拟合误差。曲面采用内接多面体，球 114 点、圆柱 24 边、胶囊 130 点。抽样凸包可能漏掉小突起，有限深度切分与场地凸棱柱可能填平小孔。小型零厚度网格按 1 mm 厚度近似。重要空隙仍应人工复核。
- [ ] 验证接近 512 个碰撞体或 32,768 个碰撞顶点时的长期负载、重复切换内存趋势和不同显卡表现。本次小模型的耗时不能外推到任意整车。
- [ ] 新安装包、干净机器和物理手柄未在本轮验收。未做实车标定。

传动、质量与惯量、重力、翻倒、轮胎打滑、电机负载和比赛道具动力学留给后续阶段。
