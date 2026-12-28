# Windows 安装包构建与验收

从仓库根目录运行。Studio 的启动器和桌面端使用 .NET Framework WPF，Java 后端通过标准输入输出和桌面端通信。安装包不包含开发源码树、Android SDK、Gradle 缓存和个人档案。开发启动方式见 [Windows 运行指南](../../docs/runtime.md)。

## 构建

准备 Windows x64、PowerShell、.NET Framework 4.8 的 csc 和 WPF、完整 x64 JDK 21 或 25（含 jmods）、Android SDK Platform 34+ 及 Inno Setup 7（含简体中文语言文件）。本次测试组合为 JDK 25.0.3、Platform 34 和 ISCC 7.1.1。构建机上的 Android SDK 只用于原有编译流程。请先检查拟分发的 config/default.json、config/input.json 和 EncoderBench.java 是公共模板。

```powershell
.\installer\windows\Build.ps1 -Jdk $env:JAVA_HOME -AndroidSdk $env:ANDROID_HOME -Iscc (Get-Command ISCC.exe).Source -Fetch
```

也可以直接传入工具的完整路径。省略 -Iscc 时脚本尝试 PATH 和 Inno 的安装注册表项。已有缓存可省略 -Fetch。离线构建从 GRADLE_USER_HOME 或用户默认 Gradle 缓存及 .build/dependencies 获取原始文件。需要 RobotCore、Hardware、RobotServer 12.0.0 AAR，Gson 2.11.0、ASM 9.8 和 Pedro core 3.0.2 JAR，Pedro revhub 3.0.2 AAR，以及 SDL3-3.2.28-win32-x64.zip。启用 -Fetch 时从 Maven Central 和 SDL 官方发行页补齐。核验 SHA-256 后才提取或编译。

- Build.ps1 在独立 .build/win-*/src 目录复用 studio.ps1 -Mode Build 和 desktop/build.ps1。不会覆盖正在运行的开发版。适配后的类位于 studio.jar，在原始 FTC JAR 之前加载。OnBotJava 的类型库来自 FTC RobotServer 的 assets/java/android.jar。减少或变更模块后需重新验证 TeamCode 编译。
- -ImageOnly 停在自包含目录验证之后。Test-Image.ps1 屏蔽开发环境变量，从无关工作目录执行 -PrepareOnly，并通过启动器返回的 Java 和 classpath 回放 Encoder bench。
- Package.ps1 -Image 指向已验证的干净 image 目录即可单独打包。请勿使用已安装目录。使用 -AssetsOnly 可在签名完成后重新计算散列并刷新说明。发布目录为 .build/release/版本号。只分发该目录中的产物。
- 版本与发布者在 desktop/Brand.cs，产品名和任务栏标识在 desktop/ShellIdentity.cs。升级必须保留 Studio.iss 中的 AppId、每用户安装范围和用户数据路径。新版本修改三段数值版本和发行说明后重新构建。若文件布局变化，请显式迁移已知旧文件，勿递归删除用户目录。关闭已安装的应用后再升级或卸载。
- 新版模板不会覆盖已有配置。源码版个人档案需手动导入。发布前复核所选 JDK 的再分发许可及第三方声明。Oracle NFTC 版本只用于符合其条款的免费发行。程序和 Setup 默认未签名，不自动发布。

## 验证

在没有既有安装、个人工作区、激活配置或项目覆盖变量的独立测试账户中进行。Test-Install.ps1 会真实安装、创建链接、打开应用、卸载及重装。提供同一 AppId 的旧版和新版安装包。脚本使用当前用户数据目录，保留初始化模板和日志。临时测试档案通过内容校验后移除。

```powershell
.\installer\windows\Test-Install.ps1 -Setup $newInstaller -PreviousSetup $previousInstaller
```

验收时检查两个快捷方式、Windows 设置中的显示名称和版本、默认及中文路径、升级时保留的配置和日志、原有快捷方式、卸载后程序目录残留。额外在没有开发工具的干净 Windows 上双击测试向导、取消和重试、手柄、实际项目及卸载。运行时只支持可信项目。实机硬件精度不在安装测试范围。
