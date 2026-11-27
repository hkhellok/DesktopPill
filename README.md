# DesktopPill · 桌面胶囊指示器

Windows 虚拟桌面的极简指示器：屏幕顶部中央一颗深色胶囊，显示**当前桌面的名字**和**第几个桌面**，需要时淡入、不用时完全隐形。

![效果](docs/pill.png)

## 特性

- **胶囊样式**：圆角药丸 + 桌面名 + 圆点序列（当前点是主题橙 `#E8590C`，切换瞬间有一圈外扩光环）
- **平时隐身**：默认完全透明；鼠标移入顶部中央热区（约 460×110）或切换桌面时淡入，离开 2 秒后淡出
- **点击穿透**：`WS_EX_TRANSPARENT`，胶囊不挡任何点击
- **跨桌面跟随**：用 `IVirtualDesktopManager::MoveWindowToDesktop` 把窗口搬到当前桌面，切到别的桌面也看得见
- **滚轮切换**：光标在热区内滚动滚轮 → 切上/下一个桌面，并吞掉这次滚轮（不会带着背后的窗口一起滚）
- **零依赖**：单个 `.cs` 文件，用系统的 `csc.exe` 编译，不需要 .NET SDK、不需要 Visual Studio

> 它是为了让 [VirtualDesktopSwitcher](https://github.com/choyy/VirtualDesktopSwitcher)（MIT）那排「◉ ○ ◌」符号不再挡在壁纸上而写的：胶囊自带背景，壁纸是亮是暗都读得清。两者可以一起用（VDS 管热键，DesktopPill 管显示），也可以只用其中一个。

## 它是怎么知道当前桌面的

读注册表（比任何未公开 COM 接口都稳，任务视图点选、触控板手势都能跟上）：

```
HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\VirtualDesktops
    CurrentVirtualDesktop   当前桌面的 GUID
    VirtualDesktopIDs       各桌面 GUID，顺序就是显示顺序
    Desktops\{GUID}\Name    桌面名（没起名就回退成「桌面 N」）
```

每 250ms 轮询一次，序号或名字变了就重新绘制。

## 切换桌面用的是谁

滚轮/热键切换是通过注入 **`Alt+序号`** 实现的——这要求本机装了 VirtualDesktopSwitcher（VDS）并保留了它 `Alt+1~4` 的默认热键。这样切换走的是 VDS 自己那条路径，动画和手感与原来一致（比模拟 `Ctrl+Win+←/→` 顺滑）。

> 如果你没有 VDS，把 `src/DesktopPill.cs` 里 `SwitchTo()` 的注入改成 `Ctrl+Win+←/→` 即可，代码里保留了 `>9` 号桌面的回退分支。

## 编译

```powershell
.\build.ps1
```

脚本调用 `C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe`，产物在 `dist\DesktopPill.exe`（约 16 KB）。

## 运行 / 开机自启

```powershell
Start-Process .\dist\DesktopPill.exe
```

要开机自启，把 `DesktopPill.exe` 的快捷方式丢进：

```
%APPDATA%\Microsoft\Windows\Start Menu\Programs\Startup
```

## 可调参数

都在 `src/DesktopPill.cs` 里，改完重新编译：

| 想改什么 | 位置 |
| --- | --- |
| 主题色 | `Color.FromArgb(255, 232, 89, 12)`（rgba） |
| 字号 | `new Font("Microsoft YaHei UI", 25f, ...)` |
| 胶囊高度 / 内边距 | `_h = 62`、`30f` 左右的 padding |
| 热区宽高 | `HotRect` 里的 `460`、`110` |
| 停留时长 | `AddSeconds(2)`（悬停离开、切换后的显示时间） |
| 淡入淡出速度 | `_vis += (... ) * 0.22f` |
| 轮询间隔 | `_poll.Interval = 250` |
| 位置 | `Place()` 里的 `(scr.Width - _w) / 2, 6` |

## 已知限制

- 只在主屏顶部居中显示（多屏/改位置需要动 `Place()`）
- 依赖 VDS 的 `Alt+N` 热键（见上）
- 桌面名太长时胶囊会变宽，没有做截断

## License

MIT
