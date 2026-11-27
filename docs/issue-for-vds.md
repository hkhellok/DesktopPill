# 给 VDS 提的 issue：已提交

> 已提交为 https://github.com/choyy/VirtualDesktopSwitcher/issues/28 （2026-11-27）

仓库：https://github.com/choyy/VirtualDesktopSwitcher

## 标题

指示器新增显示模式：「悬停/切换时才出现，平时隐藏」

## 正文

### 场景

壁纸在屏幕顶部中央是一块接近纯白的光晕，白色符号直接贴在上面基本看不见；换成深色又和壁纸打架。更根本的问题是：**常驻指示器在不需要它的时候一直在抢注意力**，尤其是看视频、写代码这种长时间不切桌面的场景。

### 现状

「显示模式」目前是：总是显示 / 切换后显示 1s / 切换后显示 3s / 总是隐藏。

- 中间两档解决不了「想随时瞄一眼现在在第几个桌面」；
- 「总是隐藏」连状态都看不到，而且没法再悬停滚轮切换了。

### 建议

加一档 **`悬停/切换时显示`**：

- 平时指示器完全透明（不是隐藏窗口，保留一块约 460×110 的隐形热区在顶部中央）；
- 鼠标移入热区，或切换桌面时，淡入（150–250ms）；
- 鼠标离开 2 秒后淡出到 0；
- 热区保留现有的全部交互：滚轮切换、拖窗口到符号上移动窗口——这些行为在「透明」状态下照常工作；
- 视觉上可以做一次 alpha 动画，避免硬闪。

### 为什么值得做

- 指示器的价值在于「偶尔需要看一眼」，常驻反而是负担；自动隐藏能同时满足「干净」和「随时可查」。
- 和现有的「切换后显示 Ns」也能共存：加个勾选「悬停时也显示」即可。

### 参考实现

我用 WinForms 单文件写过一个原型，验证了这条路可行（分层窗口 `UpdateLayeredWindow` + `WS_EX_TRANSPARENT` 点击穿透 + 80ms 轮询光标是否在热区 + 线性淡入淡出）：

https://github.com/hkhellok/DesktopPill

如果 VDS 里加这个模式，DesktopPill 就可以退休了 : )

---

## English version

**Title:** Indicator: add a "show on hover / on switch only" display mode

**Body:**

My wallpaper is near-white at the top center, so the symbols are hard to read there, and more importantly a permanently visible indicator keeps drawing attention when I don't need it.

Current modes are: always / 1s after switch / 3s after switch / always hidden. The first three still show it when I don't want it; the last one hides it when I *do* want to glance at it, and hovering no longer works for scroll-switching.

Suggestion: add a mode where the indicator is fully transparent by default (keeping an invisible ~460×110 hot zone at the top center), fades in on mouse-enter or on desktop switch, and fades out 2s after the mouse leaves. The hot zone should keep working for wheel switching and window-drag-to-symbol.

Reference implementation (single-file WinForms prototype, layered window + click-through + hover polling + alpha fade): https://github.com/hkhellok/DesktopPill
