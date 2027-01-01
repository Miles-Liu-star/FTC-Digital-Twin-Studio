# Physics Stage 2 · 默认机器人麦克纳姆轮与底盘动力学

2027-01-01 · Windows x64 · 基线 `8931ac8` · .NET 10 / BepuPhysics 2.4.0 · WPF / Java 17

**已替换当前默认机器人四个轮块，保留原节点、车身、硬件连线和驱动开关。** Bepu 台架完成单轮、四轮底盘、落地、方向性响应及安装检查。方向性摩擦为 **Prototype**。正式 OpMode 仍用 Java，未接管 TeleOp。初始同侧同型号表实测失败，采用用户指定的最终俯视判据修正了两个后轮。

## 从哪里查看

- 正式 Studio → 机器人模型 → 默认机器人 → 编辑。选择轮子可查型号、CAD 来源、角度、轴向、轮径和宽度，调整型号、旋转、转向、质量、惯量、摩擦及滚阻。接触按钮把草稿快照交给独立 PhysicsHost 静置 200 步，显示该轮第 1 秒载荷。修改后重新采样。车身属性可改质量、质心和主惯量。运动中的实时状态看 Playground。
- 双击 [Physics Playground.cmd](../Physics%20Playground.cmd)，顶部保留 Stage 1，另有 A 单轮、B 默认机器人、C 四轮接触、D 俯视检查。修改抬高量或角速度后点「应用」重建初始条件。E 的暂停、继续、重置、5 ms 单步和五层调试由各场景共享。建议用抬高 60 mm、初速 12 rad/s 观察释放和着地。重置后暂停，首步之前没有求解载荷。
- 开发版需保留 `.build`、`PhysicsHost/bin/Release/net10.0/win-x64`、仓库配置目录的相对位置。未更新安装包。

## 默认模型和安装

同一 WPF 摄像机、同一 RobotScene 渲染路径。左图读取迁移前模型备份，右图读取重开的当前模型。保留 370 × 310 × 120 mm 车身和两个白色标记，模型共 8 个节点（含根）、7 个场地碰撞代理。

| 原模型 | 新模型 |
|---|---|
| ![原四个轮块](stage2-physics/before.png) | ![原位替换后的 CAD 轮组](stage2-physics/after.png) |

![俯视实拍，前方朝上，绿线沿每个轮子顶部最高滚子轴](stage2-physics/top.png)

坐标为 X 前、Y 左、Z 上，单位 mm。车身中心 (0,0,96)，局部轮心 Z 由 0 改为 −48，整车轮心 Z 由 96 改为 48，底面名义高度为 0。出厂模板原轮块挂在根下，原 Z 为 72，替换后为 48。两个版本均保留原父子关系。X/Y 沿用原值，轮子内侧到车身约有 6.4 mm 空隙。底盘不缩放，没有新增轴座视觉件。

| 位置 / 原电机 | 保留的部件 ID | 整车轮心 | 归一化后 XYZ 欧拉角 ° | 型号 / 顶部轴线 |
|---|---|---|---|---|
| 左前 lf | `7991027506514f06be295638a59c44ec` | (120,180,48) | (0,0,0) | 3606-0000-0096 左斜 ↖ |
| 左后 lb | `bc2e2dce426a45ba8302661e0b55b723` | (−120,180,48) | (0,0,0) | 3606-0100-0096 右斜 ↙ |
| 右前 rf | `7f42ec31026d457ba67741eb8bfd30fe` | (120,−180,48) | (0,0,180) | 3606-0100-0096 右斜 ↗ |
| 右后 rb | `e4b1ae9640da4a2d81406333318ccf8b` | (−120,−180,48) | (0,0,180) | 3606-0000-0096 左斜 ↘ |

**为什么要交换后轮型号**　[goBILDA 安装图 10-B](https://www.gobilda.com/content/user_manuals/3209-0012-0002_assembly-instructions.min.pdf#page=8) 要求俯视滚子沿四角向外。[系列说明](https://www.gobilda.com/3606-series-mecanum-wheel-left-slant-bearing-supported-rollers-100mm-diameter/) 也解释了同手性轮的对角布置。实测车轮绕轮轴换相位、绕竖轴翻转，均不能把同一手性变成镜像。安装检查对每根实测轴的中心和方向施加实际节点变换，选择最高轴 u，要求轮轴平行 Y、四象限各一轮、ux·uy·x·y > 0。原同侧分配的两个后轮失败，交换后四轮通过。车架长宽不同，X 指四角开向，轴线延长未必精确经过原点。**验收 3 的原型号表与 X 判据无法同时通过。**

## 四份 STEP 的检查结果

原目录 `C:\Users\38634\Desktop\FTC - DTS\3213-3606-0002`。以本地 OCCT 按毫米读取 SolidWorks AP203，绝对弦差设为 0.08 mm，角偏差 0.42 rad。下表的网格为导入器展开后的批次，不能当作独立零件数。全部原件复算 SHA-256 与首次导入一致。[左轮测量 JSON](stage2-physics/0000-measure.json) 和 [右轮测量 JSON](stage2-physics/0100-measure.json) 含文件哈希、坐标基、全部轴心与单位轴向、每根滚子外皮和轴的尺寸。

| STEP 文件 | 导入网格 / 三角面 | CAD 中轮心 mm | 结构和测量 |
|---|---:|---|---|
| 3606-0000-0096 assembly.STEP | 253 / 464,686 | (−49.45409,15.30044,3.21010) | 两侧板、中心件、10 个滚子子装配，顶轴 +45.02325° |
| 3606-0000-0096 joined.STEP | 41 / 335,114 | (0,0,−7.5) | 主体及 40 个独立小网格，宽 37.20537，最大径向 48.14651 |
| 3606-0100-0096 assembly.STEP | 253 / 371,530 | (−8.95656,−4.26747,0.11677) | 两侧板、中心件、10 个滚子子装配，顶轴 −45.02325° |
| 3606-0100-0096 joined.STEP | 41 / 333,392 | (0,0,−7.5) | 主体及 40 个独立小网格，宽 37.19741，最大径向 48.14264 |

- 两份 assembly 各有 32 条 NEXT_ASSEMBLY_USAGE_OCCURRENCE。每个滚子子装配展开为 13 个网格，包括外皮、芯、轴、轴承件、垫片及卡簧。用轴点云主方向寻找两端平面，分别拟合端圆，圆心连线给出轴向。轴长约 49.70，外皮轴向长 41.00，鼓形外皮最大半径约 8.056，轴中心分布半径约 39.944。右轮内部侧板的零件文字仍含 0000，但标为 right slant，实测手性与 0100 右斜一致，型号判断依据为几何。
- 两个中心件外包络约 53.255 × 53.255 × 12，中央最窄圆孔约 Ø14。中心对齐后对应网格顶点最大差 0.026 mm，中心件在网格精度内相符。斜向侧板与装配有差异。未做解析 B-rep 同一性或孔公差检验。
- joined 缺失独立滚子层级。以中心件对齐后两种格式包络各轴差小于 0.01 mm。40 个小网格的包围盒中心距最近实测轴线最大值分别为 0.050 / 0.040 mm，交叉验证了装配方向。测量值含三角化和装配误差，小数位用于复核。采用[厂家标称 Ø96 mm 和 207 g/轮](https://www.gobilda.com/96mm-mecanum-wheel-set-70a-durometer-bearing-supported-rollers/)，原始 CAD 保持 1:1，未将局部径向极值强制缩至 48。
- CAD Z 是轮轴。点先减本文件轮心，取最靠近 CAD +X 的滚子轴心方位 φ ≈ 0.030513°。局部坐标为 (−sinφ·x+cosφ·y, z, cosφ·x+sinφ·y)，毫米转米后再应用上表安装变换。朝前定向的顶部单位轴约为 (0.70682, ±0.70739, −0.00024)。导入 joined 的所有批次，以 0.55 mm 网格聚类减面，去掉塌陷三角形，留下 99,010 / 98,454 面。金属、轮芯及外皮使用显示配色。WPF 按型号共享冻结网格，运行时不需要 STEP 或 Node。

## 物理系统与所有权

**底盘和轮轴**　沿用 RigidWorld 及 SI 单位，Z 向上，重力 9.81 m/s²，固定 5 ms。台架使用 24 次速度迭代。底盘动态 Box 跟随原车身尺寸，质量 8 kg **估算**，初始质心偏移 0。支持 XYZ 偏移、初始位姿、线速度、角速度和对角主惯量。三项全零时由几何估算，默认约 (0.07367, 0.10087, 0.15533) kg·m²。无任意非对角张量输入。白色标记仅随底盘显示。

每轮独立动态刚体，带专用 Y 轴轮体包络、质量、轴向惯量、方向和三项阻力参数。Iyy 估算为 mr²/2 = 0.000238464 kg·m²，横向主惯量按 Iyy/2 + mw²/12 估算。四个 Bepu Hinge 的 A 端偏移为轮心减底盘质心，B 端为轮心，轴向均为 Y。内部禁碰，只与单一静态地面接触。接触和铰链 SpringSettings 分别为 (90,1)、(120,1)。Reset 重建约束并清空接触。单轮 A 为自由轮，无隐藏车架。

**方向性摩擦 · Prototype**　采用方案 A。Bepu 2.4 生成凸流形、求解法向和铰链，轮体材料的普通摩擦设为 0。筛掉有间隙的预测点，仅留 10⁻⁷ m 数值容差。对当步有轮地流形的轮子遍历真实约束，通过 TryExtractSolverContactData 累加该轮法向冲量 Jn。单层地面的碰撞过滤保证每轮只可能有这一对凸接触。载荷为 Jn/dt，离地或无正冲量时没有摩擦。

取轮轴 a、法向 n、前向 f = normalize(a × n)、横向 l = n × f。顶部实测轴 (ux,uy) 绕轮轴半圈到底部，切平面高摩擦轴 h = normalize(ux f − uy l)，低阻允许滚动方向为 n × h。以流形平均点为施力点，计算 v + ω × r 在各轴的滑移，用质量和旋转惯量求有效质量，各自将抵消滑移的冲量限在 ±μJn，默认 μ 分别 0.85、0.035。滚阻角冲量上限 0.012·R·Jn。三项系数均**未经实车标定**。通过 ApplyImpulse 及 ApplyAngularImpulse 改变动量，铰链在下一步将反作用传至底盘。没有写位置来制造运动。该分步近似不与法向约束同步迭代，也没有逐滚子切换、橡胶变形或独立轴承转动。

**数据和控制**　当前模型文件为 `config/robots/default/models/builtin/default.json`，按仓库规则不进 Git。已保存原文件同目录的 `default.json.c50d12e9742f3204a647cb2e9bb2705a53cfef8499ef88d50d0a3a00b63bd093.bak` 并逐字节验证。Robot Profile 独立保存，未写入。节点新增 Wheel / Physics v1，模型清单版本仍为 1。原节点保存安装矩阵来源、绑定和代理，Variant 指向内嵌 CAD 和十根轴线。旧默认模型只对识别出的完整四轮组在加载时升级，正常保存时落盘。一般自定义模型不做推断。

正式 Studio 由 Java 独占运动输出，WPF WheelVisual 按已有节点 ID 绕 Y 旋转，场地收到三个盒与四个 24 边轮体代理。Java 独立运行时的旧默认回退定义保持不变。当前默认模型 Drivetrain.Enabled 原为 false，保持停用。Playground 单独加载同一个默认模型，剥离轮子后将原车身和标记挂到 PhysicsHost 的车身变换，四个轮子各自按物理帧变换。没有 Java 动画写入台架。ShaftTorque 接口预留成对反扭矩，没有接电机电气模型。


## 实际运行记录

均由运行中的 WPF 通过 RenderTargetBitmap 截取。暂停后校验每个刚体的位置和四元数变换，再截取窗口内容。画面文字中的 N 是每个轮的总法向力，rad/s 为相对底盘的轮速，m/s 为高摩擦方向滑移速度。

![单轮，第 140 步，绿色为十根实测滚子轴，青色为碰撞包络](stage2-physics/single.png)

![加载当前默认模型，第 144 步](stage2-physics/robot.png)

![四轮接触，第 144 步，黄点为接触，粉色为法向，橙色为高摩擦方向，蓝色为自由滚动方向](stage2-physics/contact.png)

![模型编辑器在隔离副本上修改左前轮质量和摩擦后的实测载荷](stage2-physics/editor.png)

编辑器截图中的 Stage2 是测试临时目录里的副本。改为 0.23 kg 和 0.72 后左前轮采样 22.26 N，复读值及连线 ID 一致。当前默认模型未写入试验参数。

## 验收与异常记录

| 验收 | 测量或断言 |
|---|---|
| 1 CAD | 通过。分别由端圆轴向、装配阵列及 joined 小件位置验证手性。左右各十根，原始文件哈希一致。 |
| 2 默认模型 | 通过。核对现有模型和出厂模板，四处替换、其余节点原属性、层级、轮位 XY、七个代理及现有四个硬件目标。持久化前后逐项核对。 |
| 3 安装 | 对角 X 通过。初始表的两后轮失败，保留反例测试。编辑器切错型号会显示错误，台架拒绝错误安装。 |
| 4 刚体 | 重力、偏心质心、显式主惯量和角冲量通过。改变质心至 +X 15 mm 后前后轴静载约 48.21 / 38.39 N。 |
| 5 独立轮 | 单轴施加一个物理步的 0.1 N·m 扭矩，第一轮和邻轮角速度不同。重置后再次通过。另逐个转动现有四个绑定节点 31°，其余轮变换与轮心不动。 |
| 6 支撑 | 四轮静置 5,000 步持续承载，共 8 个接触点。读数 86.6009 N，估算总重 8.828 × 9.81 ≈ 86.603 N。编辑器 1 s 采样每轮约 21.65 N。 |
| 7 方向 | 单轮初速 +10 rad/s，首步两种轮 vx 均约 +0.02927 m/s，vy 分别 −0.02698 / +0.02698 m/s。两方向正交。离地后切向冲量为零。四轮初始同速 12 rad/s，0.1 s 后底盘 vx ≈ 0.01632 m/s。 |
| 8 稳定性 | 预热后轮心 z 在 47.75460–47.75463 mm 间，最大轴心约束偏差 0.19119 mm。60 mm 落下、轮速 12 rad/s、质心前移 15 mm，最低轮心 45.883 mm，峰值压入约 2.12 mm，最大轴心偏差 1.754 mm，5 s 后竖直速度绝对值小于 0.001 m/s。 |
| 9 Playground | 真实子进程通过 A–E。各模式校验载荷、暂停、单步、继续和重置。改变初始条件后核对 z = 108 mm、ωy = 12 rad/s。单轮抓地系数 0.85 / 0.12 / 两轴全零时 vx 依次为 0.029271 / 0.005127 / 0 m/s。 |
| 10 回归 | Stage 0 自由落体、碰撞、冲量、时钟与跨进程命名管道通过。Stage 1 刚体、形状、材料、事件、JSON、渲染采样和原 Playground 窗口测试通过。Studio 构建、Java、WPF、配置、输入、编辑器、模型保存重开、场地和回放全套测试退出 0，日志含 142 条 PASS。 |

- 广州 `1BIOBUZZ_25787-master` 原版 `go` 使用真实配置和已保存默认模型，十个 tick 后 lf/lb/rf/rb 目标各 162.170°，原驱动停用，底盘 X 保持 0。原有独立 A/B 测试在启用驱动时前进 135.859406 mm，不能将此作为 Bepu 驱动验证。未修改 Java、TeamCode 或硬件 Profile。
- 首次复用普通物体接触参数时静置压入约 2.51 mm。调整轮地及铰链刚度后得到上表数据。正反转首步法向冲量略有不同，反转 vx 为 −0.028890 m/s，按实际法向载荷归一后验证切向响应反号。首次截图因大地面轮廓改变绘图边界丢失调试层，已裁剪视口并排除整块地面线框。
- 首轮全套回归旧断言仍读 Java 独立运行时的七盒回退文件。改为核对 Java 确认接收的实际顶点，三个盒体误差限 10⁻⁶ mm，四轮 CAD 与名义包络误差限 0.5 mm，另查轮径、宽度、坐标和旋转变换。沙箱命名管道拒绝访问后在允许环境复跑，250 个周期约 199.975 Hz。原有 Java 弃用提示、沙箱 FieldCache 路径过长警告仍在，13 个模块已解码。

## 实时性能与碰撞方案

Release win-x64 单线程。完整四轮台架预热 600 步，再测 5,000 步，计时含 Bepu、铰链、事件、冲量提取和方向响应，不含 IPC、WPF、等待。单步平均 **124.11 μs**，P95 225.50 μs，P99 348.90 μs，最大 1,833.40 μs。此为单次本机数据。

下表单独比较几何成本。四轮同质量、同惯量，静置于同一地面，默认求解设置，无车身、铰链或切向适配器。预热 600 步后测 3,000 步。B 从每个真实滚子外皮取 96 个方向的极点，去重后构建 40 个凸包，作为四个复合刚体的子件。B 仅测碰撞几何，没有实现 40 个可自由转动的滚子。

| 方案 | 平均 / P95 / P99 μs | 平均接触点 | 轮心 z mm | 取舍 |
|---|---|---:|---|---|
| A 连续轮体包络 | 49.02 / 69.30 / 144.60 | 8 | 47.793 | 高度稳定，逐轮载荷归属清晰。省略滚子交接和细小边缘碰撞。实时台架采用 A 加方向响应。 |
| B 每个滚子一个简化凸包 | 179.30 / 256.70 / 408.60 | 16 | 46.604–46.964 | 可描述滚子间隙，有限采样低估局部半径。还需管理逐滚子惯量、轴承、约束和接触归属，完整成本未测。 |

按持久化参数另用标准输入输出实测，初速 12 rad/s，预热 50 次 run，300 次 × 4 步平均 200.04 Hz，往返含定时等待平均 19.996 ms、P95 22.658、P99 24.682、最大 27.700 ms。WPF 启动早期 B/C/D 截图分别为 159.8 / 158.2 / 156.8 Hz。面板显示物理更新频率，不能推断画面帧率或硬实时保证。

## 复现与文件索引

仓库根目录 PowerShell，需 Stage 0/1 原有的编译环境。运行内嵌资源不要求重新转换 CAD。转换和 B 方案比较需要本机 occt-import-js、Node、Python 及 NumPy。

```powershell
$cad = 'C:\Users\38634\Desktop\FTC - DTS\3213-3606-0002'
node tools/WheelCad.cjs $cad .build/wheels .build/cad/package/dist/occt-import-js.js
python tools/WheelMeasure.py .build/wheels .build/wheels
dotnet build PhysicsHost -c Release --no-restore -p:UseSharedCompilation=false
$exe = '.\PhysicsHost\bin\Release\net10.0\win-x64\PhysicsHost.exe'
& $exe test
& $exe ipc-test
& $exe stage1-test
& $exe stage2-test
& $exe stage2-compare .build/wheels
.\desktop\build.ps1 -Playground
$pg = '.\.build\PhysicsPlayground.exe'
& $pg --test
& $pg --capture .build/wheels/stage1
& $pg --stage2 .build/wheels/stage2
$old = 'config/robots/default/models/builtin/default.json.c50d12e9742f3204a647cb2e9bb2705a53cfef8499ef88d50d0a3a00b63bd093.bak'
& $pg --model-check $old .build/wheels/stage2
$env:FTC_STAGE2_DEFAULT = '1'
$env:FTC_STAGE3_PROJECT = 'C:\Users\38634\Desktop\Miles\java\FTC\25787-guangzhou1\1BIOBUZZ_25787-master'
$env:FTC_STAGE3_CONFIG = (Resolve-Path 'config/robots/default/BioBuzz_Config JSON 1.json').Path
.\studio.ps1 -Mode Build -Jdk D:\AndroidStudio\jbr -AndroidSdk D:\AndroidStudio-SDK
.\studio.ps1 -Mode Test -Project runtime/fixtures/lifecycle -Jdk D:\AndroidStudio\jbr -AndroidSdk D:\AndroidStudio-SDK
```

`--model-check` 和 `FTC_STAGE2_DEFAULT=1` 针对此工作区已有四个绑定、车轮挂在车身下且驱动停用的配置。无该配置的机器可直接运行出厂模板和通用测试。实测全套回归日志在本机 `.build/wheels/final.log`。

| 代码 | 负责内容 |
|---|---|
| [WheelCad.cjs](../tools/WheelCad.cjs)、[WheelMeasure.py](../tools/WheelMeasure.py)、desktop/assets/3606-*.gz | STEP 导入、测量、手性守卫、显示资源及对比用凸包 |
| [Mecanum.cs](../desktop/Mecanum.cs)、DefaultRobotTemplate、RobotModel、RobotModelStore、RobotModels、RobotScene、SimulationViewport、CollisionGenerator、desktop/build.ps1 | 默认模型加载、升级、持久化、共享 CAD、独立旋转、碰撞及资源嵌入 |
| [MecanumStand.cs](../desktop/MecanumStand.cs)、[MecanumEditor.cs](../desktop/MecanumEditor.cs)、RobotModelEditor | 草稿和台架共用输入、参数检查及采样 |
| [MecanumRig.cs](../PhysicsHost/Physics/MecanumRig.cs)、[MecanumAdapter.cs](../PhysicsHost/Physics/MecanumAdapter.cs)、RigidWorld、Colliders、SceneFile、Program、RenderStream | 装配、求解、方向冲量、控制和状态。通用 v1 SceneFile 禁止只存散件以免丢失约束 |
| [MecanumView.cs](../desktop/physics/MecanumView.cs)、desktop/physics 下的 Playground、PhysicsClient、PhysicsAdapter、PhysicsDebug | 窗口、状态同步和调试 |
| [Stage2Tests.cs](../PhysicsHost/Tests/Stage2Tests.cs)、MecanumCheck、PlaygroundCheck、Smoke、WiringDefaultTest、WiringDriveTest | 物理、性能、窗口实拍、模型与真实 OpMode 回归 |

## 未完成项及 Stage 3 建议

1. 平地 Prototype 仅支持单一静态地面和标准 Y 轴安装。台架由默认库加载，要求原始车身方向与等比例车轮。碰撞跟随车身尺寸和轮子 CAD 包络，未读取任意手工复合碰撞体。未接入整个场地、多静态面、台阶或外部动态碰撞。轴承仅在 CAD 中可见。
2. 下一步建议实测整车质量、质心、轮组惯量、滑移和滚阻。加入多接触配对、载荷分配、斜坡及高速落地测试，比较联合迭代与当前分步冲量的误差。
3. 用已有部件 ID 将电机扭矩、制动和编码器耦合至 5 ms 物理步。明确 Java 20 ms tick 的唯一位姿来源、重置与断线策略后再切换正式驱动。尚无完整电机、TeleOp、Auto、其他机构或传感器校准，无实车、安装包和低配长时验收。
