# BIOBUZZ 启动崩溃修复与验收

## 结论与证据

2026-12-29 本机 Windows Application 事件 1000 记录了 16:35:24 与 16:35:50 的两次 Studio.exe 退出，异常码 0xe0434352。关联的两条事件 1001 均报告 CLR20r3、WindowsBase 4.8.10008.0、System.InvalidOperationException，方法 f9b 在本机程序集解析为 Dispatcher.VerifyAccess。未找到同时段的 1026 完整堆栈。用修改前源码在 Application.Run 之前构造 StudioWindow，首次显示真实 HWND，捕获以下调用链。完整记录见本机 `.build/before-crash.log`。

```text
Before Run, UI=1 context=null
HWND rendered
First chance thread 3 System.InvalidOperationException
调用线程无法访问此对象，因为另一个线程拥有该对象。
System.Windows.Threading.Dispatcher.VerifyAccess()
System.Windows.DependencyObject.SetValue(...)
Studio.SimulationViewport.<Load>d__14.MoveNext()
...
Unhandled System.InvalidOperationException
System.Windows.Threading.Dispatcher.VerifyAccess()
System.Windows.Controls.TextBlock.set_Text(String value)
Studio.SimulationViewport.<Load>d__14.MoveNext()  SimulationViewport.cs 原第 78 行
```

原构造函数启动 async void Load，await 时还没有 WPF 同步上下文。后台任务返回后，写场地和状态控件触发线程检查，catch 中再次跨线程写错误文字，最终未处理异常终止进程。原离屏测试在 Dispatcher 已经运行后才构造窗口，漏测了正常启动顺序。

项目使用 .NET Framework WPF Viewport3D。Java 子进程负责 FTC 程序和虚拟硬件。旧启动流程已使用 viewport.glb，未运行 STEP、FreeCAD 或 Blender，未发现此次闪退涉及 JVM OOM、栈溢出、OpenGL 或显存耗尽的证据。没有调整 JVM 参数。

## 实现和文件

| 文件 | 变化 |
| --- | --- |
| desktop/SimulationViewport.cs | Loaded 后只启动一次。后台通过 Dispatcher 提交进度与冻结的模块，失败分支同样回 UI 线程。逐模块挂接，关闭窗口清理引用。 |
| desktop/FieldAsset.cs | 进程共享加载任务，顺序验证文件与解码模块，限制解压长度、顶点和索引，冻结并共享材质。具备加载日志、损坏恢复和失败重试。 |
| desktop/Main.xaml | 场地失败提示与重试入口。保留原有全窗口驾驶站和输入面板。 |
| desktop/test/Smoke.cs | 增加 Application.Run 前创建窗口的独立启动路径、真实窗口句柄、模块和运行连续性检查，以及可选持续运行和损坏测试。 |
| assets/fields/biobuzz_2026_2027/blender/ | build_field.py 追加离线打包，pack_field.py 按装配与材质分批，verify_field.py 核对三角形及全部材质。 |
| 同目录的 config/runtime_index.json、visual/runtime/ | v1 清单记录生成时间、源标识、装配节点、模块校验与批次统计。13 个独立压缩文件提供恢复源。 |
| docs/V3_BIOBUZZ.md、本文 | 操作、复现和验收边界。 |

### 缓存策略

* 只在离线生成时读取 STEP。启动按照发布清单里的源 SHA-256、格式版本、配置和碰撞资产校验值识别场地，使用清单摘要划分缓存目录。修改外部 STEP 不会触发客户端扫描。新版本源文件需要离线复核装配及源标识，按[生成说明](V3_BIOBUZZ.md)重新构建并发布配套资源。
* 缓存位于 `%LOCALAPPDATA%\FTC Digital Twin Studio\FieldCache\v1\<清单摘要>`。单块缺失或校验失败时，从对应的随附 gzip 只恢复该块。通过校验后使用同目录临时文件替换。缓存不可写时从已验证内存数据继续加载。碰撞文件和视觉网格分开，主程序只校验碰撞文件，未新增碰撞求解器。
* 随附包也损坏时，主窗口保留诊断和重试功能。开发环境可在验证 GLB 后运行 `python assets/fields/biobuzz_2026_2027/blender/pack_field.py` 重新打包，安装环境应恢复匹配版本的资源。默认日志目录为 `%LOCALAPPDATA%\FTC Digital Twin Studio\Logs`。测试可通过 FTC_STUDIO_FIELD_CACHE 与 FTC_STUDIO_LOG_DIR 隔离。
* WPF 管理图形资源，程序记录网格解码与场景挂接，不把提交时间当作 GPU 完成时间。无纹理，使用 19 种材质。当前模型使用世界坐标烘焙顶点，按模块合并同材质网格。没有引入 Draco、额外渲染器或单独的 GPU 实例化接口。

## 本机测量

| 阶段 | 结果 |
| --- | --- |
| 原始文件 | field-cad-step.step，35,206,208 字节，保留原件 |
| Open CASCADE 初始三角化 | 95 个顶层对象，993 个实例，2,004,090 顶点，2,253,908 三角面，失败 0 |
| 离线独立重建 | STEP 解析 271.864 s，峰值工作集 2,186.4 MiB。Blender 23.101 s，峰值 392.1 MiB。两段合计 294.965 s，单独打包另计。 |
| 完整 GLB / 视口 GLB | 40,034,304 / 7,060,928 字节。分别与重建前的 SHA-256 一致。 |
| 缓存 | 压缩块共 2,525,871 字节，不含清单。展开 4,215,052 字节。164,269 顶点、373,786 三角面，13 模块、75 个 WPF 网格批次。单批最多 9,397 顶点与 59,922 索引。 |
| 精度 | 检查 993 个实例的包围范围与 95 组关联。核对全部缓存三角形的有序 float32 坐标和材质，与 viewport.glb 完全一致。198 个独立碰撞盒通过校验。原轻量网格对 CAD 曲面和小孔的近似仍存在。 |

启动器测试使用刚构建的启动器副本、项目实际桌面程序和独立测试配置，依次启动、确认 READY 与场地就绪、检查响应并正常关闭。首次尝试遇到启动器临时编译目录拒写 CS0016，使用项目内置构建脚本发布到可用的 Studio-3.exe 槽位，PrepareOnly 确认路径后重新执行完整三轮。没有关闭用户原有实例。以下时间来自启动器和场地日志。启动器会话起点在启动器进程创建之后。

| 轮次 | 命中 | 解码及校验 | 场地就绪（含挂接） | 启动器会话至场地就绪 | 桌面进程峰值工作集 | 退出码 |
| --- | --- | --- | --- | --- | --- | --- |
| 空缓存 | 0/13 | 308 ms | 419 ms | 5.176 s | 501.1 MiB | 0 |
| 再启动 | 13/13 | 175 ms | 255 ms | 3.800 s | 510.0 MiB | 0 |
| 再启动 | 13/13 | 134 ms | 268 ms | 3.782 s | 484.6 MiB | 0 |

内存数值为 Studio 桌面进程工作集，不包含 Java 子进程。修复前的异常退出样本为 504.2 MiB，不能据此声称整个应用的峰值工作集已下降。场地校验解码后托管堆约 14–15 MiB。加载后还有 WPF 合成和 Java 启动开销。

### 稳定性

* 持续测试使用本机 WPF Tier 2、屏幕外真实窗口、TelemetryProbe 和 motion.json。100 秒内执行约 947 次相机更新、190 次 Tab 调用和 94 次模式动作，最终 5,006 ticks，同一 Java 会话和场地。采样峰值工作集 603.0 MiB。10 到 95 秒工作集从 578.1 增至 602.1 MiB。GPU 进程计数器采到的共享内存约 408.9–425.0 MiB，独立显存计数为 0。共享值不能与工作集相加。
* 为区分回放与场地留存，单独运行三轮各 15 秒的程序。每轮 STOP 时约 3.93–3.95 MB 回放。测试进程在 RESET 后主动收集垃圾，托管内存依次为 13,786,656、13,790,224、13,789,504 字节，场地加载次数均为 1。产品未引入强制 GC。该结果不排除更长时间的本机或驱动资源增长。
* 隔离损坏测试分别验证地板缓存校验失败后只恢复 1 块、恢复源也损坏时停留在可操作窗口并显示失败阶段，没有静默退出。
* Studio.cmd -Mode Build 与 -Mode Test 均退出 0，后者 72 条 PASS。重复切换过程中相机、机器人、场地和录制对象保持一致。WPF 阻塞 320 ms 时，后台 Java 仍从 13 tick 推进到 30 tick。没有修改 Java 运行机制、输入协议或 TeamCode。
* 日志位于本机 `.build/cad-check` 下的 boot-49da68、damage-1dddac、soak.out、gpu.log、retention.log 和 regression.log。离线转换记录在 `.build/field-benchmark`。这些目录未加入源码版本控制。未制作新版安装包，未执行跨显卡、长时间或实体机器人验证。
