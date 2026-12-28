# M1.6 修改前根因分析

基于本次工作区的源代码、外部测试工程、已锁定的 SDK 12.0.0 字节码和修改前的运行记录。以下描述的是修复前的行为。

## 实际执行路径

1. Studio.cmd → studio.ps1 Build-StudioRuntime 从本地缓存校验 RobotCore、Hardware、Gson、ASM，tools/SdkAdapter.java 生成四个类的平台调用覆盖层（时钟、Hub 检测、矩阵）。这里没有 Android RC 服务。WPF desktop/Studio.cs 启动 desktop/RuntimeClient.cs 管理的隔离 JVM。
2. runtime/src/studio/Main.java serve 用 UTF-8 JSON Lines 处理 list、init、start、step、stop。TeamProject.discover 用 javac AST 发现公开、有注解、未 Disabled 的类，load 只在选择后编译依赖树并用独立类加载器实例化。
3. Session.init 读取 激活的配置文件 → hardware/VirtualHardware → 手动写入 SDK HardwareMap。com/qualcomm/robotcore/eventloop/opmode/DesktopServices 注入两个 SDK Gamepad、硬件和 OpModeServices，TelemetryImpl 由 SDK OpModeInternal 构造。Session.callback 调 init、init_loop、start、loop 或 stop，显式或隐式调用 update。step 先推进上次命令的 20 ms 模型，再复制手柄并回调。
4. DesktopServices.refreshUserTelemetry 收到 TelemetryMessage 后仅保留最新字符串列表。Session.snapshot → Main.process → RuntimeClient.Send → Dashboard.Render → Display。Studio.Request 在 START 后才自动发 step，INIT 默认不推进，自动帧约 80 ms 渲染一次。Display 跳过相同文本。无证据表明 UI 生成了演示遥测。

## A · 默认值的多条成因

旧版中，某个 TeleOp 的电机编码器和转速持续变化，但 Pinpoint 未配置，位姿和航向保持初值。另一个 TeleOp 在没有输入变化时持续显示相同的舵机状态。单凭画面静止无法判断通信是否中断。

原程序的 loop 确实调用 telemetry.update()。定位子系统 构造器吞掉硬件查找和配置异常，update 在未就绪时直接返回，坐标字段保留初值。StationaryImu 的读取和快照均硬编码静态姿态。VirtualMotor.advance 已有一阶动力学，但没有车体运动积分。Linear 程序则连 init 都进不去。另有 Session.callback 每轮无条件 update、没有发布序号、默认展示上一次消息等可观测性问题。

## B · 注册缺口

当时的 VirtualHardware.Config 只解析 motors、servos、imus，缺少设备 ID、Hub、端口、初始化跟踪、诊断和注销。测试工程中的定位驱动没有被注册，缺失异常被调用方捕获。Dashboard.Render 还把其他类型的设备归到舵机并标注静态航向。

## C · Linear 生命周期缺失

修改前发送 init 自动程序，实际返回 LinearOpMode is not supported by the step runtime。TeamProject.discover 标记 unsupported，Studio.Controls 禁用初始化，load 还会拒绝间接子类。移除判断也不够。javap 检查 RobotCore.jar，LinearOpMode 的公开迭代回调为空。SDK 通过 OpModeInternal.internalInit 创建执行器，internalRunOpMode 在工作线程执行用户代码，internalStart 通知等待器，internalOnEventLoopIteration 发布脏遥测，internalStop 设置停止标志、shutdownNow 并等待结束。Session 原本仅调用 internalStart。直接同步运行会堵住处理 START/STOP 的命令线程。ThreadPool 和日志调用需桌面适配。外部工程的四个 Linear 入口还依赖 build.dependencies.gradle 的 Pedro revhub 3.0.2 及 core，原 Studio 类路径不含这些包。其中一个程序主动 sleep 22 秒，不能用这段无输出时间认定死锁。

## 修复及验证顺序

1. 保留迭代路径，绑定 SDK 的内部生命周期、线程异常与超时隔离。测试等待、启动、sleep、idle、提前停止、自然退出、失败、重启及双实例拒绝。
2. 统一 SDK HardwareMap 与注册表，验证名称、类型、多个 Hub、端口冲突、注销及重载。记录可被 TeamCode 捕获的缺失错误。按 TeamCode 核对 17 个设备，保留未知接线为空。
3. 从电机实际反馈积分平面运动，IMU 相对复位，独立 Pinpoint 里程测量及可重定位缓存。验证指令与反馈差异、转向、坐标单位、初始化失败与停止。
4. 运行真实 自动程序 和独立诊断程序。检查动态计数、时间、传感器、发布序号、管道与桌面渲染。加入系统诊断，区分初始化、无数据、异常与缺配置。执行原回归、构建和源码完整性检查，单列未支持项。
