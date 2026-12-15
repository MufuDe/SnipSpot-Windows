# SnipSpot for Windows

macOS 上那个 [SnipSpot](https://github.com/MufuDe/SnipSpot) 的 Windows 版。同一个作者（MufuDe）、同一套操作习惯、同一个图标，但代码是从头写的 C# / WinForms —— 两个平台没有共享代码，因为截图、窗口、剪贴板、热键这些底层完全是两套东西。

作者：**MufuDe** · macOS 版：[github.com/MufuDe/SnipSpot](https://github.com/MufuDe/SnipSpot) · Win 版就是这个仓库

## 和 macOS 版什么关系

| | macOS 版 | Windows 版（本仓库） |
| --- | --- | --- |
| 语言 / 框架 | Swift + AppKit + ScreenCaptureKit | C# + WinForms (.NET 8) |
| 打包 | 自签 .app + dmg | 单文件 .exe（自带运行时）+ 一键安装 .cmd |
| 快捷键 | F1 / ⌘F1 / F3 / ⇧⌘R | F1 / Ctrl+F1 / F3 / Ctrl+Shift+P |
| 共享代码 | 无 | 无 |

功能和交互是同一套设计，实现各写各的。以后两边会尽量一起加功能，但不保证 Windows 立刻跟上。

## 现在能做什么（0.1.0）

- **截屏**：F1 框选，松开进标注工具栏；Ctrl+F1 直接进剪贴板；托盘菜单也能点。
- **标注**：矩形 / 椭圆 / 箭头 / 画笔 / 文字 / 马赛克 / **序号标记**（1、2、3… 自动递增），6 色，Ctrl+Z 撤销。
- **选区调整**：拖 8 个把手改大小，拖选区上方的「拖动」条整体移动；空格收起工具栏只看图。
- **贴图**：F3 把剪贴板图片贴到屏幕上；左键拖、滚轮缩放、右键复制 / 保存 / 关闭；托盘一键隐藏全部。
- **四点透视校正**（Ctrl+Shift+P）：拖四个角框住拍歪的文档或屏幕，做真正的单应性变换拉直（不是裁剪、不是自由拉伸），右上角实时预览，Enter 出图并贴到屏幕上。
- **历史**：每次出图都在 `%APPDATA%\SnipSpot\history` 留一份，默认保留 100 张，设置里可改。
- **设置**：框完直接复制开关、气泡提示开关、历史张数。

还没做：滚动截屏、录屏 + 视频编辑器、OCR & 二维码、贴图阴影（Win 版暂时一律无阴影）。这些在 macOS 版已经有了，可以按需要搬过来。

## 安装

从 [Releases](../../releases) 下 `SnipSpot-0.1.0-win-x64.zip`，解压后：

1. 双击 `SnipSpot.exe` 就能用（自带 .NET 运行时，不需要装任何东西，Win10 / Win11 都行）。
2. 想装到开始菜单 + 开机自启：双击 `安装到开始菜单.cmd`。
3. 不想要了：双击 `卸载.cmd`。

第一次运行 Windows 会弹 SmartScreen「未知发布者」——因为没有代码签名证书，点「更多信息」→「仍要运行」。

ARM 设备（Surface Pro X、骁龙本）用 `win-arm64` 那个包。

## 快捷键

| 操作 | 键 |
| --- | --- |
| 截屏 | `F1` |
| 截屏并直接复制 | `Ctrl+F1` |
| 贴图（剪贴板图片） | `F3` |
| 四点透视校正 | `Ctrl+Shift+P` |
| 复制 / 保存 / 贴图 / 撤销 | `Enter` / `Ctrl+S` / `Ctrl+T` / `Ctrl+Z` |
| 切换工具 | `1`–`7` |
| 收起工具栏 | `空格` |
| 退出 | `Esc` |

## 从源码编译

需要 .NET 8 SDK（Windows 上直接 `dotnet`，macOS / Linux 上要 `EnableWindowsTargeting`，仓库里已经开好了，所以**在 macOS 上也能交叉编译出 Windows 的 exe**）：

```bash
dotnet publish -c Release -r win-x64 --self-contained true -o dist/win-x64
```

产物是单个 `SnipSpot.exe`（约 60 MB，自带运行时，压过体积）。想改回依赖系统运行时的瘦身版，把 `SelfContained` 改成 `false`，但那样每台机器都得装 .NET 8 Desktop Runtime。

## 代码结构

```
Program.cs            入口、单实例
TrayContext.cs        托盘图标、菜单、全局热键分发
Native.cs             Win32 互操作：RegisterHotKey、剪贴板
CaptureForm.cs        框选覆盖层 + 标注工具栏 + 导出
Tools.cs              标注模型与 GDI+ 绘制
PinForm.cs            贴图窗口
PerspectiveForm.cs    四点透视校正 + 单应性变换
SettingsForm.cs       设置窗口
Config.cs             设置与历史（%APPDATA%\SnipSpot）
assets/snipspot.ico   图标
```

## 已知限制

- 只在 Windows 上跑通了开发，**没有做代码签名**，所以每次更新都会再弹一次 SmartScreen。
- 目前是单显示器正常、多显示器按「每块屏幕一个覆盖层」实现，混合 DPI 的极端情况可能有偏差。
- 录屏、滚动截屏、OCR 都还没搬过来。

## 致谢

交互设计沿用 macOS 版，最初的手感来源见 [macOS 版 README 的致谢](https://github.com/MufuDe/SnipSpot#致谢)。本仓库代码全部自己写，MIT。