# Physics Stage 1 · 刚体、碰撞与 WPF 同步验收

2027-01-01 · Windows x64 · 仓库基线 `d6e87fc` · .NET SDK 10.0.405 · Runtime 10.0.16 · BepuPhysics / BepuUtilities 2.4.0

**结论**　独立台架已跑通刚体求解、碰撞事件、WPF 显示、调试和配置恢复。正式机器人继续由原 Java 路径控制。100 个活跃箱体的平均步耗时为 0.364 ms，50 箱组有两步完成时已过下一截止时间。当前数据只支持继续做底盘台架实验，不能作为整车硬实时承诺。

## 运行入口

在仓库根目录双击 [Physics Playground.cmd](../Physics%20Playground.cmd)，或运行已生成的 `.build\PhysicsPlayground.exe`。入口脚本在缺少二进制时调用构建工具。修改源码后请按下方命令重新构建。保留整个 PhysicsHost 输出目录和现有路径关系。当前为开发机框架依赖版，未加入安装程序。

启动后自动播放。点击「暂停」冻结世界，「单步」推进 5 ms 后保持暂停，「重置」回到初始姿态并暂停，点击「继续」从头观察。右侧可以分别开关碰撞形状、轴对齐包围盒、接触点、接触法向和刚体质心。下方读数为球的质心高度、线速和角速大小。

### 实际运行截图

以下 PNG 均由运行中的 .NET Framework WPF 窗口在暂停后通过 RenderTargetBitmap 截取。每张图对应一次真实宿主回包，截取前检查每个 Media3D 根变换的位置和旋转后 X 轴。截图覆盖窗口内容区，不含系统标题栏。

**第 56 步，0.280 s。** 黄色方块仍在空中，橙球接近坡面，红蓝两箱相向运动。冷启动采样窗口记录到 86.4 Hz。

![自由落体和对向运动](stage1-physics/playground.png)

**第 309 步，1.545 s。** 球的角速度为 10.50 rad/s。青色实线表示碰撞形状，蓝色虚线表示轴对齐包围盒，黄点表示接触，粉色箭头表示 B 到 A 的法向，白点表示质心。接触点总数 25。

![坡面滚动与五个调试图层](stage1-physics/contacts.png)

**第 449 步，2.245 s。** 球撞到方块塔，塔身倾斜。前排黄色方块已落地。

![球撞击方块塔](stage1-physics/impact.png)

## 基线与实施范围

先读 [选型报告](BEPUPHYSICS_EVALUATION.md) 和 [Stage 0 验证](STAGE0_PHYSICS_VALIDATION.md)，再对照实际代码、NuGet 包 XML、构建和测试。选型报告描述了更早的状态。现有工程已包含独立宿主、精确锁定的两个包、5 ms 时钟和 v1 管道。原 `PhysicsWorld` 构造固定地面和 1 至 100 个同尺寸箱体，`ContactProbe` 仅能解释一对动态体与静态体的凸接触。保留这条测试基线和管道协议。Stage 1 场景只实例化 `RigidWorld`，没有同时运行两套求解。

Stage 0 在开发前和最终复查中均通过自由落体、盒地碰撞、接触数据和时钟断言。第 120 步发生明显减速，最大瞬时穿透 8.07282 mm，静止支撑力 19.620001 N。沙箱内首次连接命名管道被拒绝，保留 CurrentUserOnly 并在允许访问的环境复跑通过。最后一次 ipc-test 的 step 往返共 2,000 次，平均 335.078 μs、P95 616.600 μs、最大 2,085.400 μs。250 个定时周期为 49.9944 Hz，验证错误、顺序、断开重连和退出。这些是 Stage 0 数据，Playground 使用独立的标准流。

## 物理架构

### A · 世界与生命周期

- `RigidWorld` 由宿主单线程持有 Simulation、BufferPool、对象字典和碰撞缓存。固定步长由构造参数决定，默认 0.005 s，重力默认 (0, 0, −9.81) m/s²。Z 向上，长度 m、质量 kg、角速度 rad/s。每次调用执行一个完整 Bepu Timestep，8 次速度迭代，1 个求解子步。保持清醒以连续采集接触。
- 字符串 ID 区分大小写。一物体一个根碰撞体，复合子件归根所有。重复 ID 在分配形状前拒绝。删除先清理接触身份，移除 Body 或 Static，再用 `RecursivelyRemoveAndDispose` 回收独占形状和子资源。Dispose 释放 Simulation 并清空池。
- 暂停时 Step 不推进。Reset 从当前已注册的定义重建世界，步号归零，Epoch 递增，旧接触和插值缓存失效。步进异常进入 Faulted，阻断继续步进，重置可恢复。已通过速度溢出后的恢复测试。客户进程有 5 s 读超时，宿主异常时可按重置重新连接。未专项注入宿主崩溃验证重连按钮。

### B · 刚体与质心

- `BodySpec.Type` 区分 Dynamic、Kinematic、Static。动态体用 Bepu 质量与局部逆惯量，运动学体允许指定速度，静态体拒绝速度。所有动态体的位姿都由 Bepu 产生。
- Position 是模型原点。引擎中心为 Position 加旋转后的 CenterOfMass，读回时逆向扣除。LinearVelocity 是质心速度。Inertia 可提供相对质心、沿模型轴的三个主惯量，单位 kg·m²。省略时使用原生几何惯量，复合体按子件均分质量。使用 BepuUtilities 的 RotationSandwich 将各子件逆惯量转入复合体坐标系，再用 CompoundBuilder 在指定质心处组合。偏心模型应提供真实质心和质量分布。
- ApplyForce / ApplyTorque 为一个固定步提供 FΔt / τΔt，持续作用需逐步调用。ApplyImpulse 支持相对质心的世界坐标力臂。ApplyAngularImpulse、SetLinearVelocity、SetAngularVelocity 直接作用于 Bepu BodyReference。重力启用的动态体在预测接触前施加一次 mgΔt。

### C · 形状与碰撞代理

| 配置 | Bepu 2.4 实现与尺寸 |
|---|---|
| Box | Box，Size 为 XYZ 全尺寸 |
| Sphere | Sphere，Size.X 为直径 |
| Capsule | Capsule，Size.X 为直径，Size.Z 为含两端的总高 |
| Cylinder | 原生 Cylinder，Size.X 为直径，Size.Z 为高度。与 Capsule 一样，将原生局部 Y 轴转至 Studio 局部 Z 轴 |
| ConvexHull | 原生 ConvexHull，4 至 256 个非共面本地点，补回引擎重心偏移 |
| StaticMesh | 原生 Mesh，只允许静态根。Points 每三点一面，从碰撞侧看采用顺时针绕序。拒绝退化三角形 |
| Compound | 原生 Compound，1 至 128 个凸子件，使用局部 Offset 和 Rotation。单个偏移或旋转凸体也可由这个路径处理 |

网格和凸包使用米制顶点，尺寸来自点集。静态网格偏移直接烘焙到三角形。此入口仅接受显式代理，未将视觉 CAD 网格自动接入动态求解。

### D · 接触、过滤与反弹

`INarrowPhaseCallbacks` 先按运动类型、启用标志和双向 Group / Mask 位掩码过滤。复合体在子件回调中解析覆盖值。SetCollision 可在步间切换根碰撞及组掩码，无需重建刚体。打包句柄包含运动类别，避免静态 0 与动态 0 混淆。

从最终流形的 GetContact 读取相对 A 的偏移、法向和深度，叠加求解前 A 的世界位置。忽略间隙大于 0.1 mm 的预测点。按无序对象 ID 对记录最深点，用前后两步的集合差产生 Enter、Stay、Exit。Events 保留当前步事件，删除时立即追加 Exit。ContactsNow 保留所有有效点，用于调试。接触数按点计，不能用来推断法向载荷。

摩擦取两体几何平均。凸流形对共享切向约束按接触点数换算，四点平面和斜坡测试验证减速。非凸流形不做倍率调整。Bepu 2.4 的 PairMaterialProperties 没有独立牛顿恢复系数。这里取两体 Restitution 的较大值 r，映射为 SpringSettings(30−20r, 1−0.99r) 及最大恢复速度 2+12r。实测可控制反弹强弱。**r 是材料调节值，不能作为精确反弹速度比。**

### E–G · 状态传输、渲染和诊断

`PhysicsPlayground.exe` 的后台线程启动 `PhysicsHost.exe playground`，在重定向标准流中串行交换命令和逐行 JSON。run 按宿主单调时钟推进四个物理步，pause 只取状态，step 推进一个物理步，reset 重建。超出 20 个步长的积压会重新对齐墙钟，不放大 dt。一个请求只有一个回包，UI 线程不等待进程或 I/O。正式 Java Runtime、PlanarDrive 和 FTC 设备代码保持原有所有权。

PhysicsAdapter 按 ID 映射，原子发布前后快照。CompositionTarget.Rendering 在 UI 线程上更新 MatrixTransform3D，位置线性插值、四元数走最短弧 Slerp，时间按相邻步号差计算，限制在两帧之间。暂停、单步和重置直接应用最新状态。显示可滞后约一个快照间隔，结果不会反馈到求解器。

运行面板报告非静态刚体数、静态体数、根碰撞体数、接触点数、状态、实测 Hz、最近一批每步平均墙钟耗时及进程 CPU ms/s。频率和 CPU 采用至少 0.5 秒的窗口，含宿主序列化、等待和预热影响，暂停时保留上次采样。AABB 来自 Shapes.UpdateBounds，接触点和质心按宿主采样帧投影，碰撞轮廓跟随显示姿态。运动中调试标记可能比插值画面早一帧，暂停后可对齐检查。图层开关只改变 WPF 绘图。

### H · 配置存储

SceneFile 使用独立 JSON v1，保存 Version、Dt、Gravity 和 Objects。每个对象包含 Id、Type、Mass、CenterOfMass、Inertia、初始位置与旋转、速度、重力开关、碰撞开关、摩擦、反弹、分组、掩码及 Collider 树。旋转采用 XYZW 四元数。默认 1 kg、单位立方体、单位旋转、摩擦 0.7、重力与碰撞开启。缺省惯量按形状重算。版本不兼容、未知或重复字段和非法对象会报告错误。载入构造独立世界，失败时释放候选资源。

`Save(stream)` 保存初始定义，`Save(stream, true)` 将当前位姿和速度作为新起点。存档没有缓存求解器历史。命令行导出使用 FileMode.CreateNew，拒绝覆盖已有文件。没有改写 Robot Profile 或模型存储格式。

## 验收记录

| 测试 | 结果及复核方法 |
|---|---|
| 1 · 重力 | 通过。2 m 静止释放，100 步后 z = 0.761487 m，vz = −4.905000 m/s。相对连续解析解误差 0.012263 m，符合固定步积分误差 |
| 2 · 静态碰撞 | 通过。1 m 盒体在 600 步后中心 z = 0.499724 m，4 点接触，后半段高度误差小于 1 mm。验证接触法向、位置、离开、删除和句柄复用 |
| 3 · 动态碰撞 | 通过。等质量箱体初速 2 和 0 m/s，150 步后分别为 0.93462 和 1.06538 m/s，速度之和保留至 0.001 m/s 以内。球体从 1.5 m 释放，反弹参数 0 / 0.95 的最大向上速度分别为 0.2721 / 2.1898 m/s |
| 4 · 摩擦 | 通过。初速 2 m/s，水平面 1 s 后，摩擦 0 仍为 2.0000 m/s，摩擦 0.6 时绝对速度小于 0.01 m/s |
| 5 · 斜坡 | 通过。坡角 0.3 rad，1 s 后无摩擦时 vx = 2.7696 m/s，摩擦 0.12 时 vx = 1.6952 m/s。与 g(sinθ−μcosθ)cosθ 相差小于 0.005 m/s，法向高度误差小于 5 mm。演示球有实际角速度并撞塔 |
| 6 · 渲染同步 | 通过已测路径。真实宿主以 1 m/s 平移、π rad/s 绕 Z 旋转。局部点 (1,0,0) 的 Media3D 中点为 (0.957107,0.707107,0)，终点为 (0.500000,1.000000,0)，重置回单位变换。实际窗口校验暂停、单步、继续、重置、计数和五层绘制。另一次复跑中下坡 32 个画面样本无 X 倒退。未做长期帧间隔或主观流畅度验收 |
| 7 · 持久化 | 通过。带中文 ID、偏移、旋转、禁用子件、非默认质量、惯量和分组的复合体保存当前状态，加载再保存逐字节相同。继续 150 步后位置差小于 1 mm 且有接触。默认值、错误版本和字段检查通过。另用磁盘导出读回 10 个对象并运行 300 步 |
| 8 · 性能 | 完成 3 × 3,000 个计时步，详见下表 |
| 9 · 回归 | `studio.ps1 -Mode Test` 退出 0，日志 140 条 PASS。含真实广州 25787 工程的 go A/B。`-Mode Build` 生成根启动器及 .build/Studio.exe。使用隔离配置启动 Studio.exe，标题 FTC Digital Twin Studio，窗口响应正常，关闭退出 0 |

**补充验证**　50 次重置和重新注册、非法惯量与重复 ID 拒绝、速度溢出 fault → reset、静态与运动学操作限制、重力关闭、偏心冲量、力、扭矩、角冲量和速度设置均通过。六类可移动形状在静态三角网上落地两轮，逐个删除再建。2 kg、直径 1 m 的圆柱绕 Z 施加 1 N·m·s 角冲量，轴向角速度达到 4 rad/s，容差 0.001。关闭、切换掩码、恢复碰撞及复合子件过滤通过。

**测试中修正的问题**　初版旋转只作用于子形状，圆柱轴向角速度错误地为 1.2631578 rad/s，补上子惯量坐标变换后通过。四点凸接触未换算摩擦时，水平粗糙面 1 s 后仍有 0.5285 m/s，换算后按斜坡解析值再次核对。首次 WPF 联调的序列化选项遗漏只读版本和步号，修正后用跨进程测试覆盖。

### 性能实测

Release win-x64，18 个逻辑处理器，Stopwatch 10 MHz。Stage 1 世界，单线程，禁用休眠，边长 0.5 m、质量 2 kg 的独立箱体，中心间距 1 m，同一固定地面。每组先快速预热 600 步，再定时预热 200 步，随后按 200 Hz 采样 15 秒。结束时逐箱校验接触身份和中心高度。每步计时包含刚体遍历、重力、求解、状态有效性检查及碰撞事件，不含等待、IPC、调试几何或 WPF 绘图。P95、P99 取最近秩。

| 动态体数 | 平均 μs | P95 μs | P99 μs | 最大 μs | 实测 Hz | CPU 单核 / 整机 | 工作集 / 私有 MiB | 完成时已过下一截止时间 |
|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| 10 | 95.741 | 151.900 | 301.900 | 2154.100 | 199.9941 | 0.312% / 0.017% | 40.42 / 19.93 | 0 |
| 50 | 230.910 | 369.100 | 901.900 | 5292.800 | 199.9950 | 3.542% / 0.197% | 39.96 / 19.38 | 2 |
| 100 | 364.455 | 629.800 | 834.300 | 3950.700 | 199.9954 | 9.583% / 0.532% | 40.71 / 19.78 | 0 |

CPU 单核比例取进程 TotalProcessorTime 增量除以采样墙钟时间，整机比例再除以 18。短窗口受系统 CPU 记账粒度影响。内存是进程组末快照，包含先前分组保留的堆，不能解释为峰值或单箱成本。10、50、100 箱的最大完成延迟分别为 3.290、5.852、4.134 ms，包含调度唤醒。未把偶发峰值归因于特定原因。

### 原项目与 TeamCode

- 使用现有 `runtime/fixtures/lifecycle` 及额外 `1BIOBUZZ_25787-master` 工程、`config/robots/default/BioBuzz_Config JSON 1.json`。原版 `org.firstinspires.ftc.teamcode.teleop.go` 在桌面 FTC Runtime 中完成编译、INIT、START、10 个输入 tick 和 STOP。未绑定时 lf 功率 0.600、编码器 162，底盘位姿为零。绑定四轮后均为 162.1702°，X = 135.859406 mm，Y 和 heading 为零。缺一绑定时底盘保持静止，反转编码器只改变反馈。
- 原有脚本覆盖 PlanarDrive 前进、横移、转向、坡面和碰撞反馈，IMU、Pinpoint，直接硬件连线与持久 ID，Robot Profile 保存重开和 XML，模型与 CAD，输入路由、SDK 手柄、Telemetry 和回放。虚拟 SDL3 和键盘测试不代表实体手柄验收。TeamCode 源码和 Java Runtime 未修改。
- 原脚本出现 Java 弃用提示及 FieldCache 写入权限警告，场地 13 个模块仍完成解码和窗口加载。正式窗口单独启动时出现系统安全提示，随后启动检查返回成功，未操作安全对话框或改变系统设置。没有执行 Android APK 构建、安装包发布或实车试验。
- 本机原始记录位于 `.build/physics-check/benchmark.log` 和 `.build/physics-check/regression.log`，构建目录按仓库规则忽略。图像已另存于本文相邻目录。

## 文件清单

按本次开始时的工作区列出，Stage 0 的未跟踪文件和既有许可改动不计为本次新增。

| 操作 | 文件 | 职责 |
|---|---|---|
| 修改 | `PhysicsHost/Program.cs`、`PhysicsHost/Diagnostics/PhysicsDiagnostics.cs` | 新命令、复用原时钟与统计、验证 Stage 1 活跃碰撞 |
| 新增 | `PhysicsHost/Physics/RigidWorld.cs`、`RigidBodies.cs` | 生命周期、定义、施力、速度、读回和包围盒 |
| 新增 | `PhysicsHost/Physics/Colliders.cs`、`Collisions.cs` | 原生代理、组合惯量、过滤、接触与事件 |
| 新增 | `PhysicsHost/Physics/PlaygroundScene.cs`、`SceneFile.cs` | 场景构造与配置存取 |
| 新增 | `PhysicsHost/Communication/RenderStream.cs`、`PhysicsHost/Diagnostics/WorldMeter.cs` | 独立显示协议、步进与采样 |
| 新增 | `PhysicsHost/Tests/Stage1Tests.cs`、`ColliderTests.cs`、`ResponseTests.cs`、`SceneTests.cs` | 模块断言 |
| 修改 | `desktop/RobotScene.cs`、`desktop/build.ps1` | 增加冻结网格访问入口和独立 -Playground 构建分支 |
| 新增 | `desktop/physics/PhysicsClient.cs`、`PhysicsAdapter.cs`、`PhysicsDebug.cs` | 后台进程、快照发布、变换、调试层 |
| 新增 | `desktop/physics/Playground.cs`、`Playground.xaml`、`PlaygroundView.cs`、`PlaygroundCheck.cs` | 程序入口、窗口、渲染与窗口自检 |
| 新增 | `Physics Playground.cmd`、`docs/STAGE1_PHYSICS_COMPLETION.md`、`docs/stage1-physics/{playground,contacts,impact}.png` | 开发机入口、报告、三张实际截图 |

## 复现

PowerShell 在仓库根目录运行。已有 Stage 0 的锁定依赖和 obj 资产时可跳过还原。需要 Windows 桌面、.NET 10 x64、原 Studio 的 Framework 编译器和 WPF 组件。外部工程的两个环境变量仅供本次实际队伍测试使用。

```powershell
dotnet restore .\PhysicsHost --locked-mode
dotnet build .\PhysicsHost -c Release --no-restore -p:UseSharedCompilation=false
$exe = '.\PhysicsHost\bin\Release\net10.0\win-x64\PhysicsHost.exe'
& $exe test
& $exe ipc-test
& $exe stage1-test
& $exe stage1-benchmark 15
.\desktop\build.ps1 -Playground
.\.build\PhysicsPlayground.exe --test
.\.build\PhysicsPlayground.exe --capture .build/physics-check/replay
$scene = ".build\scene-$([guid]::NewGuid()).json"
& $exe scene-export $scene
& $exe scene-run $scene 300
.\.build\PhysicsPlayground.exe
```

```powershell
$env:FTC_STAGE3_PROJECT = 'C:\Users\38634\Desktop\Miles\java\FTC\25787-guangzhou1\1BIOBUZZ_25787-master'
$env:FTC_STAGE3_CONFIG = (Resolve-Path 'config\robots\default\BioBuzz_Config JSON 1.json').Path
.\studio.ps1 -Mode Build -Jdk D:\AndroidStudio\jbr -AndroidSdk D:\AndroidStudio-SDK
.\studio.ps1 -Mode Test -Project runtime/fixtures/lifecycle -Jdk D:\AndroidStudio\jbr -AndroidSdk D:\AndroidStudio-SDK
```

## 边界和 Stage 2 建议

1. 通用同步接口按 ID 驱动任意已绑定根变换。独立窗口只提供内置场景，当前形状轮廓覆盖该场景的盒、球。其他代理通过宿主和数值测试验证。自定义 JSON 由 scene-run 加载，未提供通用 CAD 物理导入或所有代理的可视化编辑。当前配置支持对角主惯量，未提供任意完整惯量张量输入。
2. 下一步先建立单轮台架，测轴向惯量、载荷、滑移、驱动和制动。多接触力应从求解约束冲量验证，不能直接复用单盒探针。定量反弹需要在多种入射速度下标定。测试高速薄壁穿透、复杂堆叠、休眠唤醒和低配机长时间性能。
3. 再在 Java 的 20 ms 步边界试验独立宿主调用，明确 tick、epoch、超时和故障恢复。接管对象的状态只由 PhysicsHost 推进，验证带真实 TeamCode 的传感器和编码器反馈后再考虑切换默认后端。
4. 本阶段未加入麦克纳姆方向摩擦、四轮驱动动力学、电机力矩耦合、轮地专用约束、完整赛场、Shooter / Intake 物理、复杂机构联动或可见 Joint 编辑器。实车标定、干净机器离线发布和安装验证仍待后续安排。
