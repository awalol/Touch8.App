# Touch8 for Windows

Touch8 是面向 MacBook Touch Bar 的 Windows 用户态原型。当前入口是 WinUI 3 管理应用，启动后可以直接编辑并试用由 SkiaSharp 绘制的 Touch Bar。

## 运行预览

在 Windows x64 上使用 .NET 10 SDK 或支持 .NET 10 目标框架的更高版本 SDK。

```powershell
dotnet build Touch8.slnx
dotnet run --project src/Touch8.App
```

- **编辑布局** 默认开启。点击预览中的空位或组件会打开选单。选择已经出现在另一处的组件会交换两处内容，选择「留空」会移除组件。布局自动保存到 `%LOCALAPPDATA%\Touch8\layout.json`。
- **试用音量** 关闭编辑后，点按可以展开滑块。长按约 380 毫秒后直接左右拖动，松手折叠。支持 HID 压感的指针达到阈值时可提前展开，也可以从按钮直接横滑。拖动会调整 Windows 默认多媒体输出设备的实际音量。
- **正在播放与歌词** 启动后自动跟随 Windows 当前 SMTC 会话。左侧显示播放器提供的封面，上行是较大的歌名，下行是较小的灰色歌手名。应用以曲名、艺人及可用的专辑和时长向 LRCLIB 查找同步歌词，并按 SMTC 播放进度驱动高亮和换行滚动。
- **媒体控制** 右侧音量键旁是上一首、播放／暂停和下一首。关闭「编辑布局」后可调用当前播放器支持的 SMTC 操作。
- **紧凑布局** 右侧音量为 57 逻辑点、时钟为 60 逻辑点，参考 macOS 收起时的 Control Strip 键帽比例。默认左侧歌曲信息宽 158 点，中央歌词宽 380 点。文本按各自区域截断或横移。

## 项目边界

| 项目 | 职责 |
| --- | --- |
| `Touch8.Core` | 定义组件、槽位、命中区域和音量手势，解析歌词并生成动画帧。`BarRenderer.Draw` 将相同的 `BarFrame` 绘制到给定尺寸的 `SKCanvas`。 |
| `Touch8.Windows` | 提供 Core Audio、Windows 媒体会话和在线歌词适配。`LyricPlayback` 负责读取 SMTC 歌曲状态、缓存匹配和生成歌词状态。 |
| `Touch8.App` | 提供原生 WinUI 3 管理界面、布局存储和 Skia 预览。当前进程负责对象生命周期与刷新。 |

后续硬件进程可复用 `BarFrame`、`VolumeGesture` 和 `BarRenderer`，将 `SKCanvas` 指向目标像素缓冲，再交由设备适配层传输。触摸输入层负责将设备坐标映射到 `BarGeometry` 定义的逻辑尺寸，并按设备能力提供可空的压感值。硬件端需要按机型确定分辨率、帧格式和触摸回报。当前 `LyricPlayback` 的轮询、设置和渲染读数都通过 WinUI 调度线程串行调用。若以后拆出常驻进程，可在登录用户会话内用自己的调度线程托管媒体和音量。这一阶段的实现范围是桌面预览。

## 上游调研

| 项目 | 可借鉴的部分 |
| --- | --- |
| [DFRDisplayKm](https://github.com/imbushuo/DFRDisplayKm) | Windows 显示驱动以及用户态帧更新示例。项目确认了 T2 机型，T1 支持在其说明中仍待验证。适合作为硬件显示适配起点。 |
| [mbp16-DFRContentHost](https://github.com/Naozumi520/mbp16-DFRContentHost) | Avalonia 用户态显示宿主，展示了 16 英寸机型的帧缓冲路径和分辨率差异。 |
| [MacBook-TouchBar-Windows](https://github.com/Gleb200/MacBook-TouchBar-Windows) | 基于 DFRDisplayKm 的 Windows 用户态宿主和控制面板，可用于比较输入、应用切换和媒体集成方案。 |
| [Lyrimuse](https://github.com/Yudaotor/lyrimuse/blob/main/lyrimuse/Sources/lyrimuse/UI/TouchBarPreviewStage.swift) | 参考在实时预览上点击特定区域，再打开对应设置弹层的交互方式。 |
| [TaskbarLyrics](https://github.com/ANYNC/TaskbarLyrics) | 参考媒体会话、歌词来源和渲染分层，以及当前歌词高亮和切行滚动。 |
| [Apple Touch Bar 使用说明](https://support.apple.com/guide/mac-help/use-the-touch-bar-mchlbfd5b039/mac) | 参考右侧功能栏和通过横滑调整音量的手势。 |
