<div align="center">

<a href="README.md"><img src="https://img.shields.io/badge/English-0A84FF?style=for-the-badge" alt="English"></a>
<a href="README.zh-CN.md"><img src="https://img.shields.io/badge/%E7%AE%80%E4%BD%93%E4%B8%AD%E6%96%87-3A3A3C?style=for-the-badge" alt="简体中文"></a>

<img src="docs/icon.png" width="96" alt="BrimDeck icon">

# BrimDeck - A Dynamic Island for Windows

BrimDeck is a Dynamic Island for Windows 11 that brings your AI coding tool quotas and usage, your agents' sessions, app notifications, the music you are playing, the weather, system readings and wireless device batteries together at the top of the screen, with events and to-dos, a clipboard history and a file transfer.<br>
It stays collapsed at the top of the screen and opens only when you need it.<br>
A native Windows app built with C# and WPF, designed for performance and smoothness.

[![Download](https://img.shields.io/badge/Download-Windows%2011%20x64-9CB9FF?style=flat-square)](https://github.com/MoFeng2223/BrimDeck/releases/latest)
[![Latest release](https://img.shields.io/github/v/release/MoFeng2223/BrimDeck?style=flat-square&label=Latest&color=98DBB0)](https://github.com/MoFeng2223/BrimDeck/releases/latest)
[![License](https://img.shields.io/badge/License-Apache%202.0-E5A385?style=flat-square)](LICENSE)
![Interface languages](https://img.shields.io/badge/Interface-English%20%7C%20%E7%AE%80%E4%BD%93%E4%B8%AD%E6%96%87-B9A8FF?style=flat-square)

<p><a href="#features">Features</a> · <a href="#install">Install</a> · <a href="#quick-start">Quick start</a> · <a href="#privacy">Privacy</a> · <a href="#faq">FAQ</a> · <a href="#community">Community</a> · <a href="#contributing">Contributing</a> · <a href="README.zh-CN.md">简体中文</a></p>

<img src="docs/en-US/images/hero.webp" width="100%" alt="BrimDeck opens from the notch at the top of the screen into the AI usage panel, switches to the music, system monitor, clipboard and file transfer, device batteries, weather, notices and planner pages, then collapses">

</div>

## Why BrimDeck

- **All quotas in one place**: See the remaining quota, reset times and usage of Claude, Codex, Grok Build, Antigravity and more in one panel, instead of opening each website, command line or app.
- **Agent status and approvals**: See at the top of the screen whether your Claude Code or Codex sessions are running or waiting for approval; approve or answer a question right on the island.
- **Notifications in one place**: Windows notifications, chat messages and mail show right on the island. Add an event from a mail or copy a verification code in one click.
- **Media control**: While collapsed, show the album cover, an equalizer and synced lyrics; expand to change tracks, pause or seek without leaving the window you are in.
- **Weather**: Check the current temperature and the hourly and daily forecast at any time; get a heads-up when rain or snow is on the way or a storm, wind or other weather warning is issued for your area.
- **Events and to-dos**: Plan events, to-dos and a daily note on a calendar, get reminded when it is time, and keep what is next in view while collapsed.
- **System monitor**: Keep CPU, GPU and memory use and network speed at the top of the screen to know how hard your PC is working without opening Task Manager; expand for hardware temperatures, drive status and the busiest apps.
- **Device batteries**: See the batteries of your wireless mouse, keyboard, headset and controller in one place, without opening each brand's software; get a color change and a notice when one runs low.
- **Clipboard and file transfer**: Paste text and pictures you copied earlier with one click; drop files on the panel to hold them, then drag them out or paste them when needed.
- **No interruptions in full screen**: Hides automatically while you play full-screen games or watch full-screen video, so it never opens by accident; to keep it in view while gaming, turn on mouse pass-through. Adjustable in settings.
- **Open on hover**: Stays collapsed at the top of the screen; move the pointer over it to open it, and move away to close it.
- **Native Windows**: Built on .NET and WPF to deliver smooth animation with low resource use.

## Features

### Collapsed styles

BrimDeck sits at the top center of the screen and comes in three styles: Notch (default), Capsule and Indicator.

<table>
  <tr>
    <td align="center"><img src="docs/en-US/images/compact-notch.png" width="265" alt="Notch"><br>Notch (default)</td>
    <td align="center"><img src="docs/en-US/images/compact-capsule.png" width="258" alt="Capsule"><br>Capsule</td>
    <td align="center"><img src="docs/en-US/images/compact-line.png" width="128" alt="Indicator"><br>Indicator</td>
  </tr>
</table>

- Notch and Capsule show each tool's quota usage as rings. Choose one ring per tool (the default), or nested rings: up to three concentric rings per tool, each showing the quota you choose. The rings and the panel's bars can show what is used or what is left, and the first letter of the tool's display name can be shown inside its ring (off by default). They also preview the music that is playing with its cover, an equalizer, and the title or the current lyric line.

  <img src="docs/en-US/images/compact-notch-lyrics.png" width="416" alt="Notch showing a lyric line">

- The notch and capsule can show the time. It sits on the right when shown with the quota rings or music, and is centered when shown alone; its colors can be customized.

  <img src="docs/en-US/images/compact-clock.png" width="506" alt="Clock in the notch: Simple, Seven segment and Serif styles beside the quota rings, and the clock shown alone, centered">

- When a tool's quota usage rises to the warning (70%) or critical (90%) level, the collapsed view shows a notice for 5 seconds. You can turn this off in settings.

  <img src="docs/en-US/images/compact-alert.png" width="399" alt="Quota notice: Claude 5-hour 91% used">

- Notch and Capsule can show system readings next to the quota rings and the music.

  <img src="docs/en-US/images/compact-monitor.png" width="495" alt="System readings in the notch: core columns, CPU, memory, GPU and network speed beside the quota rings">

- Notch and Capsule can show the batteries of wireless devices and the number of files in the file transfer.

  <img src="docs/en-US/images/compact-devices.png" width="480" alt="Device batteries and the file transfer in the notch: the file count beside the quota rings, then battery rings for a mouse, a keyboard, headsets and a controller">

- Notch and Capsule can show the status of agent sessions (running, waiting for approval and so on), and how many notices are unread and from which apps, including chat messages and new mail from connected mailboxes.

  <img src="docs/en-US/images/compact-notices.png" width="340" alt="Agents and notices in the notch: beside the quota rings, the icons of three agent sessions with Approval, then the icons of Microsoft Teams, Gmail, Telegram and Outlook and 4 unread">

- Notch and Capsule can show today's events, to-dos or note; by default they show what matters most right now, such as the event under way and the time left.

  <img src="docs/en-US/images/compact-agenda.png" width="379" alt="Events in the notch: beside the quota rings, Design review with Lin, under way, 40 minutes left">

- Notch and Capsule can show the current weather and temperature.

  <img src="docs/en-US/images/compact-weather.png" width="227" alt="Weather in the notch: a cloud icon and 12°C beside the quota rings">

- Size and position are both adjustable: drag a handle at either end to change the width, or double-click it to turn auto width on or off; drag the handle above the clock on the open panel to move it; it can hang from any of the four edges of the screen, or sit inside the taskbar.

  <img src="docs/en-US/images/compact-taskbar.png" width="100%" alt="The capsule at the left end of the taskbar in the light theme with a translucent background, showing CPU, memory, GPU, network speed and device battery rings; the Start button and app icons are in the middle of the taskbar">

- Each display can use its own style, and the style can switch by the app you are using.
- It can be covered by other windows like any window, or forced on top.
- By default it turns into the Indicator when a window is maximized and hides in full screen; mouse pass-through lets clicks go through BrimDeck, which suits gaming.

### AI usage

<img src="docs/en-US/images/usage.png" width="100%" alt="AI usage page: quotas of Claude, Codex, Grok Build and Antigravity in four columns">

<img src="docs/en-US/images/details.png" width="100%" alt="Model details page: tokens and cost by app and model">

- One column per tool shows the plan, quota usage and reset countdowns, for up to 7 tools at once.
- The bottom of each column totals tokens and estimated cost for today and the last 7 days.
- Token and cost details are available for each model, filtered by tool and date range.

You can choose the quota providers and set the quota and usage source of each column separately. See [Supported tools](docs/en-US/ai-tools.md).

### Music

<img src="docs/en-US/images/music.png" width="86%" alt="Music page: cover, title, lyrics, progress bar and playback controls">

- Shows song information, synced lyrics and playback progress, with playback controls, playback mode switching and seeking in supported players.
- Works with several players at once; switch between them or pin one, and ignore apps you do not want shown.
- The equalizer can flow with the sound or show its pitch from low to high as a spectrum; its length and colors can be adjusted.
- The collapsed and expanded views each have their own background: none, the blurred cover or a glow in the cover's colors.
- Drag with the mouse or swipe with two fingers on the music page to change the song, switch players or adjust the volume.

Works with players that use Windows media controls, with extra support for NetEase Cloud Music, QQ Music, Apple Music, KuGou Music, Soda Music and Bodian Music. See [Supported players](docs/en-US/music-players.md).

### System monitor

<img src="docs/en-US/images/monitor.png" width="100%" alt="System monitor page: CPU usage, temperature and each core, GPU, memory, network speed, drives, system power and battery, and the busiest apps">

- Shows CPU, GPU and memory usage and network speed in real time, along with the usage of each core; with more than one graphics card, you choose which one shows.
- Lists the busiest apps by CPU, memory or GPU; click an app for its details.
- Shows the read and write speed, activity and space in use of internal drives, the whole machine's power draw, and the battery of a laptop or tablet.
- Optionally shows CPU, GPU and solid-state drive temperatures, and the frame rate of the program in front.
- Choose which readings the expanded page shows, and in what order, under Settings › System monitor; the page lays itself out for any choice, and what is not chosen is not read.
- Colors follow the panel theme by default; several preset color schemes are offered, and you can make your own.

For where each reading comes from and its limits, see [System monitor readings](docs/en-US/system-monitor.md). PCs whose CPU temperature or power cannot be read can turn on [enhanced sensors](docs/en-US/enhanced-sensors.md).

The page is adapted from [ftop](https://github.com/Nongfsq/ftop) by Nongfsq (MIT License), a system monitor for macOS.

### Device batteries

<img src="docs/en-US/images/devices.png" width="100%" alt="Device batteries page: a battery ring each for a mouse, a keyboard, a headset, AirPods and a controller, with the charge, name and state under it">

- Shows the battery of the connected wireless mice, keyboards, headsets, controllers and pens; AirPods show each bud and the case.
- A battery that is getting low takes the warning color and a low one the critical color; a charging one shows a bolt. Both thresholds can be adjusted.
- A short notice shows on the island when a device connects, when its battery falls to the warning or critical level, and when charging reaches 80%.
- "Battery time estimates" can estimate how long a device will last and how long it needs to charge (off by default).
- Rename devices, change their order and colors, and choose separately whether each shows on the page and when collapsed.
- Batteries are only read: nothing on the devices or in Windows is changed.

For the supported connections, brands and models, see [Supported devices](docs/en-US/devices.md).

### Clipboard and file transfer

<img src="docs/en-US/images/clipboard.png" width="100%" alt="Clipboard and file transfer page: copied text, a link, code, a picture and a color on the left; held files with their sizes on the right">

- **Clipboard**: Keeps the text and pictures you copy; click an entry to paste it into the window you are working in. Links, code and color values each show in their own style.
- The history is stored only on this PC and cleared when BrimDeck exits by default, or kept for 1 day, 7 days or 30 days; what is in Favorites or in a category set to be kept stays. You can choose apps that are not recorded.
- **File transfer**: Drag files onto the notch, the capsule or the panel to hold them, then click to paste them into the current window, drag them to where you need them, or double-click to open them. Only each file's location is kept, never a copy.
- Both columns have categories with rules for what goes in by itself, and can be searched together.
- The clipboard can sync with another PC on your network, WeType or Doubao IME (beta); see [Clipboard sync](docs/en-US/clipboard-sync.md).

For how to use it and its settings, see [Clipboard and file transfer](docs/en-US/clipboard.md).

### Notices and agents

<img src="docs/en-US/images/notices.png" width="100%" alt="Notices page: on the left, a new mail notice from Outlook with its subject, its text and the meeting time read from it; on the right, the notices of Outlook, the Microsoft Teams product team, Claude Code and Codex">

- Receives Windows notifications, with extra support for chat apps such as QQ, WeChat, DingTalk and Feishu.
- Connects mailboxes such as Outlook and Gmail, so new mail arrives as notices.
- With Claude Code, Codex and other AI coding tools connected, shows each session's status; approve or answer right on the island when one asks.

See [Notices](docs/en-US/notices.md), [Agents](docs/en-US/agents.md) and [Mailboxes](docs/en-US/mail.md).

### Planner

<img src="docs/en-US/images/planner.png" width="100%" alt="Planner page: the month calendar on the left, and the day's events on the right with their times, status and reminders">

- The month calendar is on the left; on the right, add events, to-dos and a note for the selected day.
- Events are plans with a set time; they can repeat and remind you on the island when it is time.
- To-dos are things to get done; put one on a day or make it Anytime.
- Each day has one note for whatever you want to jot down.

See [Planner](docs/en-US/planner.md).

### Weather

<img src="docs/en-US/images/weather.png" width="100%" alt="Weather page: the current temperature, conditions, a two-hour precipitation bar, feels-like, humidity, wind and air quality on the left; the hourly temperature curve and chance of precipitation on the right">

- The left column shows the current temperature and conditions, today's range, and feels-like, humidity, wind and air quality; with a weather warning or precipitation within two hours, it shows the warning and precipitation in 5-minute steps.
- The right column switches between the hourly forecast, the daily forecast and details. The hourly curve can look back over the hours already past today and ahead up to 72 hours, depending on the data source.
- Use your current location or add cities of your own, and switch between them on the page.
- When rain or snow is on the way, or a storm, wind, heat or other weather warning is issued for your location, it shows in the left column and on the island.

You can enter your own QWeather API key for more detailed weather data. See [Weather](docs/en-US/weather.md).

### Panel themes

<img src="docs/en-US/images/themes.png" width="100%" alt="The same AI usage page in the Dark, Light, Island Holiday 2, Pixel Blocks and Cyberpunk: Edgerunners themes, and in an example custom theme">

- Built-in themes include Dark, Light, One Dark Pro, GitHub Dark, GitHub Light, Dracula, Night Owl, Island Holiday, Pixel Blocks and Cyberpunk: Edgerunners; the Island Holiday themes change between a day and a night look by the local time.
- On the Panel theme page in settings, you can change the background, foreground, accent and other colors and save them as a custom theme, or write a theme file by following the [theme guide](docs/en-US/themes.md).
- The interface font can be any font installed on the PC, and the panel's background transparency can be adjusted (Settings › General › Appearance and language).

### More settings

- **Shortcuts**: Global shortcuts can expand or hide the panel, open a given page, switch the collapsed style, and move or resize the panel (Settings › Shortcuts). A panel a shortcut opens takes the keyboard: Tab and the arrow keys move between its controls, Enter and Space press them, and Esc or the shortcut again closes it and hands the keyboard back to the window you were in.
- **Expand on**: Hover or click (Settings › General › Hover and animation).
- **Mouse pass-through**: Hovering no longer opens the panel and clicks go through it to the window beneath; only shortcuts open it. This suits gaming (Settings › General › Compatibility). It can also turn on by itself when a window is maximized, in full screen or overlapping BrimDeck (Settings › General › Window behavior), while a given app runs or is in front (Settings › Displays and profiles), or while you hold the "Temporary mouse pass-through" shortcut.
- **OLED burn-in protection**: The collapsed panel moves by 1 pixel every 2 minutes, which reduces the ghost image an OLED screen can keep of content that stays in one place (Settings › General › Window behavior; off by default).
- **Scale**: The panel can be drawn at 100% or 150% for high-resolution displays.
- **Resource use**: Saver, Balanced and Smooth (Settings › General › Startup and resources).

## Install

Requires Windows 11 (x64). Windows 10 (version 2004 or later) has limited support.

1. Download one of these files from [Releases](https://github.com/MoFeng2223/BrimDeck/releases/latest):
   - Installer: `BrimDeck-<version>-Setup.exe`. Run it and follow the steps.
   - Portable: `BrimDeck-<version>-Portable-x64.zip`. Extract it and run `BrimDeck.exe` in the `BrimDeck` folder.
2. If Windows shows "Windows protected your PC", select "More info", then "Run anyway".

Both versions update from within the app, and both keep settings and data in `%LOCALAPPDATA%\BrimDeck`.

- The app offers releases only; turn on "Receive beta updates" on the About BrimDeck page of settings to be offered betas too.
- When the portable version is in a folder that needs administrator rights to change, such as `C:\Program Files`, the update asks for administrator approval.

## Quick start

1. After you install and start BrimDeck, the panel appears at the top center of the primary display, showing Claude and Codex by default.
2. Move the pointer over the panel to open it; move away or press Esc to close it.
3. Use the page switch at the top left of the open panel to move between AI usage, music, the system monitor, the clipboard and file transfer, device batteries, weather, notices and the planner; pages you do not need can be turned off or reordered under Settings › Expanded view.
4. Select the settings button at the top right of the open panel to add tools or change settings. You can also right-click the open panel, double-click the tray icon, or right-click the tray icon.

## Uninstall

- Installer: uninstall BrimDeck from Apps in Windows Settings.
- Portable: turn off starting with Windows in settings if it is on, then delete its folder.

To remove settings and data as well, also delete `%LOCALAPPDATA%\BrimDeck`. If you turned on enhanced sensors, uninstalling the installed version removes the sensor service too; with the portable version, turn it off under Settings › Enhanced sensors first.

## Privacy

- Reads only the sign-in state and usage records that apps already keep, and never changes, renews or ends their sign-ins.
- Sign-in tokens are used only in memory and never written to disk; API keys you enter are stored on this PC, encrypted by Windows.
- The clipboard history, the file transfer's list, and events and to-dos are stored only on this PC and never uploaded.
- Notices and agent sessions are handled only on this PC; notice history is stored encrypted by Windows.
- Goes online only to read quotas and usage, update model prices, fetch lyrics and covers, get the weather, read connected mailboxes, and check for updates. Conversations are never uploaded, and no usage data is collected.

For the files BrimDeck reads and the addresses it connects to, see [Data and privacy](docs/en-US/privacy.md).

## FAQ

**A tool shows "Not connected" or "Waiting for update". What should I do?**
Make sure the tool is signed in on this PC; for example, Antigravity needs its desktop app or IDE running, or its CLI signed in, for its quota to be read. When BrimDeck cannot read the data, it shows the actual status and never makes up numbers.

**Is the cost shown what I actually pay?**
No. Costs come from the amounts reported by each service or from public model prices, and are meant to show how much you use. Your actual subscription charges are on each provider's bill.

**Why does the system monitor show no CPU temperature or power?**
On many PCs Windows does not provide either. Turn on enhanced sensors under Settings › Enhanced sensors, or run HWiNFO or LibreHardwareMonitor alongside. See [Enhanced sensors](docs/en-US/enhanced-sensors.md).

**My mouse, keyboard or headset shows no battery. Why?**
The device has to be connected and be one of the connections or models listed in [Supported devices](docs/en-US/devices.md). For a device that is not listed, you are welcome to report its model in [Issues](https://github.com/MoFeng2223/BrimDeck/issues).

**Animations or the equalizer bars never move. Why?**
Check that Settings › General › Hover and animation › Animations is on in BrimDeck. With it off, or with Windows in high contrast, the expand animation, the equalizer bars and scrolling text all stop. Windows' own Animation effects setting does not affect BrimDeck.

**Notices from an app never arrive. Why?**
BrimDeck reads the notifications apps send to Windows. Make sure the app's own desktop notifications are on, that Windows Settings › System › Notifications allows it, and that Do not disturb is off. WeChat, DingTalk and Feishu send no Windows notifications; for how they are noticed, see [Notices](docs/en-US/notices.md#common-chat-apps).

**My agent sessions do not show on the island. Why?**
Install the hooks for the tool under Settings › Notices › Agents first. Some tools need a step or two in the tool afterwards; for example, Codex needs BrimDeck's hooks reviewed and trusted in `/hooks`. See [Agents](docs/en-US/agents.md).

## Community

QQ group: 1132738200

## Contributing

You are welcome to report problems, suggest features or ask for more tools, players and devices in [Issues](https://github.com/MoFeng2223/BrimDeck/issues), and to contribute through pull requests.

- Do not open pull requests against `main`:
  - Open new features and general fixes against the `dev` branch.
  - When a version enters testing, it gets a `release/<version>` branch (for example `release/1.3.0`). Open fixes for that version against that branch. It accepts fixes only, not new features.
- Upcoming work is listed in the [BrimDeck roadmap](https://github.com/MoFeng2223/BrimDeck/discussions/57). Suggest features under that post, and reply there when you want to take on one of its items. Other topics are welcome in [Discussions](https://github.com/MoFeng2223/BrimDeck/discussions).

## License

BrimDeck is licensed under the [Apache License 2.0](LICENSE). Third-party licenses are listed in [ThirdPartyNotices.txt](src/BrimDeck/ThirdPartyNotices.txt).

- The system monitor page is adapted from [ftop](https://github.com/Nongfsq/ftop) by Nongfsq, licensed under the MIT License; thanks to its author.
- The weather page's dot-matrix sky style and 7×7 weather glyphs are ported from [bilibili-margin](https://github.com/jiuyang5354/bilibili-margin) by jiuyang5354 (MIT License), which adapts [Weather Widget](https://21st.dev/@vijayksingh/components/weather) by vijayksingh on 21st.dev (MIT License); thanks to their authors.
- Parts of the device battery protocols are ported from several open-source projects, listed in [Supported devices](docs/en-US/devices.md#acknowledgements); thanks to their authors.
- The icons of third-party apps, mail services and AI coding tools built into BrimDeck (such as WeChat, QQ, Gmail, Outlook, Claude and Grok Build) are trademarks of their respective owners. They are used only to show which app or service something belongs to, and are not covered by the Apache License 2.0.
