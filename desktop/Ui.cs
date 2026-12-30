using System.Windows;
using System.Windows.Markup;

namespace Studio
{
    // Only strings from embedded markup and explicit UI call sites are localized.
    internal static class Ui
    {
        internal static string Pick(string chinese, string english)
        {
            return Brand.English ? english : chinese;
        }

        internal static void Apply(Window window)
        {
            window.Language = XmlLanguage.GetLanguage(Brand.English ? "en-US" : "zh-CN");
            var labels = window.Resources;
            labels["LabelHubPort"] = Pick("Hub / 端口", "Hub / Port");
            labels["LabelJavaTelemetrySequenceSimulationTime"] = Pick("Java 遥测发布序号、仿真时间和本机收到该发布的时间", "Java telemetry sequence, simulation time and local receipt time");
            labels["LabelSDKType"] = Pick("SDK 类型", "SDK type");
            labels["LabelSimulationTimeSinceSTART"] = Pick("START 后 · 仿真时间", "Simulation time since START");
            labels["LabelTabShowStation"] = Pick("Tab  显示驾驶站", "Tab  Show station");
            labels["LabelTabHidePanel"] = Pick("Tab  隐藏面板", "Tab  Hide panel");
            labels["LabelTabShowsOrHidesThe"] = Pick("Tab 显示或隐藏当前面板", "Tab shows or hides the current panel");
            labels["LabelKeyboardOnly"] = Pick("仅键盘", "Keyboard only");
            labels["LabelTop"] = Pick("俯视", "Top");
            labels["LabelOverheadSensorScene"] = Pick("俯视传感器场景", "Overhead sensor scene");
            labels["LabelStop"] = Pick("停止", "Stop");
            labels["LabelStopTheProgramClearThe"] = Pick("停止当前程序，清空运行和未导出的回放，重建虚拟硬件。保留配置与键盘映射。", "Stop the program, clear the run and unsaved replay, and rebuild hardware. Keep settings and key bindings.");
            labels["LabelHome"] = Pick("全场", "Home");
            labels["LabelCloseEsc"] = Pick("关闭 (Esc)", "Close (Esc)");
            labels["LabelCloseProject"] = Pick("关闭项目", "Close project");
            labels["LabelInit"] = Pick("初始化", "Init");
            labels["LabelShowMotorsEncodersAndServos"] = Pick("初始化后显示电机、编码器与舵机数据", "Show motors, encoders and servos after INIT");
            labels["LabelPower"] = Pick("功率", "Power");
            labels["LabelControllerKeyboard"] = Pick("单手柄 + 键盘", "Controller + keyboard");
            labels["LabelStep"] = Pick("单步", "Step");
            labels["LabelTwoControllers"] = Pick("双手柄", "Two controllers");
            labels["LabelName"] = Pick("名称", "Name");
            labels["LabelEditField"] = Pick("场地编辑", "Field Editor");
            labels["LabelEditMove"] = Pick("选择与移动", "Select & Move");
            labels["LabelEditPose"] = Pick("初始位姿", "Start Pose");
            labels["LabelEditDefaults"] = Pick("恢复默认", "Reset to Default");
            labels["LabelEditCancel"] = Pick("取消", "Cancel");
            labels["LabelEditExit"] = Pick("退出", "Exit");
            labels["LabelReady"] = Pick("就绪", "Ready");
            labels["LabelGamepads"] = Pick("手柄详情", "Gamepads");
            labels["LabelGamepadInputRemainsActive"] = Pick("手柄输入仍然有效", "Gamepad input remains active");
            labels["LabelRunOneLoop20Ms"] = Pick("执行一次循环（20 ms）", "Run one loop (20 ms)");
            labels["LabelCountDistinctUnsupportedOperationsBy"] = Pick("按设备和操作去重，仅统计本次实际触发的虚拟硬件限制。", "Count distinct unsupported operations by device and operation");
            labels["LabelProbesAndTargets200Mm"] = Pick("探头与目标 · 每格 200 mm", "Probes and targets · 200 mm grid");
            labels["LabelSearchOpModes"] = Pick("搜索 OpMode", "Search OpModes");
            labels["LabelSearchByNameOrClass"] = Pick("搜索名称或类名", "Search by name or class");
            labels["LabelNoProject"] = Pick("无项目", "No project");
            labels["LabelNoErrors"] = Pick("暂无错误", "No errors");
            labels["LabelUnsupportedOperations"] = Pick("未支持的操作种数", "Unsupported operations");
            labels["LabelLocalRobotAndJavaRuntime"] = Pick("本地虚拟机器人与 Java Runtime 的连接", "Local robot and Java runtime connection");
            labels["LabelLast50ErrorsInThis"] = Pick("本次打开 Studio 以来最近 50 条错误", "Last 50 errors in this session");
            labels["LabelNoMatchingOpMode"] = Pick("没有匹配的 OpMode", "No matching OpMode");
            labels["LabelMotorDirection"] = Pick("电机 / 方向", "Motor / Direction");
            labels["LabelHardwareRegistry"] = Pick("硬件注册", "Hardware registry");
            labels["LabelProgramThread"] = Pick("程序线程", "Program thread");
            labels["LabelTelemetry"] = Pick("程序遥测", "Telemetry");
            labels["LabelWaitingForHardware"] = Pick("等待硬件初始化", "Waiting for hardware");
            labels["LabelManageRobotConfigurationsThisStops"] = Pick("管理机器人配置。进入配置前将停止当前 OpMode。", "Manage robot configurations. This stops the current OpMode.");
            labels["LabelDiagnostics"] = Pick("系统诊断", "Diagnostics");
            labels["LabelEncoder"] = Pick("编码器", "Encoder");
            labels["LabelCompileTheSelectedOpModeAnd"] = Pick("编译所选 OpMode 并注册虚拟硬件", "Compile the selected OpMode and register hardware");
            labels["LabelServoCommandsPending"] = Pick("舵机指令   /   — 表示尚未发送", "Servo commands   /   — pending");
            labels["LabelImplementation"] = Pick("虚拟实现", "Implementation");
            labels["LabelVirtualHardware"] = Pick("虚拟硬件", "Virtual hardware");
            labels["LabelTheViewFollowsTheChassis"] = Pick("视图跟随底盘中心。上方为世界 +X，左方为 +Y。箭头代表车头，圆点代表探头。", "The view follows the chassis. +X up, +Y left. Arrow indicates heading, dots indicate probes.");
            labels["LabelDeviceRegistry"] = Pick("设备注册表", "Device registry");
            labels["LabelDeviceStatus"] = Pick("设备状态", "Device status");
            labels["LabelReadingCADMesh"] = Pick("读取 CAD 网格…", "Reading CAD mesh…");
            labels["LabelInputMode"] = Pick("输入模式", "Input mode");
            labels["LabelInputSettings"] = Pick("输入设置", "Input settings");
            labels["LabelSelect"] = Pick("选择", "Select");
            labels["LabelSelectAutonomous"] = Pick("选择 Autonomous", "Select Autonomous");
            labels["LabelSelectTeleOp"] = Pick("选择 TeleOp", "Select TeleOp");
            labels["LabelSpeed"] = Pick("速度", "Speed");
            labels["LabelTelemetrySequenceTime"] = Pick("遥测发布序号 / 仿真时间", "Telemetry sequence / time");
            labels["LabelReload"] = Pick("重新加载", "Reload");
            labels["LabelReloadProjectAndHardware"] = Pick("重新读取项目和硬件配置", "Reload project and hardware");
            labels["LabelRetry"] = Pick("重试", "Retry");
            labels["LabelProject"] = Pick("项目  ", "Project  ");
            labels["LabelHardwareMapName"] = Pick("HardwareMap 名称", "HardwareMap name");
            labels["LabelHubName"] = Pick("Hub 名称", "Hub name");
            labels["LabelHubType"] = Pick("Hub 类型", "Hub type");
            labels["Label2DSensorScene"] = Pick("二维传感器场景", "2D sensor scene");
            labels["LabelReloadFromDisk"] = Pick("从磁盘重新加载", "Reload from disk");
            labels["LabelRegisterHardwareUsingThisFile"] = Pick("使用此文件重新注册 HardwareMap", "Register hardware using this file");
            labels["LabelDeleteHub"] = Pick("删除 Hub", "Delete Hub");
            labels["LabelNamesMustExactlyMatchJava"] = Pick("名称需与 Java 中的 HardwareMap 查询完全一致，区分大小写。", "Names must exactly match Java HardwareMap lookups, including case.");
            labels["LabelDuplicateAsASeparateConfiguration"] = Pick("复制为独立配置", "Duplicate as a separate configuration");
            labels["LabelImportFTCXMLOrStudio"] = Pick("导入 FTC XML 或 Studio JSON", "Import FTC XML or Studio JSON");
            labels["LabelImportAsADraftFTC"] = Pick("导入为新草稿。FTC XML 可沿用当前草稿中同名设备的仿真参数。", "Import as a draft. FTC XML can reuse simulation settings for matching devices.");
            labels["LabelExportFTCXMLOrStudio"] = Pick("导出 FTC XML 或 Studio JSON", "Export FTC XML or Studio JSON");
            labels["LabelExportDraft"] = Pick("导出当前草稿", "Export draft");
            labels["LabelParentHub"] = Pick("所属 Hub", "Parent Hub");
            labels["LabelEnterXForwardYLeft"] = Pick("每行一个圆形物体，依次输入前方 X、左方 Y、半径（mm）和 #RRGGBB。原点为底盘初始位置。", "Enter X forward, Y left, radius (mm) and #RRGGBB per circle, relative to the starting pose.");
            labels["LabelInitialMotorDirection"] = Pick("电机初始方向", "Initial motor direction");
            labels["LabelInitialMotorDirectionCaption"] = Pick("电机初始方向 · Direction", "Initial motor direction");
            labels["LabelRemoveDevice"] = Pick("移除设备", "Remove device");
            labels["LabelPort"] = Pick("端口", "Port");
            labels["LabelVirtualID"] = Pick("虚拟标识", "Virtual ID");
            labels["LabelDeviceName"] = Pick("设备名称", "Device name");
            labels["LabelDeviceType"] = Pick("设备类型", "Device type");
            labels["LabelBackEsc"] = Pick("返回上一级 (Esc)", "Back (Esc)");
            labels["LabelConfigurationName"] = Pick("配置名称", "Configuration name");
            labels["LabelValidationResults"] = Pick("配置验证结果", "Validation results");
        }
    }
}
