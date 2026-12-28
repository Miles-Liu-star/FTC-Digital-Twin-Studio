# FTC Digital Twin Studio @VERSION@ · Windows x64

- 新增单文件安装向导，支持中文和英文、当前用户安装、自选目录、桌面和开始菜单快捷方式、覆盖升级及从 Windows 设置卸载。卸载时会对仍被占用的安装版快捷方式重试清理。
- 内置 WPF 桌面程序、Java 运行环境和编译器、FTC SDK 12.0.0 桌面适配、Pedro Pathing 3.0.2 和 SDL 3.2.28。启动安装版无需本机开发工具链。
- 配置、机器人档案、日志和工作区与应用文件分开保存。保留源码版 EXE 和 Studio.cmd 的启动方式。
- 仿真范围沿用现有版本。Android 类型库来自 FTC RobotServer 的 OnBotJava 资源，不能提供 Android 系统服务，不能保证所有第三方项目或设备可用。项目代码只应从可信来源载入。
- 本版未进行代码签名，无自动更新。系统要求及升级步骤见 INSTALL.md，第三方组件见 THIRD-PARTY.md 和安装目录中的许可文件。
