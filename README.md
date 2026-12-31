# 牛马视界 · Workhorse Vision

> 牛马的视界：干活的间隙，眼睛想看点别的。鼠标在，视频在；鼠标走，视频藏。

一个 Windows 悬浮视频小窗：**鼠标在窗口内播放，鼠标移开自动暂停并隐藏，移回来自动续播。**
在 [FloatVideo](https://github.com/gggggjkj/FloatVideo)（MIT）基础上改造，交互思路借鉴了
红果桌面版的隐身唤醒、game-pip 的选片大窗、FluxBrowser 的老板键与断点续播，
代码为在本项目底座上重新实现，未复制上述 GPL 项目的代码。

## 下载

可执行文件在 Releases：https://github.com/chainTwostar/workhorse-vision/releases/latest
下载 `WorkhorseVision-win-x64.exe` 双击运行。

## 功能

- **悬停隐身（默认）**：鼠标移出窗口 0.1 秒后暂停并隐形（点击穿透到下面的软件），
  鼠标移回原窗口位置停留一下，自动显形续播。
- **悬停托盘**：工具栏可切换。鼠标离开暂停并缩进系统托盘，快捷键或双击托盘图标唤起；
  也可以完全关闭悬停隐藏，当普通置顶小窗用。
- **选片大窗**：点「选片大窗」（Ctrl+Alt+G）放大窗口打开 Bilibili，可登录、搜索、点进视频；
  进入视频页后点「播放此页」，自动缩回悬浮小窗播放。地址栏可输入任意网址（如 youtube.com），
  登录状态保留。
- **历史记录与续播**：地址栏下拉是最近 20 条记录，带续播时间点，点选直接接着看；
  播放位置每 5 秒保存，播完自动清零。
- **本地文件**：点「打开文件」（Ctrl+Alt+O）或把视频拖进窗口，自动生成同文件夹播放列表，
  上一集/下一集切换，播完自动连播下一集。MP4/WebM 最稳，MKV/AVI 等可能受浏览器内核限制。
- **粘贴链接**：支持 MP4/WebM 直链、YouTube、Bilibili（含 b23.tv 短链、分 P 菜单）、倍速。
- **老板键**：Ctrl+Alt+B 一键隐藏暂停，隐藏期间只响应唤起键。
- 全局快捷键均可在 ⚙ 设置里自定义；窗口置顶、拖动、缩放、位置记忆；托盘菜单管理。

## 快捷键（默认）

| 功能 | 快捷键 |
|---|---|
| 播放/暂停 | Ctrl+Alt+Space |
| 倒转/快转 10 秒 | Ctrl+Alt+←/→ |
| 音量 -/+ | Ctrl+Alt+↓/↑ |
| 显示/收起窗口 | Ctrl+Alt+H |
| 老板键 | Ctrl+Alt+B |
| 选片大窗/播放此页 | Ctrl+Alt+G |
| 打开本地文件 | Ctrl+Alt+O |
| 上一集/下一集（本地） | Ctrl+Alt+PgUp/PgDn |

## 运行要求

Windows 10/11 x64，Microsoft Edge WebView2 Runtime（Win11 / 较新 Win10 自带）。
单文件 exe 双击运行，无需安装。设置保存在 `%LOCALAPPDATA%\FloatVideo\settings.json`，
与原版 FloatVideo 兼容，老设置会自动补齐新快捷键。

## 从源码构建

需要 .NET SDK，在仓库根目录执行：

```powershell
dotnet publish FloatVideo.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None
```

仓库也带了 GitHub Actions 工作流（`.github/workflows/build.yml`），
推送或打 `v*` 标签时在 Windows 环境自动构建单文件 exe。

## 更新记录

### v1.4.0
- 修复移开鼠标仍不暂停：根因是地址栏焦点守卫挡在移出判断之前，贴链接回车后
  地址栏保持焦点，移开永远走不到隐藏分支。现在鼠标在窗口外时焦点不再阻挡。
- 暂停改为“执行并确认”：等网页播放器真的停了（带重试）才隐藏；
  B站暂停指令发给所有含 video 的 frame，不再只命中第一个。
- 悬停决策抽为纯逻辑 HoverLogic 并附自动测试（tests/HoverLogicTests，15 项）。

### v1.3.0
- 删除上一集/下一集按钮，改为自动续播：本地同文件夹播完自动下一个，B站多P播完自动下一P。
- 开发过程文档新增「播放原理」一节：说明没有解析提取播放链接，走的是官方嵌入播放器。

### v1.2.0
- 修复鼠标移开后没有自动暂停：改为先发暂停指令再隐藏，不再等查询结果；
  悬停语义绝对化——鼠标在窗口内自动播放，移开自动暂停。
- 右键窗口显示/隐藏控制界面（选项卡）；载入视频后自动隐藏控制界面，播放时仅显示画面。
- 画面铺满整个窗口（cover 裁切填充），两边不再留黑边。

### v1.1.0
- 鼠标移开隐藏延迟从 0.6 秒改为 0.1 秒，反应更跟手。
- 修复托盘唤起后鼠标不在窗口内仍自动播放、点外部不隐藏：现在唤起后鼠标不在窗口内不自动播放，
  点击窗口外部立即暂停隐藏，1.2 秒内鼠标不移进来自动收起。
- 界面美化：去掉左上角标题、统一深色配色与橙色强调、按钮优化；删除剪贴板载入功能。
- 新增专属图标（牛角 + 眼睛 + 播放键），exe、任务栏与托盘统一显示。

### v1.0.0
首版：悬停隐身/托盘、选片大窗、老板键、历史断点续播、本地播放列表。

## 开发过程

这个项目是怎么从一个想法一步步定型的，见 [docs/开发过程.md](docs/开发过程.md)：
最初的长按按键方案、四个现成方案的逐项对比、为什么选混合路线、每个功能对应的实现要点。

## 协议与致谢

MIT License。底座为 gggggjkj 的 FloatVideo；交互思路参考了
[jackotom/hongguo-drama](https://github.com/jackotom/hongguo-drama)（隐身唤醒）、
[OldSaltFish/game-pip](https://github.com/OldSaltFish/game-pip)（选片大窗）、
[DHJComical/FluxBrowser](https://github.com/DHJComical/FluxBrowser)（老板键、续播），
在此致谢。
