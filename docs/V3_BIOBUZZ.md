# V3 第一阶段 · BIOBUZZ

## 操作

通过项目根目录的 `FTC Digital Twin Studio.exe` 或 `Studio.cmd` 启动。旧实例已运行时，启动器会激活旧窗口。关闭旧窗口后再启动新版。默认沿用原 Workspace、激活配置和输入映射。原始空配置没有底盘，界面不会自行驱动机器人。

| 顶部模式 | Tab 收起面板 | Tab 显示面板 |
| --- | --- | --- |
| Driver Station（默认） | 全宽场地、程序操作栏、双手柄 | 驾驶站覆盖整个应用客户区，保留同一场地和手柄面板 |
| Output Monitor | 全宽场地、程序操作栏、双手柄 | 在同一全屏半透明面板内显示硬件和程序遥测 |

左上角按钮显示当前模式。点击切换模式并打开对应面板。Tab 与显隐按钮只控制浮层。无修改键的 Tab 在可编辑控件、选择弹窗、下拉框、配置页及失焦期间让给原有输入逻辑。若自定义键位已占用 Tab，请使用显隐按钮。配置编辑沿用原有 STOP 后进入的行为。无需退出 OpMode 即可切换视图。左键拖动旋转、右键拖动平移、滚轮缩放，俯视和全场可重置相机。

要复现运动测试，在仓库根目录使用 `Studio.cmd -Mode Desktop -Project runtime\fixtures\lifecycle -Config runtime\test\motion.json`。选择该测试工程的「Motion feedback」，执行 INIT 和 START。此测试使用仓库独立的运动测试配置。它没有校准广州实车。STOP 结束运行。不要把测试配置作为比赛配置保存。

## 运行与显示

* `desktop/SimulationRuntime.cs` 在后台独占一个 RuntimeClient 的 JSONL 命令流。INIT 与 START 后按 Java 固定步长请求 step，暂停和手动调试时仅轮询 status。显式命令等待在途帧完成。渲染可跳过旧帧，原始回放仍由 RuntimeClient 逐帧记录。后台故障和终止帧传给界面。慢回调会降低实时速度。
* Java 的 Session、DesktopPlatform、VirtualHardware、PlanarDrive、IMU、Pinpoint、LinearOpMode 和 SDK 适配没有改动。每步推进 20 ms 仿真时间。启动和空闲时场景保持加载，程序尚未 INIT 时不虚增 tick。仅显式重载工程、重连或关闭应用会释放当前 Java 会话。INIT、STOP、RESET 和激活配置保留各自原有语义。
* `desktop/Studio.cs` 只消费后台最新帧并发送操作命令。`InputRouter.cs` 在同一把锁下发布和读取两路输入快照。`Gamepads.cs` 保留 WPF/SDL 轮询线程及失焦清零，`Dashboard.cs` 同步移交传感器输入。界面线程阻塞时后台继续用最近一次输入，新的键盘与 SDL 采样要等界面恢复。
* `desktop/FieldAsset.cs` 在后台读入分块缓存，保留 float32 顶点，逐批使用 uint16 索引，冻结后在进程内共享。详见[启动崩溃与缓存验收](V3_FIELD_LOADING.md)。`SimulationViewport.cs` 每窗口建立一个相机、场地和示意底盘。底盘变换只读取 Java 的 xMm、yMm、headingRad。无位姿时显示原点标记。没有实车模型、刚体求解、摩擦或接触响应，静态碰撞资产尚未连接仿真。光学传感器仍读取原配置的 Scene，不会探测 GLB。
* `desktop/Main.xaml` 和 `DriverStation.cs` 负责布局和显隐，保留原有 OpMode 选择、配置、诊断、错误记录和遥测。`installer/windows/Build.ps1` 同步复制运行所需的资源。此阶段不重发安装包。

## 场地来源与坐标

资源根目录为 `assets/fields/biobuzz_2026_2027`。源文件是用户提供的 `field-cad-step.step`，STEP AP242，Onshape 导出，根装配为 am-5850 BIOBUZZ。源哈希见 `config/import_report.json`。原件保持在项目外。源文件使用米，Open CASCADE 按毫米输出，glTF 使用米和 Y 向上。Studio 采用地垫顶面中心为原点，X、Y、Z 对应 CAD 的 X、−Z、Y。这个原点用于显示，未与实车起点配准。

* `visual/field.glb` 为完整视觉网格，`visual/viewport.glb` 为轻量版本。Blender 导出时调用 `pack_field.py`，由后者生成 `visual/runtime/*.mesh.gz` 和 `config/runtime_index.json`。两套 GLB 保留顶层 95 组与 993 个零件实例，组内较深层装配已扁平化。变换已烘焙在顶点中。使用 CAD 零件基色，侧玻璃加透明度。细节简化可能影响小孔、圆弧和薄壁。
* `config/field_config.json` 中的位置为各组包围盒中心。地板、玻璃、导轨、整套装配分别量取。地垫外包为 3585.7078 × 3585.7078 mm，整套装配含场外胶带，宽 6383.02 mm。数字来自三角化顶点，仅表示 CAD 几何范围。
* `collision/field.glb` 与 `collision/boxes.json` 记录同一套静态简化盒体。底板取 36 块软垫总外包，围栏取各玻璃、导轨和角铰链外包。立柱按高度切片，其他主体按零件近似。盒体会填平局部空隙，未实现花粉、花蜜、活动目标和紧固件的独立动力学。

## 复现与验收

使用 Node.js、occt-import-js 0.0.23、Blender 5.3 和带 NumPy 的 Python。只需开发时使用。以下命令使用本次转换已放在 .build 下的 OCCT 文件，在其他环境安装相同版本的 npm 包后可以省略 read_step.cjs 最后一个参数。

```powershell
$dir = 'assets/fields/biobuzz_2026_2027/blender'
$source = "$HOME\Desktop\FTC - DTS\field-cad-step.step"
New-Item -ItemType Directory -Force .build/cad
node --max-old-space-size=6200 "$dir/read_step.cjs" $source .build/cad/field .build/cad/package/dist/occt-import-js.js
D:\Blender\blender.exe -b --factory-startup --python-exit-code 1 --python "$dir/build_field.py" -- .build/cad/field $source
python "$dir/verify_field.py" .build/cad/field.json
.\Studio.cmd -Mode Build
.\Studio.cmd -Mode Test
```

`verify_field.py` 从两套 GLB 的实际索引重算实例边界，对照 OCCT 结果，检查层级、尺寸、坐标轴和独立碰撞资源，并按模块和材质逐三角形核对解压后的缓存坐标。误差阈值 0.002 mm 用于核对导出前后的浮点数据，不能代表实物精度。`desktop/test/Smoke.cs` 用真实 WPF 控件和 Java 子进程检查全窗口覆盖、相机、Tab 路由与连按、搜索框保护、重复切换、界面线程阻塞、时间、编码器、IMU、Pinpoint、暂停、单步和回放。离屏截图在 `.build/desktop-check`。实物手柄、中文输入法、显示缩放和持续长时间负载需在目标电脑上确认。
