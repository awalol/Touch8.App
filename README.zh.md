# Touch8 GUI for Windows

<img width="919" height="54" alt="image" src="https://github.com/user-attachments/assets/c2287c7b-73ea-4a82-87b0-1618ec07f4e9" />
<img width="917" height="53" alt="image" src="https://github.com/user-attachments/assets/1204aa96-1ff4-4abd-bfa5-8a299eb28aa4" />

[English](README.md) | 简体中文

Touch8 是面向 MacBook Touch Bar 的 Windows 用户态应用。WinUI 3 界面可以编辑布局、在桌面试用，并将同一套画面和控制接到 T1 Touch Bar。

## 运行

在 Windows x64 上使用 .NET 10 SDK 或支持 .NET 10 目标框架的更高版本 SDK。

```powershell
dotnet build Touch8.slnx
dotnet run --project src/Touch8.App
```

- **编辑布局** 默认关闭。点击「编辑布局」后，点击预览中的空位或组件会打开选单。选择已经出现在另一处的组件会交换两处内容，选择「留空」会移除组件。布局自动保存到 `%LOCALAPPDATA%\Touch8\layout.json`。
- **试用音量** 启动后即可点按音量键展开滑块。长按约 380 毫秒后直接左右拖动，松手后滑块停留 1.2 秒再收起。支持 HID 压感的指针达到阈值时可提前展开，也可以从按钮直接横滑。拖动会调整 Windows 默认多媒体输出设备的实际音量。
- **正在播放与歌词** 启动后自动跟随 Windows 当前 SMTC 会话。左侧显示播放器提供的封面、歌名和歌手。应用按 SMTC 播放进度驱动歌词高亮和换行滚动。在「在线歌词」中可开启、关闭并排序网易云音乐和 LRCLIB，默认依次查询这两个来源。网易云有歌曲 ID 时直接查找，否则按歌名和歌手匹配，并参考专辑和时长。网易云新版接口优先使用原生 YRC 的逐词时间轴，没有 YRC 时使用逐行 LRC。只有行级时间戳的歌词默认整行高亮，可开启「强制逐行歌词扫色」恢复从左到右的扫色动画。
- **调节播放进度** 在桌面预览或实体触控条上点按封面、歌名或歌手，即可从歌曲信息右侧展开进度条。按住滑条时，滑块变成方块，目标时间显示在触点旁边，松手后跳转。再次点按歌曲信息可收起。滑条底色和右侧按钮一样，在显示封面背景时变为半透明。跳转需要当前播放器通过 Windows SMTC 提供有效时长并启用进度调节。
- **歌词和进度条配色** 使用 Material Design 3 从当前歌曲的封面提取颜色。已播放进度沿用歌词高亮色，未播放部分沿用较暗的配色。封面不可用时使用默认配色。
- **背景选项** 在实时预览中可选择「无背景」（默认）、「封面取色」或「模糊封面」。设置同时应用到预览和实体触控条，并自动保存。切歌时封面背景会交叉淡化，封面不可用时回到默认底色。关闭 Windows 动画效果后，背景会直接切换。
- **Touch Bar 自动息屏** 在实时预览下方设置息屏超时，默认 60 秒，设为 0 可停用。按 Android 类似时序，在超时前最多 7 秒（短超时按总时长的 20% 缩短）渐变到半亮度，超时到达后渐暗至黑屏。SMTC 歌曲或播放进度变化、触摸实体条或操作预览控件都会重新计时。息屏时实体条暂停刷新，第一次触摸只唤醒。
- **网易云音乐进度** 如果应用提示播放进度不可用，按 [InfLink-rs](https://github.com/apoint123/inflink-rs) 的说明安装并启用插件，然后重启网易云音乐。InfLink-rs 通过 SMTC 提供歌曲 ID 和播放时间轴。
- **媒体控制** 上一首、播放／暂停和下一首默认紧挨歌曲信息右侧。开启「编辑布局」后，可点击「左侧第二格」或「右侧媒体区」，选择「媒体控制」来移动按钮。关闭编辑后可调用当前播放器支持的 SMTC 操作。
- **紧凑布局** 右侧音量为 57 逻辑点、时钟为 60 逻辑点，参考 macOS 收起时的 Control Strip 键帽比例。默认左侧歌曲信息宽 158 点，中央歌词在两侧组件之间的可用空间内居中，编辑时为「留空」位置保留操作区域。文本按各自区域截断或横移。

## DFRDisplayKm-UMDF 显示驱动

DFRDisplayKm-UMDF 将原版 DFRDisplayKm 移植到 UMDF 2，在 Windows 用户态运行。Touch8 通过它向实体 Touch Bar 发送显示画面。

**无需开启 Windows 测试模式（`TESTSIGNING`），但 Windows 必须信任驱动包的签名证书。** 如果使用仓库脚本生成的自签名证书，请在安装驱动前将证书导入本地计算机的「受信任的根证书颁发机构」和「受信任的发布者」。

驱动源码、构建和安装说明见 [DFRDisplayKm-UMDF](https://github.com/awalol/DFRDisplayKm-UMDF)。

## 连接 T1 Touch Bar

1. 将运行 `touch8` 固件的 ESP32-P4 转接板通过 HUSB 连接到 Windows。A1706 面板由转接板供电并驱动。需要触摸时，按固件仓库的说明将 J79 固件嵌入并烧录。
2. 按 `DFRDisplayKm-UMDF` 仓库的安装说明，为 `USB\VID_05AC&PID_8600&MI_01` 安装签名的 `DFRDisplayUmdf.inf`。Touch8 转接板会直接提供 `MI_01`。`MI_00` 使用 Windows 的 HID 驱动。
3. 运行应用，查看预览下方的「T1 显示」和「T1 触摸」状态。显示状态在首帧获得驱动确认后变为「已连接」。应用会自动重试失去的连接。如果显示接口被占用，先关闭正在使用 Touch Bar 的其他应用。

实体触控条会实时应用布局，桌面的「编辑布局」开关只控制桌面预览的交互。实体条支持点按媒体键、点按音量键后拖动滑块，以及在音量键上长按或横滑。T1 的 HID 格式提供触点状态和坐标，因此实体音量手势使用按压时长和位移。

硬件路径按单台 `05AC:8600`、2170 × 60 的 Touch8/A1706 设备接入。验证范围为 Touch8 转接板。MacBook 内置 T1 iBridge 的 USB 配置和协议兼容性需要单独验证。

## 项目边界

| 项目 | 职责 |
| --- | --- |
| `Touch8.Core` | 定义组件、槽位、命中区域和音量手势，解析歌词并生成动画帧。`BarRenderer.Draw` 将相同的 `BarFrame` 绘制到给定尺寸的 `SKCanvas`。 |
| `Touch8.Windows` | 提供 Core Audio、Windows 媒体会话、在线歌词和 T1 硬件适配。后台渲染使用驱动的 RGB24 帧缓冲接口，HID 读取将触点映射到 `BarGeometry` 的逻辑坐标。 |
| `Touch8.App` | 提供 WinUI 3 管理界面、布局存储、Skia 预览和设备状态，并在调度线程处理桌面及实体条的手势和媒体操作。 |

## 上游调研

| 项目 | 可借鉴的部分 |
| --- | --- |
| [DFRDisplayKm](https://github.com/imbushuo/DFRDisplayKm) | Windows 显示驱动以及用户态帧更新示例。项目确认了 T2 机型，T1 支持在其说明中仍待验证。适合作为硬件显示适配起点。 |
| [mbp16-DFRContentHost](https://github.com/Naozumi520/mbp16-DFRContentHost) | Avalonia 用户态显示宿主，展示了 16 英寸机型的帧缓冲路径和分辨率差异。 |
| [MacBook-TouchBar-Windows](https://github.com/Gleb200/MacBook-TouchBar-Windows) | 基于 DFRDisplayKm 的 Windows 用户态宿主和控制面板，可用于比较输入、应用切换和媒体集成方案。 |
| [Lyrimuse](https://github.com/Yudaotor/lyrimuse/blob/main/lyrimuse/Sources/lyrimuse/UI/TouchBarPreviewStage.swift) | 参考在实时预览上点击特定区域，再打开对应设置弹层的交互方式。 |
| [TaskbarLyrics](https://github.com/ANYNC/TaskbarLyrics) | 参考媒体会话、歌词来源和渲染分层，以及当前歌词高亮和切行滚动。 |
| [Apple Touch Bar 使用说明](https://support.apple.com/guide/mac-help/use-the-touch-bar-mchlbfd5b039/mac) | 参考右侧功能栏和通过横滑调整音量的手势。 |
