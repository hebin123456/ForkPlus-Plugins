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
