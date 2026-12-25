<div align="center">

<a href="README.md"><img src="https://img.shields.io/badge/English-3A3A3C?style=for-the-badge" alt="English"></a>
<a href="README.zh-CN.md"><img src="https://img.shields.io/badge/%E7%AE%80%E4%BD%93%E4%B8%AD%E6%96%87-0A84FF?style=for-the-badge" alt="简体中文"></a>

<img src="docs/icon.png" width="96" alt="BrimDeck 图标">

# BrimDeck - Windows 灵动岛

BrimDeck 是 Windows 11 上的灵动岛，在屏幕顶部集中显示 AI 编程工具的额度与用量、Agent 的会话状态、应用通知、正在播放的音乐、天气、系统读数和无线设备电量，并提供日程待办、剪贴板记录与文件中转。<br>
平时收起在屏幕顶部，只在需要时展开。<br>
Windows 原生应用，使用 C# 与 WPF 开发，注重性能与流畅度。

[![下载](https://img.shields.io/badge/下载-Windows%2011%20x64-9CB9FF?style=flat-square)](https://github.com/MoFeng2223/BrimDeck/releases/latest)
[![最新版本](https://img.shields.io/github/v/release/MoFeng2223/BrimDeck?style=flat-square&label=%E6%9C%80%E6%96%B0%E7%89%88%E6%9C%AC&color=98DBB0)](https://github.com/MoFeng2223/BrimDeck/releases/latest)
[![许可证](https://img.shields.io/badge/许可证-Apache%202.0-E5A385?style=flat-square)](LICENSE)
![界面语言](https://img.shields.io/badge/界面-简体中文%20%7C%20English-B9A8FF?style=flat-square)

<p><a href="#功能">功能</a> · <a href="#安装">安装</a> · <a href="#快速开始">快速开始</a> · <a href="#隐私">隐私</a> · <a href="#常见问题">常见问题</a> · <a href="#交流">交流</a> · <a href="#参与开发">参与开发</a> · <a href="README.md">English</a></p>

<img src="docs/zh-CN/images/hero.webp" width="100%" alt="BrimDeck 从屏幕顶部的刘海展开为 AI 用量面板，依次切换到音乐页、系统监控页、剪贴板与文件中转页、设备电量页、天气页、通知页和计划页，最后收起">

</div>

## 为什么选择 BrimDeck

- **额度集中显示**：在一个面板里查看 Claude、Codex、Grok Build、Antigravity 等工具的剩余额度、重置时间和用量，不用再分别打开网页、命令行或客户端。
- **Agent 状态与审批**：Claude Code、Codex 等工具的会话是否在运行、是否等待审批，在屏幕顶部就能看到；需要审批或回答提问时，可以直接在岛上处理。
- **通知集中显示**：Windows 系统通知、聊天应用（QQ、微信等）的消息和邮件，直接在岛上显示。一键添加邮件日程、一键复制验证码。
- **媒体控制**：收起时可显示专辑封面、音频律动条与同步歌词；展开即可切歌、暂停或拖动进度条，不必切出当前窗口。
- **天气**：随时查看当前气温、逐小时与多日预报；快要下雨、下雪，或当地发布暴雨、大风等气象预警时，都会及时提醒。
- **日程与待办**：在日历上安排日程、待办事项和每日便签，到了设定时间自动弹出提醒，收起时也能常驻显示接下来的安排。
- **系统监控**：把 CPU、显卡、内存占用和实时网速放在屏幕顶部，不用打开任务管理器也能随时掌握电脑负载；展开还能查看硬件温度、硬盘状态与占用最高的应用。
- **设备电量**：集中查看无线鼠标、键盘、耳机和手柄的剩余电量，不必分别打开各品牌驱动软件；低电量时自动变色并弹出提醒。
- **剪贴板与文件中转**：复制过的文字和图片单击即可再次粘贴；文件拖到面板上暂存，需要时再拖出或粘贴。
- **全屏免打扰**：全屏玩游戏或看视频时自动隐藏，避免误触展开；游戏中想要保留显示还可以开启鼠标穿透，可在设置中调整。
- **悬停展开**：平时收起在屏幕顶部，鼠标移上去即展开，移开即收起。
- **Windows 原生**：基于 .NET 与 WPF 构建，以较低的资源占用提供流畅的动画体验。

## 功能

### 收起形态

BrimDeck 平时位于屏幕顶部中央，提供刘海（默认）、胶囊和指示条三种样式。

<table>
  <tr>
    <td align="center"><img src="docs/zh-CN/images/compact-notch.png" width="265" alt="刘海"><br>刘海（默认）</td>
    <td align="center"><img src="docs/zh-CN/images/compact-capsule.png" width="258" alt="胶囊"><br>胶囊</td>
    <td align="center"><img src="docs/zh-CN/images/compact-line.png" width="128" alt="指示条"><br>指示条</td>
  </tr>
</table>

- 刘海与胶囊通过配额环显示各工具的配额使用率。配额环可以选择单环（默认）或多环：多环时每个工具最多显示三个同心环，每个环显示哪一项额度可以自行选择；配额环和展开面板的进度条可以显示已用额度或剩余额度；环内可以显示工具显示名称的首字母（默认关闭）。还支持音乐预览，可显示封面、律动条、歌名或当前歌词。

  <img src="docs/zh-CN/images/compact-notch-lyrics.png" width="416" alt="刘海中显示歌词">

- 刘海与胶囊可以显示时间和日期，与配额环或音乐一起显示时位于右侧，单独显示时居中；可以自定义配色。

  <img src="docs/zh-CN/images/compact-clock.png" width="506" alt="刘海中的时间：简约、数码管、衬线样式位于配额环右侧，单独显示时居中">

- 某个工具的配额使用率升到预警（70%）或告警（90%）时，以通知形式在岛上显示名称、比例和重置时间，并记入通知页；可在设置中关闭。

  <img src="docs/zh-CN/images/compact-alert.png" width="399" alt="配额提醒：Claude 5 小时已用 91%">

- 刘海与胶囊可以显示系统读数，与配额环、音乐并排显示。

  <img src="docs/zh-CN/images/compact-monitor.png" width="495" alt="刘海中的系统读数：配额环旁显示核心柱、CPU、内存、GPU 与网速">

- 刘海与胶囊可以显示无线设备的电量，以及文件中转中的文件数量。

  <img src="docs/zh-CN/images/compact-devices.png" width="480" alt="刘海中的设备电量与文件中转：配额环旁显示文件数量，以及鼠标、键盘、耳机、手柄的电量环">

- 刘海与胶囊可以显示 Agent 会话的状态（运行中、待批准等），以及未读通知的数量和来源，包括 QQ、微信等应用的消息和已连接邮箱的新邮件。

  <img src="docs/zh-CN/images/compact-notices.png" width="328" alt="刘海中的 Agent 与通知：配额环旁是三个 Agent 会话的图标与“待批准”，以及飞书、Gmail、微信、Outlook 的图标与未读数 4">

- 刘海与胶囊可以显示今天的日程、待办或便签，默认自动显示此刻最需要看的一项，例如正在进行的日程和剩余时间。

  <img src="docs/zh-CN/images/compact-agenda.png" width="339" alt="刘海中的日程：配额环旁显示正在进行的“和小林对设计稿”，还剩 40 分钟">

- 刘海与胶囊可以显示当前的天气和气温。

  <img src="docs/zh-CN/images/compact-weather.png" width="227" alt="刘海中的天气：配额环旁显示多云图标和 12°C">

- 大小和位置都可以调整：拖动两端的把手调整宽度，双击切换自适应宽度；拖动展开面板顶部、时间上方的把手即可移动位置；可以贴靠屏幕的四条边，也可以放进任务栏。

  <img src="docs/zh-CN/images/compact-taskbar.png" width="100%" alt="任务栏左端的胶囊：浅色主题、背景半透明，显示 CPU、内存、GPU、网速和设备电量环，任务栏中间是开始按钮和应用图标">

- 多台显示器可以分别使用不同的形态，也可以按正在使用的应用自动切换。
- 可以像普通窗口一样被遮挡，也可以强制置顶。
- 窗口最大化时默认切换为指示条，全屏时默认隐藏；也可以开启鼠标穿透，点击会穿过 BrimDeck，适合玩游戏。

### AI 用量

<img src="docs/zh-CN/images/usage.png" width="100%" alt="AI 用量页：Claude、Codex、Grok Build、Antigravity 四列配额">

<img src="docs/zh-CN/images/details.png" width="100%" alt="模型明细页：按应用和模型列出 Token 用量与费用">

- 按工具分列展示套餐、配额使用率与重置倒计时，最多同时显示 7 个工具。
- 每列底部汇总今日和最近 7 天的 Token 用量与费用估算。
- 可查看各模型的用量与费用明细和用量趋势图，支持按工具和日期范围统计。

可自定义配额提供商，并分别设置各列的配额与用量统计来源，详见[支持的工具](docs/zh-CN/ai-tools.md)。

### 音乐

<img src="docs/zh-CN/images/music.png" width="86%" alt="音乐页：封面、歌名、歌词、进度条和播放控制">

- 显示歌曲信息、同步歌词与播放进度，支持播放控制、播放模式切换，以及受支持播放器的进度调节。
- 支持同时接入多个播放器，可手动切换或固定显示其中一个，也可以忽略不想显示的应用。
- 律动条可以随声音流动，也可以按音高从低到高显示频谱；长度与颜色可以调整。
- 收起和展开时可以分别选择背景：无、模糊封面或封面色晕。
- 在音乐页上拖动鼠标或用触控板双指滑动，可以切换歌曲、切换播放器或调节音量。

支持接入 Windows 系统媒体控制的播放器，并对网易云音乐、QQ 音乐、Apple Music、酷狗音乐、汽水音乐和波点音乐做了专门适配，详见[播放器支持](docs/zh-CN/music-players.md)。

### 系统监控

<img src="docs/zh-CN/images/monitor.png" width="100%" alt="系统监控页：CPU 占用、温度与各核心使用率，GPU、内存、网速、硬盘、整机功耗与电池，以及占用最高的应用">

- 实时显示 CPU、GPU、内存的占用和网络速度，以及每个核心的使用率；有多块显卡时可以选择显示哪一块。
- 按 CPU、内存或 GPU 列出占用最高的应用，点击应用可查看详情。
- 显示内置硬盘的读写速度、利用率与已用空间，以及整机功耗和笔记本、平板的电池电量。
- 可选显示 CPU、GPU 和固态硬盘的温度，以及前台程序的帧率。
- 在“设置 › 系统监控”中选择展开页显示哪些读数及先后顺序；页面按选择自动排版，没有选中的读数不会被读取。
- 配色默认跟随面板主题，也提供多种预设配色，并支持自定义。

各项读数的来源与限制，详见[系统监控的读数](docs/zh-CN/system-monitor.md)。读不到 CPU 温度或功耗的电脑，可以启用[增强传感器](docs/zh-CN/enhanced-sensors.md)。

本页参考并改编自 Nongfsq 的 macOS 系统监控 [ftop](https://github.com/Nongfsq/ftop)（MIT 许可证）。

### 设备电量

<img src="docs/zh-CN/images/devices.png" width="100%" alt="设备电量页：鼠标、键盘、耳机、AirPods 和手柄各有一个电量环，下方是电量、名称与状态">

- 显示已连接的无线鼠标、键盘、耳机、手柄和触控笔的电量；AirPods 分别显示左右耳与充电盒。
- 电量偏低和电量低时分别用预警色和告警色显示，充电时显示闪电标记；两个阈值可以调整。
- 设备接入、电量降到预警或告警阈值、充电达到 80% 时，在岛上短暂提示。
- 可以开启“电量时间估计”，估计设备还能使用多久、充满还需多久（默认关闭）。
- 可以为设备改名、调整顺序和颜色，并分别选择是否在展开页和收起时显示。
- 只读取电量，不会改动设备或系统设置。

支持的连接方式、品牌与型号，详见[设备电量支持](docs/zh-CN/devices.md)。

### 剪贴板与文件中转

<img src="docs/zh-CN/images/clipboard.png" width="100%" alt="剪贴板与文件中转页：左栏是复制过的文字、链接、代码、图片和颜色，右栏是暂存的文件及其大小">

- **剪贴板**：记录复制过的文字和图片，单击即可粘贴到正在使用的窗口；链接、代码和颜色值按各自的样式显示。
- 记录只保存在本机，默认在退出 BrimDeck 时清除，也可以设为保留 1 天、7 天或 30 天；放入“常用”或一直保留的分类的内容不会清除。可以指定不记录的应用。
- **文件中转**：把文件拖到刘海、胶囊或面板上即可暂存，之后单击粘贴到当前窗口、拖到需要的位置，或双击打开。只记录文件的位置，不复制文件。
- 两栏都可以建立分类并设置自动归类的规则，也可以一起搜索。
- 剪贴板可以与局域网中的另一台电脑、微信输入法或豆包输入法同步（测试功能），见[剪贴板同步](docs/zh-CN/clipboard-sync.md)。

操作方法与设置，详见[剪贴板与文件中转](docs/zh-CN/clipboard.md)。

### 通知与 Agent

<img src="docs/zh-CN/images/notices.png" width="100%" alt="通知页：左侧是 Outlook 发来的新邮件通知，显示主题、正文和读出的会议时间；右侧依次列出 Outlook、QQ 产品群、Claude Code 和 Codex 的通知">

- 可以接收 Windows 系统通知，并对 QQ、微信等聊天应用做了专门适配。
- 可以连接 Outlook、Gmail 等邮箱，新邮件显示为通知。
- 连接 Claude Code、Codex 等 AI 编程工具后，显示各会话的状态；需要审批或回答时，可以直接在岛上处理。

详见[通知](docs/zh-CN/notices.md)、[Agent](docs/zh-CN/agents.md) 与[邮箱](docs/zh-CN/mail.md)。

### 计划

<img src="docs/zh-CN/images/planner.png" width="100%" alt="计划页：左侧是月历，右侧是当天的日程列表，显示时间、状态和提醒">

- 左侧是月历，右侧可以为所选日期添加日程、待办和便签。
- 日程是有具体时间的安排，可以设置重复和提醒，到时在岛上提醒。
- 待办是需要完成的事项，可以放在某一天，也可以设为长期。
- 便签每天一份，用来记录当天的内容。

详见[计划](docs/zh-CN/planner.md)。

### 天气

<img src="docs/zh-CN/images/weather.png" width="100%" alt="天气页：左栏是当前温度、天气、两小时降水条与体感、湿度、风和空气质量，右栏是逐小时的气温曲线与降水概率">

- 左栏显示当前温度、天气、今天的温度范围，以及体感、湿度、风和空气质量；有气象预警或两小时内有降水时，在这里显示预警和逐 5 分钟的降水条。
- 右栏可以切换逐小时预报、多日预报和详情。逐小时曲线可以向前查看今天已经过去的时段，向后最多查看 72 小时，具体取决于数据来源。
- 可以使用当前位置，也可以自己添加城市，在页面上切换。
- 将要下雨或下雪，或者所在位置发布暴雨、大风、高温等气象预警时，会在左栏显示，也会在岛上提醒。

可以填写自己的和风天气 API Key，获取更详细的天气数据。详见[天气](docs/zh-CN/weather.md)。

### 面板主题

<img src="docs/zh-CN/images/themes.png" width="100%" alt="同一个 AI 用量页在深色、浅色、海岛假日 2、像素方块、赛博朋克：边缘行者主题，以及一个自定义主题示例下的样子">

- 内置深色、浅色、One Dark Pro、GitHub Dark、GitHub Light、Dracula、Night Owl、海岛假日、像素方块、赛博朋克：边缘行者等主题；海岛假日主题按本地时间在白天和夜间外观之间切换。
- 可以在设置的“面板主题”页修改背景、前景、强调色等颜色，并保存为自定义主题；也可以按[主题制作指南](docs/zh-CN/themes.md)编写主题文件。
- 界面字体可以换用系统中已安装的字体，面板的背景透明度也可以调整（设置 › 常规 › 外观与语言）。

### 更多设置

- **快捷键**：展开或隐藏面板、打开指定页面、切换收起样式、移动位置与调整大小等，都可以设置全局快捷键（设置 › 快捷键）。用快捷键打开的面板会获得键盘：Tab 和方向键在控件间移动，回车和空格按下控件，Esc 或再按一次快捷键关闭面板，并把键盘还给原来所在的窗口。
- **展开方式**：可选悬停展开或点击展开（设置 › 常规 › 悬停与动画）。
- **鼠标穿透模式**：开启后悬停不再展开面板，鼠标点击会穿过面板，只能用快捷键展开，适合玩游戏时使用（设置 › 常规 › 兼容性）。也可以在窗口最大化、全屏或与 BrimDeck 重叠时自动开启（设置 › 常规 › 窗口行为），在指定应用运行或位于前台时开启（设置 › 显示器与配置），或按住“临时鼠标穿透”快捷键时开启。
- **OLED 防烧屏**：开启后，收起的面板每 2 分钟移动 1 个像素，减轻 OLED 屏幕长期显示相同内容造成的残影（设置 › 常规 › 窗口行为，默认关闭）。
- **缩放**：面板可按 100% 或 150% 显示，适配高分辨率屏幕。
- **资源占用**：提供省资源、平衡、流畅三档（设置 › 常规 › 启动与资源占用）。

## 安装

需要 Windows 11（x64）。对 Windows 10（2004 及以上版本）提供有限支持。

1. 从 [Releases](https://github.com/MoFeng2223/BrimDeck/releases/latest) 下载以下任一文件：
   - 安装版：`BrimDeck-<版本>-Setup.exe`，运行后按提示安装。
   - 免安装版：`BrimDeck-<版本>-Portable-x64.zip`，解压后运行 `BrimDeck` 文件夹中的 `BrimDeck.exe`。
2. 如出现“Windows 已保护你的电脑”提示，点击“更多信息”→“仍要运行”。

两种版本都可以在应用内更新，设置和数据都保存在 `%LOCALAPPDATA%\BrimDeck`。

- 应用内更新默认只提示正式版；在设置的“关于 BrimDeck”页开启“接收测试版更新”后，也会提示测试版。
- 免安装版放在需要管理员权限才能修改的文件夹（例如 `C:\Program Files`）中时，更新会请求管理员确认。

## 快速开始

1. 安装并启动 BrimDeck 后，面板会出现在主显示器顶部中央，默认显示 Claude 和 Codex。
2. 将鼠标移到面板上即可展开，移开鼠标或按 Esc 收起。
3. 点击展开面板左上角的页面切换按钮，在 AI 用量、音乐、系统监控、剪贴板与文件中转、设备电量、天气、通知、计划之间切换；不需要的页面可以在“设置 › 展开外观”中关闭或调整顺序。
4. 点击展开面板右上角的设置按钮，即可添加工具或调整设置；也可在展开的面板上点击右键，或双击系统托盘图标、通过托盘图标的右键菜单进入设置。

## 卸载

- 安装版：前往 Windows 设置中的“应用”卸载。
- 免安装版：先在设置中关闭开机自启动（如已开启），再删除它的文件夹。

如需同时删除设置和数据，再删除 `%LOCALAPPDATA%\BrimDeck`。启用过增强传感器的，卸载安装版时会一并删除传感器服务；免安装版请先在“设置 › 增强传感器”中停用。

## 隐私

- 仅读取应用已有的登录状态与用量记录，不会修改、续期或注销它们的登录。
- 读取的登录令牌仅在内存中使用，不写入磁盘；手动填写的 API 密钥使用 Windows 的加密功能保存在本机。
- 剪贴板记录、文件中转的列表、日程与待办只保存在本机，不会上传。
- 通知与 Agent 的会话状态只在本机处理；通知历史使用 Windows 的加密功能保存。
- 仅在获取配额与用量、同步模型单价、获取歌词与封面、获取天气、读取已连接的邮箱、检查更新时联网，不会上传会话内容，也不会收集使用数据。

读取了哪些文件、会连接哪些地址，详见[数据与隐私](docs/zh-CN/privacy.md)。

## 常见问题

**某个工具显示"未连接"或"等待更新"怎么办？**
请确认该工具已在这台电脑上登录；例如 Antigravity 读取配额时需要桌面版或 IDE 正在运行，或者 Antigravity CLI 已登录。BrimDeck 读取不到数据时，只显示实际状态，不会显示虚假的数值。

**显示的费用是我实际支付的金额吗？**
不是。费用按接口金额或公开的模型单价计算，适合用来了解用量高低；订阅套餐的实际扣费以各服务商的账单为准。

**系统监控为什么没有 CPU 温度或功耗？**
很多电脑的 Windows 不提供这两项数据。可以在“设置 › 增强传感器”中启用增强传感器，或同时运行 HWiNFO、LibreHardwareMonitor，详见[增强传感器](docs/zh-CN/enhanced-sensors.md)。

**我的鼠标、键盘或耳机没有显示电量？**
设备需要处于连接状态，并且属于[设备电量支持](docs/zh-CN/devices.md)中列出的连接方式或型号。没有列出的设备，欢迎在 [Issues](https://github.com/MoFeng2223/BrimDeck/issues) 中反馈型号。

**动画或律动条一直没有效果？**
请确认 BrimDeck 的“设置 › 常规 › 悬停与动画 › 启用动画”已打开。关闭它，或 Windows 使用高对比度时，展开动画、律动条与文字滚动都会停止。Windows 自己的“动画效果”开关不影响 BrimDeck。

**收不到某个应用的通知？**
BrimDeck 读取的是应用发给 Windows 的通知。请确认该应用自己的桌面通知已开启，并在 Windows 的“设置 › 系统 › 通知”中允许它发送通知、关闭“请勿打扰”。微信、钉钉、飞书不发送 Windows 通知，提示方式见[通知](docs/zh-CN/notices.md#常用聊天应用)。

**Agent 的会话没有显示在岛上？**
需要先在“设置 › 通知 › Agent”中为该工具安装钩子。部分工具安装后还要在工具中完成一两步，例如 Codex 需要在 `/hooks` 中审阅并信任 BrimDeck 的钩子，详见 [Agent](docs/zh-CN/agents.md)。

## 交流

BrimDeck 交流群：1132738200

使用 QQ 扫描下方二维码加入群聊。

<img src="docs/zh-CN/images/qq-group.jpg" width="280" alt="BrimDeck QQ 交流群入群二维码，群号 1132738200">

## 参与开发

欢迎通过 [Issues](https://github.com/MoFeng2223/BrimDeck/issues) 反馈问题、提出功能建议，或申请适配更多工具、播放器与设备，也欢迎提交 Pull Request 参与开发。

- Pull Request 不要直接合入 `main`：
  - 新功能和一般修复以 `dev` 分支为目标。
  - 某个版本进入测试阶段后，会有对应的 `release/<版本>` 分支（例如 `release/1.3.0`）。针对这个版本的问题修复以该分支为目标；该分支只接受问题修复，不接受新功能。
- 后续规划见 [BrimDeck 路线图](https://github.com/MoFeng2223/BrimDeck/discussions/57)。功能建议可以在帖子下讨论，想认领其中某项功能时，也可以直接在帖子下留言。其他话题可以在 [Discussions](https://github.com/MoFeng2223/BrimDeck/discussions) 中讨论。

## 许可证

BrimDeck 采用 [Apache License 2.0](LICENSE)。第三方组件的许可证见 [ThirdPartyNotices.txt](src/BrimDeck/ThirdPartyNotices.txt)。

- 系统监控页参考并改编自 Nongfsq 的 [ftop](https://github.com/Nongfsq/ftop)，ftop 采用 MIT 许可证，感谢原作者。
- 天气页点阵天空样式与 7×7 点阵图标移植自 jiuyang5354 的 [bilibili-margin](https://github.com/jiuyang5354/bilibili-margin)（MIT 许可证），其本身改编自 vijayksingh 在 21st.dev 发布的 [Weather Widget](https://21st.dev/@vijayksingh/components/weather)（MIT 许可证），感谢各位作者。
- 设备电量的部分协议移植自多个开源项目，名单见[设备电量支持](docs/zh-CN/devices.md#致谢)，感谢各位作者。
- BrimDeck 内置的第三方应用、邮箱服务与 AI 编程工具图标（如微信、QQ、Gmail、Outlook、Claude、Grok Build）是各自所有者的商标，只用于标明所属的应用或服务，不在 Apache License 2.0 的许可范围内。
