# ForkPlus 7.0 插件界面

[宿主设计与验收](https://github.com/hebin123456/ForkPlus/tree/feature/7.0-ui/design/7.0) · [共用样式](../../plugins/PluginSurface.cs) · [实际界面测试](../../tests/ForkPlus.Plugins.Tests/ThemeTests.cs)

## 视图约定

- 代码构建的对比视图在构造完成后调用一次 `PluginSurface.Install`。标题显示文件角色并可悬停查看完整名称，辅助说明保持可换行。插件不在应用上注册全局样式或切换主题的事件。
- 使用宿主提供的 `BackgroundBrush`、`ForegroundBrush`、`SecondaryLabelBrush` 和 `BorderBrush`。普通单元格继承前景色，避免按行订阅主题事件。以 `PluginSurface.Frame` 标注面板边界，使用 `StyleCell` 标注说明与增删改状态。状态保留文字，图表标识和文件内容保留原有颜色。
- 共用源码由 `plugins/Directory.Build.props` 链接到各插件。沿用已有的插件接口和程序集边界，安装包无需增加宿主 DLL。图像和十六进制视图另用共享 SDK 组件。

## 验证

在仓库根目录使用 .NET 10 运行 `dotnet test tests/ForkPlus.Plugins.Tests -c Release`。界面测试从每份清单加载插件，创建视图、应用本地化、挂载再释放。结构化对比测试使用两份 JSON 数据，在同一个窗口中往返切换明暗主题与自定义颜色，检查正文、说明、背景和边框。设置 `FORKPLUS_PLUGIN_SCREENSHOTS` 为输出目录可保存实际窗口截图。

## 实际窗口

| 浅色 | 深色 |
| --- | --- |
| ![结构化对比浅色窗口](screens/structured-light.png) | ![结构化对比深色窗口](screens/structured-dark.png) |

左右标题保留文件角色颜色，标记条和正文分别着色，避免红绿文字在深色背景上难读。十九种视图的模式区会换行。工作表标签仍横向滚动，选中样式采用与模式按钮相同的主题色。结构化视图另测了 340 像素宽度的按钮可见范围。

## 图片和十六进制

图片与二进制文件沿用宿主的模式按钮主题。模式栏与十六进制工具栏可按宽度换行，标题标记旧版和新版，文件尺寸、另存为及缩放还原各有独立的操作空间。遇到长校验值时可以悬停查看全文。共享 UI SDK 默认编译为 AnyCPU，宿主和安装包仍沿用原有程序集边界。

无头测试会给两个视图分别传入 PNG 和二进制内容。在 340 像素宽度下核对标题的浅色和深色前景、按钮边界、并排与十六进制切换。图片还检查滑动和洋葱皮模式。构建流程在 Windows x64、Linux x64、Linux ARM64 和 macOS ARM64 上运行这套测试。

## 表格和图像对齐

16 个对比视图通过 `PluginSurface.TableCell` 共享字号、列内边距和垂直对齐。标题区、模式切换与状态底色从宿主读取，文件角色用侧边标记区分。字体放大时内容可以撑开表格行。

图片的分割线和叠加模式从实际图像区域计算可用尺寸，工具栏在单独一行布局，窄窗口也能使用完整高度。切换模式或卸载时移除面板尺寸监听，重新挂载后再注册。
