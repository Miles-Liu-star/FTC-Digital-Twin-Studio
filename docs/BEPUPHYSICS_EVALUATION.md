# FTC Digital Twin Studio · BepuPhysics 2 技术选型与集成评估

评估日期 2026-12-31  |  Studio 提交 `d6e87fc`  |  Windows x64  |  决策阶段，未实施

**有条件推荐 BepuPhysics 2 作为长期核心物理引擎的首选。** 可以进入独立原型验证，暂不批准替换默认后端。它能承担刚体、碰撞和约束求解，两个稳定包都允许商业闭源分发。决定能否长期采用的关键，是让现有 Java 步进与独立 .NET 物理进程稳定协作，以及证明麦克纳姆方向摩擦能在不长期维护引擎分支的情况下达到实车误差目标。

| 决策问题 | 答案与边界 |
|---|---|
| 适合当前项目吗 | 适合做求解核心。FTC 电机、电气、里程计和轮胎仍由 Studio 建模。 |
| 能长期采用吗 | 优先验证。通过下述三项门槛再定为默认，并保留 PlanarDrive。 |
| 架构要改吗 | 要增加物理宿主、步进契约、状态回写和安装包构建。当前桌面工程无法直接引用稳定包。 |
| 要换渲染器吗 | 不需要。保留 WPF Media3D，扩展根位姿与部件变换。 |
| 能保留直接连线吗 | 能。按已有 ID 映射执行器，约束由模板内部生成，无需用户编辑 Joint。 |
| 要开发轮地模型吗 | 普通轮可先用刚体接触。麦轮需要方向性摩擦、载荷与滑移模型，或显式自由滚子。 |
| 支持四轮麦克纳姆吗 | 有可行路径，尚无本项目实测。圆柱加统一摩擦无法表达滚子。 |
| 能覆盖完整赛场吗 | 支持相应几何和动态物体。需补全三维场地代理、动态传感器查询及容量测试。 |
| 主要风险 | 跨进程延迟、接触求解耦合、标定数据不足、版本升级和整包许可管理。 |

**三项采用门槛**　① 在目标最低配置上，真实 TeamCode、WPF 和场地同时运行时维持 50 Hz 步进预算，停止和崩溃可恢复。② 能解释堵转、架空、侧移和斜行，独立实车轨迹达到事先约定的误差阈值。③ 固定版本可重复构建，干净机器可离线运行，随包许可完整。若方向摩擦必须深改求解器，先与 Jolt 做同条件原型比较。若瓶颈是进程通信，先调整宿主边界，换引擎本身不会消除通信。

本次为静态代码、上游源码和包元数据审查。只在内存中解压读取两个官方包的目录和 nuspec，未安装、还原、构建或执行它们。没有运行 Benchmark、EXE 或实车测试。下文所有频率试点、性能门槛和路线均为建议，未声明已实现。

## A　现有架构与真实调用链

以下路径相对仓库根。表中 D 指 `desktop/`，J 指 `runtime/src/studio/`，H 指 `runtime/src/studio/hardware/`。类名未特别说明时与文件同名。可从 [桌面构建](../desktop/build.ps1)、[会话入口](../runtime/src/studio/Session.java) 和 [硬件步进](../runtime/src/studio/hardware/VirtualHardware.java) 交叉复核。

| 范围 | 文件、类型与实际行为 |
|---|---|
| .NET 与 C# | D/build.ps1:6–22 的 Invoke-StudioCompiler 直接调用 Windows Microsoft.NET/Framework64/v4.0.30319/csc.exe，指定 /platform:x64、/langversion:5，引用 WindowsBase、PresentationCore、PresentationFramework、System.Xaml、System.Web.Extensions 等。属于 .NET Framework 4.x 工具链，没有找到声明 TFM 的桌面 csproj 或 PackageReference。目录名无法证明具体 4.x 小版本，更不能据此写成 net48。 |
| WPF | D/Studio.cs 的 StudioWindow 用 XamlReader.Load 读取内嵌 D/Main.xaml。D/SimulationViewport.cs 找到名为 World 的 Viewport3D，给 robot 挂 Transform3DGroup。D/FieldAsset.cs 将场地数据构成 MeshGeometry3D。场地画面、碰撞数据和机器人模型各自管理。 |
| 导入 | D/CadImport.cs 的 CadImport.Session 及扩展名分支接受 GLB、glTF、STL、OBJ，显式单位为毫米、厘米或米。D/CadGltf.cs 处理节点 Transform，D/CadMesh.cs 用 Batches 保存 MeshGeometry3D。此入口未见 STEP 原生解析。 |
| 层级 | D/RobotModel.cs 的 RobotModel.Nodes 是平表，RobotNode.Id、Parent 决定树，Asset 指向资源。Local() 按缩放、XYZ 欧拉角度、平移组成 WPF 行向量矩阵，World() 累积父级。D/RobotModelStore.cs 负责存储，D/RobotScene.cs 递归组成 Model3DGroup、MatrixTransform3D 和 GeometryModel3D。显示名称不适合作为物理键。 |
| 显示更新 | D/Studio.cs → Dashboard 的 Viewport.Update(reply.pose)。D/SimulationViewport.cs:202–214 将 xMm、yMm 除以 1000，headingRad 转度绕 +Z。D/RobotModels.cs 的 Update → D/RobotScene.cs:130–169 的 WheelVisual.Update，按 nodeId 查 reply.outputs，绕 Y 显示轮角并取模 360。当前主视图这条路径只给选中驱动轮建旋转对象，不能据此认定任意 shooter 飞轮已经有主视图动画。 |
| 碰撞编辑 | D/CollisionModel.cs 定义 Collider，支持 Box、Cylinder、Sphere、Capsule、ConvexHull，凸包上限 192 个标量。D/CollisionGenerator.cs 按精度档生成代理，D/RobotCollisionEditor.cs 编辑。D/CollisionScene.cs 的 Runtime(model) 输出 double[][]，圆柱沿局部 Z 并离散为 24 边。传输后难以恢复原始类型、材料和所属运动件。 |
| 场地响应 | H/FieldCollision.java 从资源 drive.json 加载 BIOBUZZ 固定几何，custom(double[][]) 接收自定义体，配合 H/ConvexBody.java、PieceSweep.java 做重叠和扫掠等检查。move、slide 限制平面位移与转动。存在高度筛选和几何接触，并无六自由度质量、冲量或载荷求解。D/FieldAsset.cs 对场地资源的检查不能替代物理世界。 |
| 直接连线 | D/WiringStudio.cs、WiringInspector.cs 提供交互，D/Wiring.cs 的 Connect、Resolve、SyncWheels 处理硬件匹配。D/ActuatorBinding.cs 的 WiringProtocol.Encode 编码 binding、device、node ID，硬件名、类型、方向、编码器方向、分辨率、启用与连线状态，以及 D/DrivetrainConfig.cs 的 chassisId 和轮配置。轮心从 World 取 XY 转 mm，要求轮节点直接挂在底盘下。 |
| 安装与解析 | D/RobotModels.cs 的 Install → Wiring.Resolve → WiringProtocol.Encode → SimulationRuntime.ChangeCollision。H/Registry.java、PartWiring.java 校验设备、名称、类型、重复绑定和参数，Link.output() 取电机累计 displacement，按方向与可选 360/TPR 换算，舵机走独立输出。此值是结果，不能反推带载控制命令。 |
| JVM 通信 | D/RuntimeClient.cs:154–174、250–283 启动 java … studio.Main serve，UTF-8 标准输入输出逐行 JSON，请求写入后读回复，stderr 单独消费，另有 interrupt 信号。Reply 包含 tick、pose、outputs 等。J/Main.java 有输入线程与 watchdog，J/Session.java 串行处理命令，J/RunThreads.java 管理运行线程。 |
| 虚拟电机 | H/SimDevice.java 与 VirtualMotor.java。setPower 处理 SDK 方向和运行模式，setVelocity 当前按最大速度换算功率。advance 用一阶响应解析积分 ticks 和 velocity，区分 BRAKE、滑行和 RUN_TO_POSITION 截止。getCurrentPosition/getVelocity 加方向与 encoderDirection。该模型没有外部接触反扭矩。 |
| 舵机 | H/VirtualServo.java 的 setPosition 应用范围和反向，output 是缩放后的命令，未写入可为 NaN。H/VirtualCRServo.java 输出有符号连续命令。二者都不能直接当作带负载测得的关节角。 |
| 底盘 | H/WheelDrive.java 的 advance 从轴角增量和半径算轮程，支持差速及 FL、BL、FR、BR 顺序麦轮，横向符号为 −、+、+、−，基于实际 XY 最小二乘。H/PlanarDrive.java 的 integrate 以中点航向转换位移，调用 FieldCollision.move 后重算真实通过量。X 前、Y 左、逆时针正，mm/rad，俯仰横滚由地形梯度推算。 |
| 反馈 | H/VirtualHardware.java:323–353 先 advance 各设备，再 wiring.drivetrain.advance(drive)，无连线时 stationary。H/VirtualImu.java 的 sample 按姿态差求角速率并应用安装校正。H/VirtualPinpoint.java 的 integrate 处理 pod 偏置、极性、计数量化、yawScalar 和速度，update() 另有读取语义。H/Scene.java 的 observe 用 drive.pose 给探头采样。 |
| 时间与线程 | D/SimulationRuntime.cs:73–101 以 Task.Run、Stopwatch、Task.Delay 约每 20 ms 发 step 或每 100 ms 发 status，等待回复后再发，Interlocked.Exchange 发布最新帧。D/Studio.cs:230 的 DispatcherTimer 周期 32 ms。J/DesktopPlatform.java 的 STEP_NS 为 20,000,000，tools/SdkAdapter.java 适配 OpMode 和 ElapsedTime 的 nanoTime。不能保证任意 TeamCode 的 System.nanoTime、sleep 或外部线程都跟随模拟时钟。 |

### 不能破坏的时序

[Session.java:192–214](../runtime/src/studio/Session.java#L192) 中，step 先执行 hardware.advance，再 DesktopPlatform.advance，然后进入迭代式 init_loop/loop 或 [DesktopServices](../runtime/src/com/qualcomm/robotcore/eventloop/opmode/DesktopServices.java).iterate 的 LinearOpMode 路径。因而本步读取的是上一轮已锁存命令产生的反馈。把物理计算放在 WPF 收到 Reply 之后会让当前回调读到旧状态。现有后台循环也没有承诺卡顿时能补齐全部墙钟时间。

## B　BepuPhysics 能力及边界

### 版本基准

[NuGet 稳定包](https://www.nuget.org/packages/BepuPhysics/2.4.0) 对应评估基线 [v2.4.0 源码树](https://github.com/bepu/bepuphysics2/tree/v2.4.0)，Git 树 SHA 为 `9beac0122935a1d292dc0b5f81f58f59c4e36ffe`。两个 nuspec 均未指定构建 commit，未做源码与二进制逐字节一致性验证。[版本索引](https://api.nuget.org/v3-flatcontainer/bepuphysics/index.json) 和 [上游发布](https://github.com/bepu/bepuphysics2/releases) 可见 2.5.0-beta.33。当前 [主分支说明](https://github.com/bepu/bepuphysics2) 指向 .NET 8，稳定包实际是 net6.0。以稳定版本做可复现基准，预览版只做独立对照，升级时重查接口、许可和回放。维护有活动，但稳定版与开发线存在明显距离。

### 刚体、材料、形状和内部约束

| 能力 | 可用机制 | Studio 必须提供的内容 |
|---|---|---|
| 动态、运动学和静态体 | [Simulation](https://github.com/bepu/bepuphysics2/blob/v2.4.0/BepuPhysics/Simulation.cs) 管理 Bodies、Statics、Shapes、Solver。刚体有 RigidPose、线速度和角速度。 | 场地用静态体，受推物体用动态体。运动学目标适合脚本机构，驱动机器人须允许接触改变速度。 |
| 质量、质心、惯量张量 | BodyInertia 用逆质量与局部逆惯量。[CompoundBuilder](https://github.com/bepu/bepuphysics2/blob/v2.4.0/BepuPhysics/Collidables/CompoundHelpers.cs) 可按子形状质量贡献构建并返回中心。 | 体坐标原点放在质心，另存 CAD 原点偏移。实测质量、质量分配、惯量优先。壳体包围盒体积不能代表电池或电机质量。 |
| 力、扭矩、重力 | [BodyReference](https://github.com/bepu/bepuphysics2/blob/v2.4.0/BepuPhysics/BodyReference.cs) 支持 ApplyImpulse、ApplyLinearImpulse、ApplyAngularImpulse。[IPoseIntegratorCallbacks](https://github.com/bepu/bepuphysics2/blob/v2.4.0/BepuPhysics/PoseIntegrator.cs) 用于速度积分。 | 统一 m、kg、s、rad。按实际积分间隔 h 施加 Fh、τh；偏心力传相对质心的作用臂，避免重复计入力矩。显式配置重力与唤醒，别在回调和外层重复施力。 |
| 摩擦、穿透恢复、反弹 | [INarrowPhaseCallbacks](https://github.com/bepu/bepuphysics2/blob/v2.4.0/BepuPhysics/CollisionDetection/INarrowPhaseCallbacks.cs) 的 PairMaterialProperties 提供 FrictionCoefficient、MaximumRecoveryVelocity、SpringSettings。求解器对动态物体产生反作用。 | 默认没有独立的牛顿恢复系数 e。弹簧阻尼与恢复速度可调反弹，不能直接写 e。用多个入射速度测反弹比，若需精确 e，扩展接触速度目标并避免重复注能。 |
| 形状 | [Collidables 目录](https://github.com/bepu/bepuphysics2/tree/v2.4.0/BepuPhysics/Collidables) 包含 Box、Sphere、Capsule、Cylinder、ConvexHull、Triangle、Mesh、Compound、BigCompound。形状和体的动态属性分开。[Mesh](https://github.com/bepu/bepuphysics2/blob/v2.4.0/BepuPhysics/Collidables/Mesh.cs) 有开口与闭合惯量工具。 | 三角网格优先用在固定复杂区域。动态网格虽有支持，也要验证目标形状对、面绕序、薄面、高速穿透和接触成本，不假设所有配对都同样健壮。 |
| 连接和驱动 | [Constraints](https://github.com/bepu/bepuphysics2/tree/v2.4.0/BepuPhysics/Constraints) 有 Hinge、BallSocket、AngularMotor、AngularAxisMotor、LinearAxisMotor、OneBodyLinearMotor、PointOnLineServo、TwistLimit、Weld 等。[SimpleCar](https://github.com/bepu/bepuphysics2/blob/v2.4.0/Demos/Demos/Cars/SimpleCar.cs) 组合角铰链、悬挂、轨道及电机。 | 固定轴轮可用 Hinge 加轴电机，悬挂另选自由度，避免重复锁轴。角速度目标加限矩只是驱动近似。所有约束由部件模板生成、销毁，不向用户暴露关节树。 |

### CAD 到高性能碰撞体

1. 复用 CollisionModel 和手工覆盖项，在模型安装时保留形状类型、局部姿态、节点、材料与尺寸。旧 double[][] 继续服务平面后端。固定车架附件合并，轮子、飞轮和其他相对运动件从车架代理里剔除，避免双份质量和接触。
2. 在模型局部坐标烘焙单位、父级缩放与镜像，校验退化面、绕序、开口和非法尺寸。非均匀缩放后不再是圆柱的形状应重拟合或转凸包。现有 CollisionScene 局部 Z 轴与 [Bepu Cylinder 局部 Y 轴](https://github.com/bepu/bepuphysics2/blob/v2.4.0/BepuPhysics/Collidables/Cylinder.cs) 必须显式对齐，轮轴再按安装变换旋转。
3. 箱、圆柱、球优先，凹件用少量凸包保留开口。小集合用 Compound，大集合试 BigCompound 并测成本。场地按围墙、坡面、固定结构分区，平面用基本体，必要处用简化静态 Mesh。赛件为独立动态体。避免用整车一个凸包填死进球通道。
4. 按资产摘要、单位、变换、生成参数和版本缓存代理，按形状复用资源。编辑结束后在安全步边界替换。用已知间隙、坡顶、轮地高度和进球通道验证误差。渲染网格数量与物理体数量分别统计。

### 普通轮与力的可观测性

圆柱、自由轮轴、有限驱动扭矩和地面摩擦可以产生滚动、空转、滑移、侧撞及载荷转移。无滑移时轮缘相对地面接近静止，驱动力超过摩擦上限会滑。硬圆柱不含胎面变形、滚阻曲线、滚子切换或轴承损耗。用落轮、无动力滑行、恒扭矩起步、低摩擦片、撞墙和离地测试，检查圆柱边沿抖动及虚假抓地。

- **接触检测**　AllowContactGeneration 过滤相邻自碰，ConfigureContactManifold 识别轮与地面并设材料。回调在求解前发生，可能有预测接触。不能用接触点数或穿透量直接当轮载。
- **法向与切向**　求解后从有效约束句柄调用 [NarrowPhase.TryExtractSolverContactPrestepAndImpulses](https://github.com/bepu/bepuphysics2/blob/v2.4.0/BepuPhysics/CollisionDetection/NarrowPhase.cs) 和 [ContactConstraintAccessor](https://github.com/bepu/bepuphysics2/blob/v2.4.0/BepuPhysics/CollisionDetection/ContactConstraintAccessor.cs)，按具体约束布局解析法向和切向冲量，恢复切平面基底及 A/B 符号。凸接触流形可共享摩擦结果，不能给每个点复制一份。平均力约为区间内各求解步净冲量之和除以区间时间。不要累加迭代中间量或把最后一次子步当整帧。先用独立完整小步验证静止时总支撑约等于 mg、碰撞冲量与动量变化相符。
- **接口边界**　[TangentFriction](https://github.com/bepu/bepuphysics2/blob/v2.4.0/BepuPhysics/Constraints/Contact/TangentFriction.cs) 对二维累积冲量按统一模长限幅。旋转切向基底或只改一个 μ 不会获得方向摩擦。[Solver.Register](https://github.com/bepu/bepuphysics2/blob/v2.4.0/BepuPhysics/Solver.cs) 可注册约束描述，但不会自动接管接触建立、缓存、热启动和同轮法向载荷。该部分是原型首要验证点。

### 麦克纳姆轮方案

**首选等效方向接触，显式滚子作为对照。** 每轮一个独立角自由度和驱动器，记录滚子轴、左右手性、安装方向、半径和轮心。标准角度只能作为模板候选，先核对具体机器人。与地面接触的是当下位于底部的滚子，等效模型用连续包络近似它，无法精确表达滚子间隙、振动和卡边。

1. 在每个承载接触区，用接触法向 n 将当前滚子轴投影到切平面并归一化为 a，取 b = n × a。理想自由滚子能沿 b 低阻滚动，沿 a 有较高牵引。a 来源于轮安装和接触位置，不能把某根固定滚子随轮旋转后永远视为接地。退化投影和轮侧撞墙单独处理。
2. 计算接触点相对速度 v = (v轮 + ω轮 × r轮) − (v对方 + ω对方 × r对方)，投影得到两方向滑速。独立轮体角速度已含自转，无需重复加轮缘速度。以低速正则化避免除零，记录滑速、轴速、法向冲量和电机扭矩。
3. 从有效质量求抵消滑速的候选冲量，在两主轴按摩擦椭圆限幅，(Ja/μa)² + (Jb/μb)² ≤ Jn²，零摩擦方向单独置零。无载荷不产生牵引。对双方施加等大反向接触冲量及对应力矩，检查摩擦耗能。多点按各点载荷或单一接触区预算分配，防止重复使用整轮 Jn。
4. 初版仅对轮面和可行驶表面关闭默认切向摩擦，保留法向求解。每个完整小步后读 Jn，做受限切向冲量修正，验证与轴约束的滞后、静摩擦漂移和下一步反作用。这种分步近似不能宣称已实现同次迭代耦合。若误差过大，验证自定义约束参与迭代并共享法向限幅的维护成本，必要时改用显式滚子或转评 Jolt。禁止同时施加原生全摩擦和完整自定义牵引。
5. 各轮扭矩来自各自 FTC 命令、实际转速、传动和供电，轮载由刚体求解。合力决定平移，作用臂叉乘各轮力决定偏航。不能平均分配总载荷，也不能由期望速度反写车身。以旧轮序和统一后的正向轴速为基准，前进 ++++、左移 −++−、对称布局逆时针 −−++，斜行组合可使一对轮接近零。再测单轮悬空、滚子装反、一侧低摩擦、制动及边推边转。旧运动学只提供符号基准。

显式方案为每个滚子建近似凸体和被动轴约束，按实际安装角放在轮毂上，过滤相邻自碰。它能体现接触交替，但增加小刚体、质量比、约束链和求解负担。先对单轮台架比较平均牵引、轮速波动和 CPU 成本，不默认全场启用。

## C　集成方案

### 运行时与部署选择

| 路径 | 判断 |
|---|---|
| 直接给当前 csc 添加 DLL | 排除。稳定包只有 lib/net6.0，.NET Framework 无法靠添加引用或换 C# 编译器获得兼容运行时。 |
| 新建独立 .NET 10 LTS win-x64 物理进程 | **首选验证。** 新 SDK 风格工程用 NuGet PackageReference 引用 BepuPhysics 2.4.0，明确锁定 BepuUtilities 2.4.0 和依赖锁文件。Java 在 advance 内同步请求一次，物理子步留在进程内。代价是额外进程、序列化和生命周期管理。 |
| 将 WPF 升级到现代 .NET 后进程内使用 | 技术上可行，仍须在 Java 回调前完成物理往返。涉及 System.Web.Extensions、XAML 资源、启动器、构建测试和分发回归。只有测出独立宿主不可接受且迁移有其他收益时才考虑。 |

本机只读查询 dotnet --list-sdks 已有 **10.0.405**。参考 [Microsoft 支持周期](https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core)，选择受支持的 .NET 10 宿主消费 net6.0 库，不要求安装旧 .NET 6。两个引擎包均无 runtimes/native 资产，不需要引擎专用 C++ DLL、CUDA 或图形引擎。Windows x64 可作为目标，尚未做加载验证。开发者未来需还原包和相应发布资产，当前评估无需安装任何软件。

建议首次发布用自包含 win-x64 目录，关闭裁剪，保留许可证和运行时文件。终端用户无需另装现代 .NET，但会增加安装体积和运行时安全更新责任。依赖框架发布则需检测对应 x64 Runtime。当前 [Build.ps1](../installer/windows/Build.ps1#L74) 只显式复制既有 EXE、SDL、JAR、许可并 jlink Java，未来要增加物理目录、版本握手、Test-Image.ps1 验证及卸载、升级、离线启动测试。开发启动与安装路径都要可发现宿主。不能只向 .build 放两个 DLL。

### 单一物理状态与步进协议

以下为建议接口，当前项目没有 PhysicsHost。沿用 WPF → JVM 的命令通道。由 JVM 管理子进程并通过专用标准流交换有长度边界的消息，日志走 stderr 且持续排空。启动器负责整个进程树退出保障，避免 Java watchdog 强退遗留孤儿。初期先测简单协议，若编解码占比显著再改二进制。

```text
WPF SimulationRuntime ── step + inputs ──► Java Session
  上一回调 TeamCode → VirtualMotor / Servo → 锁存命令 C[k]
  Java VirtualHardware.advance → Physics Adapter → .NET PhysicsHost
  独占 Simulation → 多个固定小步 → 状态 S[k+1]
  Java 校验并提交 → Encoder / IMU / Pinpoint / Scene → 推进 SDK 时钟
  init_loop / loop / LinearOpMode 读取 S[k+1] 并产生 C[k+1]
WPF ◄── Reply 的不可变状态副本 ── Java Session
```

- **所有权**　Java 拥有 SDK 时间、命令、设备配置和传感器零点。PhysicsHost 独占位姿、速度、轴角、接触与动态物体。WPF 拥有编辑数据和显示。Realistic 模式下，物理接管的电机跳过原一阶积分，禁止 WheelDrive、PlanarDrive、FieldCollision.move 再推进或修正同一车体。未接管设备可保留原模拟并标记。旧模式原样保留，换模式在停止和重置边界进行。
- **事务**　安装世界时发送几何、ID 映射、材料、惯量、Start Pose、配置摘要与协议版本。每步包含 session/epoch、tick、dtNs、配置代号及控制量。返回同一标识、根位姿、速度、连续轴角及角速、赛件状态和采样数据。只在有效完整回复后发布整帧并推进时钟。重复请求返回缓存或拒绝，乱序、跨 reset 和旧模型帧丢弃。超时后若无法确定是否已步进，停止并重建，禁止盲目重发和运行中静默切后端。
- **同步**　保持 20 ms 外步，先比较每步 2、4、8 次完整 Timestep，即 100、200、400 Hz。4 × 5 ms 是试验点。完整步刷新接触，与只增加 solver substeps 或迭代次数分开测。status、暂停、窗口切换和重绘不推进物理。掉速显示实时倍率和积压，禁止可变大步追帧。
- **并发**　Java 于回调边界原子锁存整组命令，异步写入排到下一步。等待 IPC 时不持有设备锁、UI 锁或阻断 interrupt 的锁。物理世界只由宿主仿真线程写，内部工作线程分区收集接触，步末合并。停止走可中断通道，测试 LinearOpMode、阻塞回调、JVM 退出和宿主故障。记录命令、输入、配置、版本和步号，不能承诺跨 CPU 位级一致。
- **重置**　保存的 Start Pose 只用于初始化和显式重置。碰撞编辑在停止态验证新世界，无效则保留旧配置。SDK resetYaw、Pinpoint 重定位、编码器清零仅改测量参考或控制状态，不瞬移车身或把旋转中的物理轮强制清零。

### 渲染和设备映射

保持 X 前、Y 左、Z 上，重力指向 −Z。Java 边界 m ↔ mm，轴角 rad ↔ 度或 ticks，内部用四元数。扩展 Reply 保留旧二维字段，同时携带高度、完整姿态和相对部件角。质心世界变换组合“模型原点在质心系中的固定变换”得到模型根，子件以父逆变换还原局部姿态，按 WPF 行向量次序实现。用单轴 90°、偏心质心、带旋转父节点和镜像件验算。不要重复施加父变换或 WheelVisual 旋转。

在 UI Dispatcher 上只改可变 Transform，沿用现有网格。快照缓冲保留最近两帧，位置线性插值、姿态球面插值、高速轮用展开的连续角插值。允许一帧显示延迟，暂停和 reset 清缓冲，不向 SDK 反馈插值结果。WPF 32 ms 定时器是消费节奏，并非实测帧率。

| 用户连线示例 | 现有身份和命令 | 自动生成的物理行为与反馈 |
|---|---|---|
| shooter0 → 飞轮 | 以 DeviceId、Binding.Id、NodeId 解析硬件名，锁存功率或速度目标。不能仅传 outputs，也不能从名称猜轴。 | 飞轮模板提供轴心、轴向、减速比、转动惯量、阻力与接触材料。若需击球则独立刚体、内部轴约束和球接触。轴速下跌应回到编码器，主视图补通用部件变换。 |
| LeftFront → 左前轮 | 复用 Wheel.BindingId、NodeId、radiusMm、XY 和轮位，校验 SDK REVERSE、机械方向、编码器方向。 | 补 Z、轮轴、手性、质量和减速比，生成独立轮体和内部驱动。打滑时编码器仍量轴，Pinpoint 量车体通过量。 |
| Servo / CRServo → 机构 | 保留 SDK 缩放、方向和未写入状态，跨进程显式发送有效标志。 | 模板定义行程、速率和限矩，普通舵机位置目标与连续舵机速度目标分开。保留 getPosition 的命令语义。 |

必须在 setVelocity 被折算为功率前保留控制意图。用电机转速—扭矩曲线、传动效率、反电动势或实测等效曲线、限流与制动模型得到限矩输出。模拟 RUN_USING_ENCODER、RUN_TO_POSITION 与 BRAKE/FLOAT 时反馈实际轴速、负载和允许误差。只做限速电机时明确模型等级。TPR 要注明对应电机轴还是输出轴，传动比和符号各应用一次。缺失物理参数应提示未标定并限制对应拟真功能，保留原连线和经典模式。

IMU 由姿态与角速度转换到安装系，保留安装校正和零偏。Pinpoint 初期将车身相邻位姿投影成中点航向下的前、左和展开偏航增量，再喂现有 integrate，保留 pod 偏置、计数与 update。进阶按里程轮接地点速度、离地状态和滑移建模，避免重复计算偏置。Scene.observe 的位置来源也要切换，新动态障碍由同一世界查询。SDK 回调一次看到同一 tick 的完整数据。

## D　性能与验证计划

没有本项目 Bepu 的 CPU、内存、步耗时或稳定性实测。下列数字是**拟议负载与验收预算**。当前代码的 20 ms 只定义步长，不能证明实时能力。

| 组别 | 负载与对照 | 回答的问题 |
|---|---|---|
| 基线 | 原 PlanarDrive、空物理宿主往返、纯物理无 UI、Java + WPF 全链路使用相同输入 | 分离 IPC、JIT、用户代码、渲染和求解成本 |
| 机器人 | 四轮 + 车架，逐步加飞轮、赛件，比较等效摩擦与真实滚子 | 接触点、约束和打滑模型代价 |
| 场地 | 真实 BIOBUZZ 布局及 50/200/500 个代理的压力组，动态物体 0/10/50，分别静置与集中碰撞 | 固定体数量、活跃接触、堆叠和睡眠影响 |
| CAD | 同一物理代理下切换简单和复杂外观，再固定外观改变代理精度与三角数 | 分离 WPF 网格成本和碰撞精度成本 |
| 步进与线程 | 100/200/400 Hz，单线程和 2、4 工作线程，分别调求解迭代与 CCD | 找到最小稳定成本，检查 JVM、WPF 被抢占和调度抖动 |
| 耐久 | 连续 2 小时、100 次初始化与停止、反复换模型、暂停恢复、宿主异常退出 | 长期漂移、缓存增长、进程或句柄泄漏、回放偏差 |

每台目标低配机和开发机记录 CPU 型号、核心、内存、电源模式、系统、SDK、包锁、场景摘要。Release x64 固定输入，冷启动单记，建议预热 30 秒、每组至少 3 次各 5 分钟。记录每个完整小步、每个 20 ms 批次、IPC 编解码和等待、Java 回调、UI 帧间隔的 p50/p95/p99/最大值及超时率。区分后台调度等待与实际处理。采集各进程 CPU 时间、工作集、私有字节、GC 分配与暂停、池峰值、线程数、接触数和活跃体数。用 [Simulation.Timestep 的可选 IThreadDispatcher](https://github.com/bepu/bepuphysics2/blob/v2.4.0/BepuPhysics/Simulation.cs) 对照单线程，少量刚体不一定因并行提速。

**初始放行线**　指定参考 TeamCode 和完整场景下，建议物理加宿主往返 p99 ≤ 10 ms，含用户回调的 step 处理 p99 ≤ 20 ms，持续实时倍率 ≥ 0.99，不丢模拟步。同步记录 UI 卡顿和输入延迟，不能靠少画场地达标。耐久测试要求无 NaN、爆炸、持续穿透、死锁或残留进程，重复加载后稳态内存无持续增长。记录静止漂移、落地能量、撞击穿透、轮速与轨迹误差。误差阈值在采集标定集与独立验收集前确定，未提供实车数据前不承诺精度。

## E　许可与分发清单

### 引擎新增依赖的完整闭包

已读 [稳定标签 LICENSE.md](https://github.com/bepu/bepuphysics2/blob/v2.4.0/LICENSE.md) 和 [主分支 LICENSE.md](https://github.com/bepu/bepuphysics2/blob/master/LICENSE.md)，均为 Apache License 2.0。另对 [v2.4.0 递归树](https://api.github.com/repos/bepu/bepuphysics2/git/trees/v2.4.0?recursive=1) 与 master 递归树按 license/notice 查名，均只找到 LICENSE.md。以下为官方 nupkg 目录和 nuspec 的独立核对结果。

| 组件 | 实际资产及依赖 | 许可、署名与证据 |
|---|---|---|
| [BepuPhysics 2.4.0](https://www.nuget.org/packages/BepuPhysics/2.4.0) | lib/net6.0/BepuPhysics.dll 和 XML。依赖 BepuUtilities，version 属性为 2.4.0，表示最低版本，需锁定解析结果。 | Apache-2.0，© Bepu Entertainment LLC，作者 Ross Nordby。[原包](https://api.nuget.org/v3-flatcontainer/bepuphysics/2.4.0/bepuphysics.2.4.0.nupkg) |
| [BepuUtilities 2.4.0](https://www.nuget.org/packages/BepuUtilities/2.4.0) | lib/net6.0/BepuUtilities.dll 和 XML。net6.0 依赖组为空。 | Apache-2.0，© Bepu Entertainment LLC，作者 Ross Nordby。[原包](https://api.nuget.org/v3-flatcontainer/bepuutilities/2.4.0/bepuutilities.2.4.0.nupkg) |

这两个包构成选定版本引擎的全部 NuGet 库依赖。两包都没有独立 LICENSE 或 NOTICE 文本，只有许可证表达式，不能只复制 DLL 后期待用户自行查找条款。示例工程、渲染器、图标及测试工具不随选定库引入。没有将未来宿主运行时算进这两个包。

**闭源和商业化**　按 [Apache 2.0 正文](https://www.apache.org/licenses/LICENSE-2.0) 第 2–4、6–9 条，可免费商用、修改、闭源组合并随安装包再分发源代码或二进制，无须公开 Studio 源码。发布操作如下。

1. 在现有 [THIRD-PARTY.md](../installer/windows/THIRD-PARTY.md) 分列包名、版本、来源、版权及许可，随包附完整 Apache 2.0。已有 [Apache-2.0.txt](../installer/windows/licenses/Apache-2.0.txt) 可在核对全文后共用。自有 EULA 需保留第三方适用条款。
2. 修改上游文件须在改动文件中显著标明变更。分发派生源码要保留适用的版权、专利、商标及归属声明。当前未找到上游 NOTICE，无需凭空创建上游声明。后续版本若提供，须在随附 NOTICE、文档或合适的第三方声明界面提供所需可读归属。
3. 许可没有一般性商标或背书授权，仅作合理来源说明。不要将 BEPU 标志用作 Studio 品牌。贡献者专利授权有范围及专利诉讼终止条件，软件无担保。商业发行前按锁定版本复核。

### 宿主与现有安装包的独立清单

根据 [studio.ps1](../studio.ps1#L183)、[安装脚本](../installer/windows/Build.ps1#L74)、本地许可文件和 .build/lib 的六个 JAR 检查。六个 JAR 内按文件名未发现 license、notice 或 copyright 项，不能据此免除发行义务。以下区分已有项目记录与尚需按发布产物核验的项目。

| 组件 | 许可依据及发行控制 |
|---|---|
| 新增 .NET 10 自包含运行时（拟议） | [dotnet/runtime 许可证](https://github.com/dotnet/runtime/blob/main/LICENSE.TXT) 为 MIT，另有 [第三方声明](https://github.com/dotnet/runtime/blob/main/THIRD-PARTY-NOTICES.TXT)。最终按实际 win-x64 runtime pack、补丁、宿主原生文件和发布清单复核，保留对应许可。不能将整个自包含目录标为 Apache。 |
| 现有 Windows .NET Framework / WPF | 使用系统组件，未见安装脚本复制整个 Framework。沿用系统许可，不把系统 DLL 当作引擎可自由再分发文件。 |
| RobotCore、Hardware、RobotServer API 签名 12.0.0 | [FIRST 本地条款](../installer/windows/licenses/FTC.txt) 含源和二进制声明保留、禁止背书和专利限制，按全文处理。区分适配后的 studio.jar 和原始 SDK。 |
| Pedro Pathing core、revhub 3.0.2 | [BSD-3-Clause](../installer/windows/licenses/PedroPathing.txt)，保留版权、条件、免责和禁止背书条款。 |
| Gson 2.11.0、AOSP 接口 | 安装清单记载 Apache-2.0，保留 Google 等适用署名及许可，发行时复核上游 NOTICE 和签名来源。 |
| ASM 9.8 | [本地 BSD 三条款文本](../installer/windows/licenses/ASM.txt)，随二进制保留声明。 |
| SDL 3.2.28 x64 | 已查看 .build/SDL3-LICENSE.txt，zlib 条款。Build.ps1 随附该文件，继续保留。 |
| jlink Java 镜像 | Build.ps1 由传入的 JDK 生成，保留 java/legal、release 及适用 LICENSE、NOTICE。现有 THIRD-PARTY 明示 Oracle NFTC 无偿分发限制。该条款还要求再分发未修改的程序，需核实 jlink 定制镜像是否符合。若计划收费，必须先按实际厂商、版本和分发安排核对 [Oracle NFTC](https://www.oracle.com/downloads/licenses/no-fee-license.html)，不能依据 Bepu 许可推定整包允许收费。 |

范围限制：尚无新宿主发布目录、锁文件或本次指定的最终 JDK 镜像，故不能出具整包已完成商业合规审核的结论。发布时从实际依赖锁、deps.json、安装目录及 Java 模块生成版本、来源、哈希、许可和 NOTICE 对照清单。赛场 CAD、队伍资源和用户另行引入的 TeamCode 库另核授权。

## F　替代方案

| 维度 | BepuPhysics 2 | Jolt Physics | NVIDIA PhysX | Bullet 3 |
|---|---|---|---|---|
| C# 成本 | 新宿主直接托管调用 | C# 绑定加原生桥 | 需选定绑定或封装 C++ API | BulletSharpPInvoke 加本地库 |
| 刚体 | 三维动态体、惯量、约束 | 三维刚体、约束、车辆 | 三维刚体、关节、车辆 | 刚体、约束、车辆 |
| 碰撞 | 基本体、凸包、复合、网格 | 基本体、凸体、组合、网格 | 基本体、凸体、网格及多形状 | 基本体、凸体、组合、网格 |
| 接触与摩擦 | 默认标量，能读取求解冲量 | 轮胎控制器区分纵向与横向曲线 | 接触修改、目标速度、车辆轮胎扩展 | 接触求解和车辆模型需另检包装层覆盖 |
| 麦轮 | 方向接触或显式滚子 | 可试旋转牵引基底和自定义轮胎约束，须核 C# 接口 | 可试自定义轮胎或接触处理，涉及原生回调 | 可试显式滚子或约束扩展 |
| 性能 | SIMD、可选线程调度 | 原生多核任务 | 原生 CPU 路径 | 原生 CPU 路径 |
| .NET | 2.4.0 为 net6.0 | JoltPhysicsSharp 2.30.0 页面标 net10.0 | 未确认适用于现工程的官方托管包 | 包装层目标框架和 ABI 需锁版核验 |
| 许可 | 两包 Apache-2.0 | 核心及所列 C# 绑定 MIT，原生桥另核 | 仓库根 BSD-3-Clause，当前 physx 子目录另列 Apache-2.0 | 核心 zlib，有例外，包装层单独核查 |
| 维护证据 | 2.5.0-beta.33 有发布，稳定线较旧 | 上游 v5.7.0，绑定独立发布 | 仓库有 ovphysx-0.8.1 发布，不代表 C# 绑定版本 | GitHub Releases 最新标识 3.25，不能由此判定提交停滞 |
| 商业分发 | 两库许可清晰，附运行时清单 | 可商用，携带 MIT 声明和桥接库 | 按所选 SDK、组件及二进制逐项核对 | 核心可商用，排除或审计例外目录和包装层 |

**比较依据与取舍**

- [Jolt 核心与发布](https://github.com/jrouwe/JoltPhysics/releases)、[轮胎源码](https://github.com/jrouwe/JoltPhysics/blob/master/Jolt/Physics/Vehicle/WheeledVehicleController.h)、[核心 MIT](https://github.com/jrouwe/JoltPhysics/blob/master/LICENSE)、[绑定 MIT](https://github.com/amerkoleci/JoltPhysicsSharp/blob/main/LICENSE)、[NuGet](https://www.nuget.org/packages/JoltPhysicsSharp/2.30.0)。若 Bepu 默认接触扩展受阻，这是最值得对测的备选。普通车胎纵横摩擦仍不等于斜滚子接触。
- [PhysX 仓库](https://github.com/NVIDIA-Omniverse/PhysX)、[接触修改接口](https://github.com/NVIDIA-Omniverse/PhysX/blob/main/physx/include/PxContactModifyCallback.h)、[根许可证](https://github.com/NVIDIA-Omniverse/PhysX/blob/main/LICENSE.md)、[子目录许可证](https://github.com/NVIDIA-Omniverse/PhysX/blob/main/physx/LICENSE.md)。已有原生团队或实测显示车辆扩展显著获益时再提高优先级。不得把根许可直接套到全部二进制。
- [Bullet 核心](https://github.com/bulletphysics/bullet3)、[许可例外](https://github.com/bulletphysics/bullet3/blob/master/LICENSE.txt)、[BulletSharpPInvoke](https://github.com/AndresTraks/BulletSharpPInvoke)。保留为原生备选，当前没有证据表明能节省宿主、分发或轮胎开发。
- 以上均未做同机场景测试，不作性能排序。选择 Bepu 的理由是本项目能用 C# 直达求解数据、依赖链短、可复用编辑与渲染，且无须额外维护跨语言原生物理绑定。所有方案仍需处理 JVM 的步进边界。

## G　实施路线与退出条件

以下为后续计划，本次未开始任何阶段。每阶段保留旧模式回归，原始 TeamCode 不作适配性修改。

| 阶段 | 目标和交付 | 验收标准 |
|---|---|---|
| Stage 0　依赖与最小验证 | 独立临时目录验证 net10.0、锁版还原、win-x64 自包含发布、单箱落地和 Java 同步往返。加一个单轮接触冲量读取探针。 | 干净机无额外现代 .NET 也能启动，自包含文件和许可证清单齐全。固定步落地稳定，能分辨法向与切向冲量，重复 tick 不重算，记录空载 IPC 分位数、停止和异常退出。 |
| Stage 1　世界和基础碰撞 | 建立世界生命周期、静态面、动态箱、复合车架、质心偏移及六自由度显示。 | 自由落体与解析轨迹一致到预设数值容差，静置支撑与重量相符，偏心碰撞产生正确方向转动。保存起点不被实时姿态覆盖，reset 可重复。 |
| Stage 2　轮地接触 | 单轮台架扩展到四轮，无动力滑行和外力驱动，内部约束自动生成。 | 轮轴自由度正确，悬空不牵引，低摩擦面滑移增加，水平静置各轮载荷之和与车重一致。记录斜坡漂移、滚阻和接触抖动。 |
| Stage 3　电机与四驱 | 直接连线驱动四独立轴和一个飞轮，加入限矩、减速、反馈模式、制动和联动负载。 | 单轮命令只驱动对应机构，方向与 TPR 测试通过。空载、负载、堵转、BRAKE/FLOAT 结果可区分。飞轮受碰撞减速，未绑定设备不误驱动。 |
| Stage 4　麦轮 | 以方向摩擦实现四轮运动，单轮显式滚子作对照。 | 直行、横移、两条对角线、原地旋转和复合运动方向正确。改变滚子手性与摩擦产生可解释差异，架空、接缝、墙面和单轮低附着测试无虚假牵引。若必须维护引擎私有分支，重审 Jolt。 |
| Stage 5　硬件同步 | 把实际轴角、IMU、Pinpoint、场景探头接入同一物理快照，覆盖迭代式和 LinearOpMode。 | 使用现有 MotionFeedback、SensorProbe 及真实 TeamCode，逐步核对 20 ms 时间戳和读取顺序。轮滑时轴程与里程计分离，重置测量不移动车体，暂停不推进，旧帧不穿越重置。 |
| Stage 6　完整赛场 | 导入固定结构、坡面、通道和动态赛件，验证快速飞轮与赛件、堆叠、运动件和自碰过滤。 | 已知尺寸与通行间隙合格。高速测试矩阵无漏撞，传感器与画面指向同一赛件。旧模式的编辑、模型切换和碰撞测试无回归。 |
| Stage 7　优化与标定 | 执行 D 节矩阵，采集实车质量、轮径、转速、滑行、制动、横移、偏航和外部定位数据，按工况分标定集与留出集。 | 通过延迟及耐久门槛。报告留出集位置 RMSE、航向误差、速度曲线、停止距离与侧滑误差，对照经典模式和重复实车测量。达到预先冻结的精度目标，完成安装、回滚和许可复核后再决定默认启用。 |

**回归入口**　可复用 [WiringRuntimeTest.cs](../desktop/test/WiringRuntimeTest.cs)、[CollisionRuntimeTest.cs](../desktop/test/CollisionRuntimeTest.cs)、[HardwareTest.java](../runtime/test/studio/hardware/HardwareTest.java)、[SensorTest.java](../runtime/test/studio/SensorTest.java)、[MotionFeedback.java](../runtime/fixtures/lifecycle/src/main/java/fixture/MotionFeedback.java) 与 [SensorProbe.java](../runtime/fixtures/configure/src/main/java/fixture/SensorProbe.java)。旧断言用于验证经典路径，拟真路径应验证物理不变量和传感器契约，不能强求两种轨迹逐点相同。

**下一步决策**　仅安排 Stage 0。先证明稳定包能在目标宿主运行、一次 Java 步只提交一次物理状态、求解后的轮载可可靠提取。原型提交测量记录和可复现环境后，再决定是否进入正式集成。若尚无轮胎参数，可先验证方向和守恒，不以无依据的默认值宣称达到实车精度。
