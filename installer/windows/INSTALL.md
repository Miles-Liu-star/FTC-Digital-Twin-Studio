# FTC Digital Twin Studio @VERSION@ 安装说明

适用 Windows 10 1809 或更新版本、Windows 11 的 x64 系统，需要 .NET Framework 4.8 或更高版本。建议至少预留 500 MB 可用空间。安装版内置 Java 编译器和 FTC 运行依赖，无需配置 JDK、Android Studio、Android SDK、Gradle 或网络。手柄可选。

1. 下载 FTC-Digital-Twin-Studio-Setup.exe。在 PowerShell 中运行 `Get-FileHash -Algorithm SHA256 '.\FTC-Digital-Twin-Studio-Setup.exe'`，与同版的 .sha256 文件比较。仅运行来自可信来源的安装包。此版本未签名，Windows 可能显示未知发布者。
2. 双击安装包。默认目录为 `%LOCALAPPDATA%\Programs\FTC Digital Twin Studio`。可选当前用户可写的空目录，支持中文和空格，路径最多 150 个字符，不能有英文分号。请将项目保存在安装目录外。
3. 从桌面或开始菜单启动。已有同名快捷方式时请使用带 Installed 后缀的链接。首次启动显示“无项目”，已有工作区记录时会尝试恢复。通过 Workspace 打开可信的 TeamCode。程序会在本机运行项目提供的 Java 代码。
4. 更新前退出已安装的 Studio，运行新版安装包并使用原目录。换目录请先卸载。通过 Windows 设置中的应用列表卸载，选择 FTC Digital Twin Studio。

## 用户文件

- 输入映射保存在 `%LOCALAPPDATA%\FTC Digital Twin Studio\config`，机器人配置库及激活标记在其 robots 子目录。仅初始化输入映射，不创建机器人配置。
- 同级 Logs 存放启动日志，%USERPROFILE%\AppData\LocalLow\FTC Digital Twin Studio\config 下的 workspace.path 和 ui-language.txt 记录项目和语言选择。已打开的外部项目和自行选择的导出文件仍在原处。卸载和重装保留这些数据。
- 源码版 config 下的个人修改不会自动导入。需要时通过 Configure Robot 导入已有配置。

若安装包在桌面项目目录启动时没有出现向导，或日志提示无法读取 JAR，请先核对 SHA-256，使用“下载”目录里的安装包，选择默认安装目录。在本机测试中，桌面源码目录下的构建文件出现过读取被拒绝的情况。无需关闭 Windows 安全防护。

若启动异常，先检查 Logs，再尝试同版本覆盖安装。缺少 .NET 时请使用 Windows Update 或 Microsoft 官方安装程序补齐。
