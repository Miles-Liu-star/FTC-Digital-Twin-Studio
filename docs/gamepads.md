# FTC 三模式手柄系统

在 Windows 上双击 [Studio.cmd](../Studio.cmd)，从下方 **输入设置** 选择模式。未初始化 OpMode 时也能检查两路输出。蓝色面板对应 Gamepad 1，绿色面板对应 Gamepad 2。圆点表示摇杆，横条表示扳机，亮起的按钮表示当前按下。界面上的按钮是状态指示灯。

使用实体手柄时，如果出现缺少 SDL3 的提示，在 Studio 根目录运行以下命令。脚本从[官方发布页](https://github.com/libsdl-org/SDL/releases/tag/release-3.2.28)下载 Windows x64 压缩包，校验摘要并将 DLL 和许可证放入本地构建目录。

~~~powershell
.\Studio.cmd -Mode Build -Fetch
~~~

## 三种模式

| 模式 | 使用方法 | 空闲或断开时 |
| --- | --- | --- |
| 仅键盘 | 默认控制 Gamepad 1。按一次 **Ctrl + Shift + F** 切换至 Gamepad 2，再按一次切回。 | 未选中的一路所有轴、扳机和按钮保持中立。按住快捷键不会重复切换。 |
| 单手柄 + 键盘 | 默认键盘在 1。先让实体手柄回中，按住 **PS / Guide** 再按 **× / A** 认领 1，或按 **○ / B** 认领 2。键盘自动占用另一侧。 | 断开的手柄立即释放其位置，键盘留在当前侧。重新连接要再次认领。 |
| 双手柄 | 两个设备初始均未分配。每个手柄用同样的组合键认领任意一侧。键盘不发送游戏输入。 | 断开一只手柄不会移动另一只。没有操作者的一侧保持中立。 |

进入新模式时重新分配。切换前先松开控制键，摇杆回中，扳机松开。每次按组合键后，请松开 Guide 和参与组合的按钮再发出下一次请求。Guide 专用于分配。组合键按下或只松开其中一键时，不会把组合中的 A / B 当作新游戏输入。若先单独按下 A / B，它在 Guide 按下前已被采样的帧属于普通输入。

**独占规则**　每路只有一个来源。假设 A 控制 1，B 控制 2。A 按 PS + ○ 后获得 2，B 变为未分配，1 空闲。B 必须主动认领才能恢复控制。同一次采样内先处理 A、再处理 B，所以双方同时认领同一侧时 B 最终获得该侧。单只手柄同时请求两侧时两项都拒绝。单手柄模式下第二只手柄若主动认领，会取代原操作者。

**状态清除**　切换时清掉旧输入，跨归属持续按住的控件需要释放后再使用。切换窗口或展开下拉列表时，两路游戏输入暂停并清零。暂停仿真期间仍可查看监视器。若换手前上一次发送的输出非零，SDK 恢复采样时会先收到该路的中立帧，保证释放边沿可见。另一侧未换手时不受影响。

## 默认键盘映射

| FTC 控件 | 按键 | 发送值 |
| --- | --- | --- |
| 左摇杆上 / 下 | W / S | left_stick_y 为 +1 / −1 |
| 左摇杆左 / 右 | A / D | left_stick_x 为 −1 / +1 |
| 右摇杆上 / 下 | ↑ / ↓ | right_stick_y 为 +1 / −1 |
| 右摇杆左 / 右 | ← / → | right_stick_x 为 −1 / +1 |
| A / B / X / Y | J / K / U / I | a / b / x / y |
| LB / RB | Q / E | left_bumper / right_bumper |
| LT / RT | Z / C | left_trigger / right_trigger，松开 0，按下 1 |
| 十字键上 / 下 | T / G | dpad_up / dpad_down |
| 十字键左 / 右 | F / H | dpad_left / dpad_right |
| 左 / 右摇杆按下 | V / B | left_stick_button / right_stick_button |
| Start / Back | Enter / Backspace | start / back |

键盘摇杆同一轴的相反方向相消，松开后恢复剩余方向。键盘上推按本项目要求为 **+1**。实体手柄保留 SDL 的轴向，上推默认为 **负值**。需要统一方向时可对调键盘的 up / down 键位，或在实体手柄的 Y 轴来源前加负号。

## 配置与校准

[config/input.json](../config/input.json) 与硬件配置分开，启动时读取。可以复制后使用下列命令加载另一份配置。界面临时切换不会覆盖文件。

~~~powershell
.\Studio.cmd -InputConfig ".\config\input.json"
~~~

| 字段 | 说明 |
| --- | --- |
| version | 当前为 1。无法识别的版本会报错。 |
| mode | KeyboardOnly、OneControllerKeyboard 或 TwoControllers。 |
| assignment.keyboardInitial | 1 或 2，适用于仅键盘和单手柄模式。 |
| assignment.keyboardSwitch | WPF 快捷键，默认 Ctrl+Shift+F。单独按 F 仍是十字键左。 |
| assignment.gamepad1Button / gamepad2Button | 和 Guide 组合的两个不同 SDL 位置，默认 a 和 b，在游戏按钮重映射之前判定。 |
| keyboard | FTC 控件名对应 WPF 键名。每项只分配一个不同的键。 |
| controller.leftStickDeadZone / rightStickDeadZone | 左右摇杆各自的径向死区，范围 [0,1)，默认 0.08。区内归零，区外保留原始比例。 |
| controller.leftTrigger / rightTrigger | 各自设置 min、max。数值按 (原值 − min) / (max − min) 缩放并限幅到 [0,1]。 |
| controller.buttons / axes | 左侧是目标 FTC 字段，右侧是 SDL 标准化来源。交换映射时同时修改两项，避免重复。摇杆来源前的 − 号使用 ASCII 减号。 |
| controller.profiles | 按 ps4、ps5、xbox 或 generic 覆盖通用映射。未列出的字段继承通用设置。 |

例如，把下面的内容作为 profiles 下的 ps5 项，可交换肩键并反转右摇杆 Y 轴。

~~~json
{
  "buttons": { "left_bumper": "right_bumper", "right_bumper": "left_bumper" },
  "axes": { "right_stick_y": "-right_stick_y" }
}
~~~

## 后端与验证范围

实体输入使用 SDL 3.2.28 的 Gamepad API。微软的 [XInput 标准按钮表](https://learn.microsoft.com/en-us/windows/win32/api/xinput/ns-xinput-xinput_gamepad) 和 [Windows.Gaming.Input 常规按钮枚举](https://learn.microsoft.com/en-us/uwp/api/windows.gaming.input.gamepadbuttons) 没有提供可直接依赖的 PS 键标志。SDL 已包含 [PS4 HID 驱动](https://github.com/libsdl-org/SDL/blob/release-3.2.28/src/joystick/hidapi/SDL_hidapi_ps4.c)、[PS5 HID 驱动](https://github.com/libsdl-org/SDL/blob/release-3.2.28/src/joystick/hidapi/SDL_hidapi_ps5.c) 和 [Windows XInput 支持](https://github.com/libsdl-org/SDL/blob/release-3.2.28/src/joystick/windows/SDL_xinputjoystick.c)，可复用型号映射和热插拔管理。

目标设备包括 DualShock 4、DualSense、常见 Xbox / XInput 兼容手柄。可用性取决于系统、驱动和 SDL 实际上报。先单独按一次 PS / Guide 观察状态，再测试组合键。

- **Guide 待验证** 表示 [SDL 映射中存在该键](https://wiki.libsdl.org/SDL3/SDL_GamepadHasButton)。按键后仍未变为“Guide 已检测”，说明当前连接尚未向 Studio 提供可验证的按键事件。检查系统或手柄软件是否拦截。
- **Guide 已检测** 表示当前设备本次连接已读到按下状态。
- **无 Guide 映射** 表示该设备不能通过本组合键分配，不会用 Start、Back 或其他按钮替代。

系统同时管理两个物理来源。A、B 由连接期间稳定的 [SDL 实例 ID](https://wiki.libsdl.org/SDL3/SDL_JoystickID) 标识，枚举顺序变化不会互换归属。重连产生新 ID。连接数量指能由 SDL 打开的 Gamepad。额外设备会显示数量及限制。模拟器按步采样，短于采样间隔的点按可能丢失。前台由 WPF 按键事件维护同时按住的键。后台只检查所配置快捷键的按下状态，不注册系统独占热键。后台不发送游戏按键。

## 实现与测试

1. [Gamepads.cs](../desktop/Gamepads.cs) 收集 WPF 键盘事件，[SdlBackend.cs](../desktop/SdlBackend.cs) 提供物理设备快照。[InputSettings.cs](../desktop/InputSettings.cs) 验证配置并应用映射和校准。
2. [InputRouter.cs](../desktop/InputRouter.cs) 管理三种模式、按键释放、设备身份及独占归属。[PadState.cs](../desktop/PadState.cs) 定义发送给 JVM 的完整快照。[InputMonitor.cs](../desktop/InputMonitor.cs) 在 [Main.xaml](../desktop/Main.xaml) 显示当前输入。[Studio.cs](../desktop/Studio.cs) 沿用既有的启动、步进和回放流程。
3. 现有 [Java 适配器](../runtime/src/studio/Gamepads.java) 和 [Session](../runtime/src/studio/Session.java) 将两路快照复制到原有 SDK Gamepad 对象中。普通 OpMode 继续读取 gamepad1 和 gamepad2。输入层不调用子系统或机构。

在 Studio 根目录使用默认输入配置执行专项检查或完整回归。

~~~powershell
.\Studio.cmd -Mode InputTest
.\Studio.cmd -Mode Test
~~~

入口为 [studio.ps1](../studio.ps1) 与 [desktop/build.ps1](../desktop/build.ps1)。[InputTest](../desktop/test/InputTest.cs) 串联 [RoutingTest](../desktop/test/RoutingTest.cs)、[SdlTest](../desktop/test/SdlTest.cs) 和 [MonitorTest](../desktop/test/MonitorTest.cs)，生成 .build/input-check/frames.jsonl 及四张截图。[GamepadTest](../runtime/test/studio/GamepadTest.java) 将输出送入普通 [GamepadProbe OpMode](../runtime/fixtures/gamepads/src/main/java/fixture/GamepadProbe.java)，校验 SDK 对象身份、按钮边沿、别名、扳机阈值和连续模拟量。

本次 Windows 测试通过 110 帧路由检查、8 帧 SDL 原生虚拟设备联调和 7 帧 WPF 事件检查，共 125 帧进入 FTC SDK 12.0.0。另有 78 帧 SDK 专项检查。SDL 虚拟设备覆盖 Guide、缺失 Guide、15 个按钮、连续模拟量、同型号设备、断开和重连。测试时检测到的实体手柄为 0，尚未验证具体手柄的 USB / 蓝牙通路、系统拦截行为或完整 Driver Station 等效性。

四张截图使用真实 WPF 面板和模拟输入，右上区域为测试输出快照。

[仅键盘](input/keyboard.png) · [单手柄与键盘](input/hybrid.png) · [双手柄](input/dual.png) · [独占冲突处理](input/conflict.png)
