# 设备电量支持

设备电量页显示已连接的无线鼠标、键盘、耳机、手柄、触控笔和手机的电量；刘海与胶囊也可以显示。相关设置在“设置 › 显示与设备”中。

BrimDeck 只读取电量：不配对、不断开，也不改动任何设备与 Windows 设置，不需要管理员权限，也不安装驱动。只在设备电量页打开、刘海或胶囊显示设备电量，或“设置 › 显示与设备”打开时读取。

## 支持的连接方式

| 连接方式 | 读取方法 | 说明 |
| --- | --- | --- |
| 蓝牙 | Windows 自己读取的电量，与“Windows 设置 › 蓝牙和其他设备”中显示的一致；蓝牙低功耗设备另外读取其电池服务 | 只列出已连接的设备 |
| 手机 | 优先读取 Phone Link 在本机保存的“开始”面板卡片（电量与充电状态）；卡片 30 分钟内直接采信，30 分钟至 2 小时之间需 Phone Link 仍在运行，超过 2 小时或卡片报告手机已断开时，回退到蓝牙 | 只读该卡片，不通过 Phone Link 联网；只在手机报告了电量时列出 |
| AirPods、Beats | 耳机出盒或开盖时发出的蓝牙广播 | 分别显示左右耳与充电盒 |
| Apple 妙控板、妙控鼠标、妙控键盘 | 设备自己的电量报告，经蓝牙或数据线连接时都读取 | 适用于可充电的型号（含 USB-C 版）；尚未在实物上验证 |
| 2.4G 接收器或数据线 | 各品牌设备自己的协议 | 见下方品牌表 |
| 游戏手柄 | Windows 的游戏控制器接口，以及部分品牌自己的协议 | 见下方品牌表 |

带有标准 HID 电量报告的设备也会显示。

黑爵鼠标可通过 2.4 GHz 接收器或 USB 数据线读取电量，型号包括 AJ139P V3 MC、V3 MC Lite、V3 MAX、AJ179P V3 MC、AJ039 V2、AJ139 AI SE、AJ159 V2 SE、T1 和 AJ039 V3。键盘包括 AK108 V2，以及使用对应官方驱动的部分三模 MK87、AK980 和 AK820。AF82 三模键盘会核对固件型号，AHM10 MAX 耳机需要接收器报告型号名称和电量接口。这些适配依据官方驱动实现，尚待实物验证。

使用黑爵 AHUB 网页驱动的鼠标（硬件 ID 厂商号 `363C`）可通过 2.4 GHz 接收器或 USB 数据线读取电量与充电状态，放在磁吸充电底座上时显示“充电中”，鼠标休眠时显示为休眠。型号包括 AJ200P NL AI MC、AJ200 与 AJ200P 系列、T520、AJ139 V4、AJ139P、AJ159 V3 与 AJ159S V3、AJ135 V2 Ultra，以及 BOW MB163P。读取协议依据用户在 AJ200P NL AI MC 接收器上的实测，其他型号的硬件 ID 来自官方驱动，尚待实物验证。

黑爵 AJ199（硬件 ID `25A7:FA7C`，数据线连接时为 `25A7:FA7B`）可通过 2.4 GHz 接收器或 USB 数据线读取电量与充电状态。多个品牌的鼠标共用这组硬件 ID，BrimDeck 会查询型号，目前可以识别黑爵 AJ199 和 Fallen Pantera Pro，其他鼠标显示接收器上报的名称。黑爵 AK966 键盘可通过 2.4 GHz 接收器或 USB 数据线读取电量与充电状态，AK992 键盘可通过 2.4 GHz 接收器读取。AJ179 星闪版（硬件 ID `7768:642E`）可通过接收器读取电量，不显示充电状态。这些适配依据公开的协议资料实现，尚待实物验证；其中 AK992 的资料来源也没有经过实物验证。黑爵 AK820 Pro 的 2.4 GHz 接收器（硬件 ID `0C45:FDFD`）不提供有效电量，因此无法显示。

三模腹灵 MK870 使用 USB 线连接时，BrimDeck 会列出键盘。键盘通过 USB 报告百分比时显示电量，报告正在充电时显示“充电中”。即使没有百分比，也可以单独显示充电状态。两项都读不到时显示“未报告电量”。多款键盘共用同一个硬件 ID，具体型号以设备上报的名称为准。使用 `05AC:024F` 的 MK870 也会按 USB 产品名称列出。这个版本目前只确认可以通过键盘灯光查看电量。

达摩鲨鼠标可通过 2.4 GHz 接收器或 USB 数据线读取电量，范围为官方网页驱动列出的型号，包括 M3、N3、M3S、M3 Pro、M3 Pro Max、M3S Pro、M3S Max、M3XS 与 M3XS Pro、M3 Micro 系列、M3 Ultra、M3 8K、M3 V2、M2 系列、M4、M5 系列、M6、M9、N3 Pro、N5、N7、N7 Max、AIR28，以及 M3 4K。经接收器连接时显示鼠标的具体型号。与摩豹共用的 8K 接收器也会显示摩豹 X5、X6 的型号。达摩鲨键盘 TOP87、K6、K9 PRO、SK88、SK88 PRO 经 2.4G 接收器读取并显示型号。使用旧款接收器（硬件 ID `25A7:2420`）的 K7 PRO、K980、SK63、SK66 等键盘也可读取电量，键盘离线时显示为休眠，不显示充电状态；同一接收器上的 Akko 键盘同样适用。这些适配依据官方驱动实现，尚待实物验证。

## 支持的品牌

“整个品牌”表示按品牌的协议识别，不限于已知型号；其余为已知型号。

**鼠标**

| 品牌 | 范围 |
| --- | --- |
| 罗技、迈从（MCHOSE）、ATK、Endgame Gear、VAXEE、雷柏（Rapoo）、Keychron、Finalmouse、LAMZU、西伯利亚（XIBERIA / CROCIRIS，含 X7、X7 Pro Max、X7 Ultra Max、X7S Ultra Max、Z7、M7、EX02、EX）、狼蛛（AULA，含 X5、X6、X7、X9、L5、L9、V3、V5、V9、M9 Pro、SC800、SC880、SC900 V2、GT 系列） | 整个品牌 |
| 雷蛇、华硕 ROG、赛睿（SteelSeries）、海盗船（Corsair）、HyperX | 已知的无线型号 |
| VXE、VGN、Pulsar、G-Wolves、WLmouse、Ninjutso、LINGBAO、NZXT、HECATE、达尔优（Dareu）、英菲克（Inphic）、黑爵（AJAZZ）、Attack Shark、多彩（DELUX）、Glorious、达摩鲨（Darmoshark）、前行者（EWEADN）、雷神 ML903、玄派 玄熊猫 P1、Scyrox、Cougar、红龙（Redragon）、Hitscan、iRocks、Vancer、Incott、Ryunix、京东京造 JZM5、RIDLAG、摩豹（Motospeed）X5、X6、重力星球（GravaStar，含 Mercury 系列与 S1 Pro、R1）、IQUNIX Q101 | 已知型号 |

**键盘**

| 品牌 | 范围 |
| --- | --- |
| 罗技（经接收器或数据线连接） | 整个品牌 |
| 雷蛇、华硕 ROG | 已知的无线型号 |
| 迈从（含 K87S、G87 V2、K99 V3、G75 V2、G98 V2（2.4G）、G98 V3、K87 V3）、狼蛛（含 F87、F87 Pro、F87 Pro V2、F99、F99 Pro、F75、F75 HE、F75 V2、F108 Pro、HERO 系列、MINI 60/68 HE 系列、NOVA 系列、Neos75）、凌豹 K98、珂芝（含 K75、I75、I98、Z75）、VGN（含 V108、V98 Pro V3、V87 V2、N75 V2 的有线与 2.4G，V98Pro V4、V87Pro V2、V108Pro，以及 N87、Neon75）、VXE V87pro、重力星球（含 Mercury K98 Pro、K1 系列、V75 Ultra）、WOBKEY（Rainy75 V2、Rainy98）、ATK（含 Z87 Pro、S87、S99、TV88、TV99、TV108、V100、A87 Pro、A98 Pro、A87 Ultra、YOGO 75）、CHERRY PIXIU75 与 MX 2.0S WL Pro、海盗船（K65 PLUS、K57）、Alienware Pro、URX Core75、Lofree Flow Lite84、MonsGeek、Akko、Epomaker（含部分 TH 系列、G84 PRO 与 HE80）、黑爵 AK870、AK966 与 AK992、腹灵（FL·ESPORTS，含 MK870、MK870 Pro、MK750、MK980、CMK75、GP75、Geo65/75、FL750、FL980 V3、OG98R/104R、NX87/NX98 Pro、Q75、TX87/108、Air87/108 等容圆 2.4G 方案型号）、NuPhy（WH80 等采用 NuPhyIO G-COME 协议的无线型号；其他型号支持蓝牙模式）、CAROTMAS Mars68、GANSS、前行者 X87、Teevolution、RK（官方驱动列出的三模键盘，含 R98Pro、R98Pro V2、M100、M87、S98、L75、F75、R65 等，经 2.4G 接收器或数据线，初代 R98（R98 RGB）在 2.4G 下不提供电量；以及 K99、R87Pro V2、R98Pro GT、R99、T87、T98）、雷柏（V700DIY-98、V700DIY-87、V700DIY-75，V700DIY-98 与 V700DIY-75 的长续航版，A83 Air，VT68）、达尔优（Dareu，含 EK75、EK75 Pro、EK87 PRO、A87 PRO、A98、A98 RT、A104、A104 PRO 8K V2、A75 PRO、Z82、Z82 PRO、COOL 98、FK98、FLEX 87），以及与 MonsGeek 采用同一平台的其他品牌接收器、与重力星球 K1 采用同一方案的其他品牌键盘、与狼蛛 HERO 采用同一方案的其他品牌有线键盘 | 已知型号 |

**耳机**

| 品牌 | 范围 |
| --- | --- |
| Jabra、FIFINE、西伯利亚 | 整个品牌 |
| 罗技（含 G PRO X 2）、赛睿（含 GameBuds X）、HyperX、海盗船（含 Virtuoso、HS80、Void 系列）、雷蛇、索尼 INZONE 与 PULSE Explore、华硕 ROG、ASTRO A50、Audeze Maxwell、Skullcandy PLYR、AKG N9、迈从（含 V9 PRO、G9 PRO）、狼蛛（G9、A9）、JBL Quantum 910、PULSE 3D、ATK（N9 Pro、N9 Ultra、N9 V2 系列）、联想、寸渊影弑、漫步者 Halo Space、竹林鸟（烛龙 ZG4、朱雀 ZG3）、EPOS（H3PRO Hybrid、GSP 670、GSP 370、GTW 270 Hybrid）、IQUNIX ITX Pro、水月雨 GM01 Pro | 已知型号 |

**手柄**

| 品牌 | 范围 |
| --- | --- |
| Xbox、北通（BETOP）、飞智（Flydigi）、盖世小鸡（GameSir）、8BitDo | 整个品牌 |
| PlayStation（DualSense、DualSense Edge、DualShock 4）、Steam Controller、NVIDIA SHIELD、Xbox 360 无线接收器 | 已知型号 |

- 不少型号按公开的协议资料实现，尚未在实物上验证。读不到或读数不对时，欢迎在 [Issues](https://github.com/MoFeng2223/BrimDeck/issues) 中反馈型号，以及设备管理器中接收器的硬件 ID。
- 北通斯巴达 2、阿修罗 2 系列、阿修罗 3S、盘古和宙斯系列增加了按北通驱动实现的读取方式，尚待实机验证。宙斯 Pro 和宙斯 2 显示电量档位。未列出的北通手柄也会在兼容的接口上尝试读取；旧版协议的回复无法区分电量和固件版本时，会显示“未报告电量”。
- 飞智手柄、Xbox 360 无线接收器与部分耳机只报告档位，电量显示为估算值。
- Xbox 手柄通过蓝牙连接时，显示 Windows 蓝牙提供的电量；Windows 没有提供时，可能显示“未报告电量”。通过 Xbox 无线适配器连接时，多数手柄只报告 10%、40%、70%、100% 四档。
- 使用可更换电池的雷蛇鼠标（八岐大蛇 V2、Basilisk X HyperSpeed、Basilisk V3 X HyperSpeed、DeathAdder V2 X HyperSpeed、Viper V3 HyperSpeed、Naga V2 HyperSpeed、Pro Click Mini）自行估算电量，结果受电池类型影响，因此与雷蛇 Synapse 的图标一样，每 10% 显示一档。
- 设备休眠或超出接收范围时，显示上一次的电量。

## 读取方式与安全

- 只发送读取电量的请求，不发送任何修改设置的命令。
- 同一品牌有几种读取方式时，只在设备第一次出现时依次尝试，最多三轮；找到能用的方式后记录在本机，之后只用这一种，升级后继续有效。这种方式长期没有回应时，会再尝试一次其他方式。
- 读取时设备出现异常（设备随即断开，或 BrimDeck 在等待回应时退出），该读取方式不再发送；两种方式出现异常，该设备停止读取。
- 识别到但读不到电量的设备显示“未报告电量”。在设备列表中关闭“读取”后，不再向该设备发送任何请求。

## 显示与设置

- **电量阈值**：电量不高于预警阈值（默认 25%）时显示为偏低，使用预警色；不高于告警阈值（默认 15%）时显示为低电量，使用告警色。充电时显示闪电标记。
- **提示**（默认开启）：设备接入时，以及充电中的设备电量达到 80%、未充电的设备电量降到预警阈值和告警阈值时，在岛上短暂显示设备名称和电量，不进入通知记录。同时有多条时依次显示。BrimDeck 只在收起时显示设备或打开了设备页时读取设备，其他时候不会提示。
- **电量时间估计**（默认关闭）：开启后，BrimDeck 会在本机保存设备的近期电量读数（`%LocalAppData%\BrimDeck`），用来估计还能用多久、充满还需多久，重启后仍然有效。每个设备会学习自己的耗电和充电速度（每使用一小时变化多少百分比）：电量每低于此前的最低值（充电时为高于最高值）一次，如果自到达上一个值以来 BrimDeck 一直检测到该设备，这段时间里每变化 1% 所用的时间，就会把学到的每 1% 用时向它靠近四分之一。读数回升 1% 后又回落，不算一次变化。中间有间断的时段（BrimDeck 未运行、未读取设备、设备断开或电脑睡眠）不计入，因为无法知道这期间设备是否在使用。估计值是剩余电量（或还需充入的电量）除以学到的速度，表示使用时间，按小时显示（例如“约 81 小时 可用”）。设备还没有学到速度时，按电量随实际经过时间的变化估计。新设备在读数足够前，展开的设备页显示“正在收集电量数据…”，之后显示估计；已知设备重新连接后仍保留估计。读数由所有配置共用，关闭此选项或切换配置时保留，点击“清除历史读数”才会删除。不会上传任何数据。按电量档位的读数不做估计。
- **设备列表**：可以改名、拖动排序、设置各状态的颜色，分别选择是否在展开页和收起时显示，以及是否读取电量。调整过列表后，断开的设备仍保留在列表中，不再需要时可以“忘记”。
- **收起时**：在“设置 › 收起外观 › 显示内容”中为刘海或胶囊开启“设备电量”后，每个设备显示为一个电量环，可以选择是否同时显示数字。关闭自适应宽度且放不下时，设备电量与其他部件按各自宽度的比例一起缩窄，在分到的宽度内来回滚动，与通知部件相同。

## 致谢

部分协议移植自或参考了以下开源项目，许可证全文见 [ThirdPartyNotices.txt](../../src/BrimDeck/ThirdPartyNotices.txt)：

- [device-battery-viewer](https://github.com/CharlesGool/device-battery-viewer)（罗技 HID++）
- [razer-battery-report](https://github.com/xzeldon/razer-battery-report)（雷蛇）
- [ATK-A9-Battery](https://github.com/Lkig/ATK-A9-Battery)、[atkctl](https://github.com/cobanov/atkctl)（ATK、VXE）
- [InphicBatteryTray](https://github.com/Tan-TanZi/InphicBatteryTray)（英菲克）
- [aj179-linux](https://github.com/Rockeyxx/aj179-linux)（黑爵）
- [HaloBattery](https://github.com/HeyOkay/HaloBattery)、[vigil-watt](https://github.com/evren-oct/vigil-watt)、[mousedock](https://github.com/late-autumn-gif/mousedock)、[Voltide](https://github.com/sdparklab/Voltide)（多个品牌的鼠标、键盘、耳机与手柄）
- [mouse-battery-tray](https://github.com/incconutwo/mouse-battery-tray)（incconutwo）、[mouse-battery-tray](https://github.com/misaka310/mouse-battery-tray)（misaka310）
- [rapoo-tray](https://github.com/Iris-0109/rapoo-tray)、[mousectl](https://github.com/D3m0nZOnFire/mousectl)、[rapoo-software-linux](https://github.com/pedro3z0/rapoo-software-linux)（雷柏）
- [rivalcfg](https://github.com/flozz/rivalcfg)（赛睿鼠标）
- [SDL](https://github.com/libsdl-org/SDL)（飞智、8BitDo、NVIDIA SHIELD、Xbox 360 手柄）
- [betop-battery](https://github.com/oitsukiii/betop-battery)（北通）
- [GamesirBatteryTray](https://github.com/WWWyyy452/GamesirBatteryTray)、[gamesir-battery-tray](https://github.com/agnostos-t/gamesir-battery-tray)（盖世小鸡）
- [darmoshark-m3-configurator](https://github.com/Barba2k2/darmoshark-m3-configurator)（Darmoshark）
- [Jingzao-JZM5-Battery](https://github.com/LANMIN-X/Jingzao-JZM5-Battery)（京东京造）
- [pulsar-x3-python](https://github.com/jonkristian/pulsar-x3-python)（Pulsar）
- [YesCharge](https://github.com/Yesid-Robayo/YesCharge)（CAROTMAS）
- [aula-keyboard-battery-tray](https://github.com/KhromotozzDevOut/aula-keyboard-battery-tray)、[Aula-F75-Max-Driver](https://github.com/VitalyArt/Aula-F75-Max-Driver)（狼蛛键盘）
- [mchose-macos](https://github.com/Klegus/mchose-macos)（迈从）
- [ShowMeTheConnection](https://github.com/NaoCoding/ShowMeTheConnection)（珂芝）
- [Headroom](https://github.com/patalbansishashank/Headroom)（Skullcandy、Audeze）、[eh-fifty](https://github.com/tdryer/eh-fifty)（ASTRO A50）
