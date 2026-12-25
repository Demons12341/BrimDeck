# Supported devices

The device batteries page shows the battery of the connected wireless mice, keyboards, headsets, controllers, pens and phones; the notch and capsule can show them too. The settings are under Settings › Display and devices.

BrimDeck only reads batteries: it never pairs, disconnects or changes any device or Windows setting, needs no administrator rights and installs no driver. Devices are read only while the device batteries page is open, the notch or capsule shows device batteries, or Settings › Display and devices is open.

## Supported connections

| Connection | How it is read | Notes |
| --- | --- | --- |
| Bluetooth | The battery Windows itself reads, as Windows Settings › Bluetooth & devices shows it; a Bluetooth LE device's own battery service is read as well | Only connected devices are listed |
| Phone | The Start card Phone Link saves on this PC, for the level and the charging state; the card is taken as it stands for 30 minutes, then only while Phone Link is running, and Bluetooth stands in once it is 2 hours old or the card reports the phone away | The card is only read, never fetched online through Phone Link; a phone is listed only with a level |
| AirPods, Beats | The Bluetooth advertisement the earbuds send while out of the case or with its lid open | Each bud and the case |
| Apple Magic Trackpad, Magic Mouse, Magic Keyboard | The device's own battery report, over Bluetooth or its cable | The rechargeable models (USB-C included); not yet checked on real hardware |
| 2.4 GHz receiver or cable | Each brand's own protocol | See the brands below |
| Game controllers | Windows' game controller interface, and some brands' own protocols | See the brands below |

HID devices that carry the standard battery report are shown too.

AJAZZ mice with battery reads over a 2.4 GHz receiver or USB cable include the AJ139P V3 MC, V3 MC Lite, V3 MAX, AJ179P V3 MC, AJ039 V2, AJ139 AI SE, AJ159 V2 SE, T1 and AJ039 V3. Keyboards include the AK108 V2 and the tri-mode MK87, AK980 and AK820 variants listed by the corresponding drivers. BrimDeck checks the firmware model on the tri-mode AF82. The AHM10 MAX headset requires a receiver that reports its model name and exposes the battery interface. These reads are based on the official drivers and await hardware verification.

AJAZZ mice that use the AHUB web driver (vendor ID `363C`) report their battery level and charging state over a 2.4 GHz receiver or USB cable. A mouse on its magnetic charging dock shows as charging, and a sleeping mouse shows as asleep. Models include the AJ200P NL AI MC, the AJ200 and AJ200P series, T520, AJ139 V4, AJ139P, AJ159 V3 and AJ159S V3, AJ135 V2 Ultra, and the BOW MB163P. The protocol is based on a user's measurements on the AJ200P NL AI MC receiver. The other models' hardware IDs come from the official driver and await hardware verification.

The AJAZZ AJ199 (USB ID `25A7:FA7C`, or `25A7:FA7B` on its cable) reports its battery level and charging state over a 2.4 GHz receiver or USB cable. Mice of several brands share these IDs, so BrimDeck asks for the model: it recognizes the AJAZZ AJ199 and the Fallen Pantera Pro, and shows other mice under the receiver's own name. The AJAZZ AK966 keyboard reports its battery level and charging state over a 2.4 GHz receiver or USB cable, and the AK992 over its 2.4 GHz receiver. The NearLink version of the AJ179 (USB ID `7768:642E`) reports its battery level over its receiver, without a charging state. These reads are based on published protocol information and await hardware verification; the source for the AK992 has not been verified on hardware either. The AJAZZ AK820 Pro's 2.4 GHz receiver (USB ID `0C45:FDFD`) reports no usable battery level, so none is shown.

A tri-mode FL·ESPORTS MK870 connected by USB appears in the device list. BrimDeck shows the percentage when available and displays “Charging” whenever the keyboard reports that it is charging, even without a percentage. If neither is available, it displays “No battery reported”. Several keyboards share its USB ID, so the model name comes from the device. MK870 keyboards with USB ID `05AC:024F` also appear under their USB product name. On this variant, battery level has only been confirmed on the keyboard’s own lights.

Darmoshark mice are read over the 2.4 GHz receiver or the USB cable. Supported models are those listed by the official web driver, including the M3, N3, M3S, M3 Pro, M3 Pro Max, M3S Pro, M3S Max, M3XS and M3XS Pro, M3 Micro series, M3 Ultra, M3 8K, M3 V2, M2 series, M4, M5 series, M6, M9, N3 Pro, N5, N7, N7 Max, AIR28 and M3 4K. Over a receiver, the mouse's model is shown. The 8K receiver shared with Motospeed also names the Motospeed X5 and X6. Darmoshark keyboards TOP87, K6, K9 PRO, SK88 and SK88 PRO are read over the 2.4G receiver and named. Keyboards on the older receiver (USB ID `25A7:2420`), such as the K7 PRO, K980, SK63 and SK66, are read too; a keyboard that is away shows as asleep, and no charging state is shown. Akko keyboards on the same receiver are read the same way. Support follows the official drivers and has not been verified on hardware.

## Supported brands

"Whole brand" means devices are recognized by the brand's protocol, not only known models; the others are known models.

**Mice**

| Brand | Coverage |
| --- | --- |
| Logitech, MCHOSE, ATK, Endgame Gear, VAXEE, Rapoo, Keychron, Finalmouse, LAMZU, XIBERIA (CROCIRIS, X7, X7 Pro Max, X7 Ultra Max, X7S Ultra Max, Z7, M7, EX02 and EX included), AULA (X5, X6, X7, X9, L5, L9, V3, V5, V9, M9 Pro, SC800, SC880, SC900 V2 and GT series included) | Whole brand |
| Razer, ASUS ROG, SteelSeries, Corsair, HyperX | Known wireless models |
| VXE, VGN, Pulsar, G-Wolves, WLmouse, Ninjutso, LINGBAO, NZXT, HECATE, Dareu, Inphic, AJAZZ, Attack Shark, DELUX, Glorious, Darmoshark, EWEADN, Thunderobot ML903, Metaphyuni Metapanda P1, Scyrox, Cougar, Redragon, Hitscan, iRocks, Vancer, Incott, Ryunix, JD Jingzao JZM5, RIDLAG, Motospeed X5, X6, GravaStar (Mercury series, S1 Pro and R1 included), IQUNIX Q101 | Known models |

**Keyboards**

| Brand | Coverage |
| --- | --- |
| Logitech (through its receivers or cable) | Whole brand |
| Razer, ASUS ROG | Known wireless models |
| MCHOSE (K87S, G87 V2, K99 V3, G75 V2, G98 V2 (2.4 GHz), G98 V3 and K87 V3 included), AULA (F87, F87 Pro, F87 Pro V2, F99, F99 Pro, F75, F75 HE, F75 V2, F108 Pro, HERO series, MINI 60/68 HE series, NOVA series and Neos75 included), LINGBAO K98, KZZI (K75, I75, I98 and Z75 included), VGN (V108, V98 Pro V3, V87 V2 and N75 V2 over their cable and 2.4 GHz, V98Pro V4, V87Pro V2, V108Pro, N87 and Neon75 included), VXE V87pro, GravaStar (Mercury K98 Pro, K1 series and V75 Ultra included), WOBKEY (Rainy75 V2, Rainy98), ATK (Z87 Pro, S87, S99, TV88, TV99, TV108, V100, A87 Pro, A98 Pro, A87 Ultra and YOGO 75 included), CHERRY PIXIU75 and MX 2.0S WL Pro, Corsair (K65 PLUS, K57), Alienware Pro, URX Core75, Lofree Flow Lite84, MonsGeek, Akko, Epomaker (some TH series models, the G84 PRO and the HE80 included), AJAZZ AK870, AK966 and AK992, FL·ESPORTS (MK870, MK870 Pro, MK750, MK980, CMK75, GP75, Geo65/75, FL750, FL980 V3, OG98R/104R, NX87/NX98 Pro, Q75, TX87/108, Air87/108 and other Rongyuan 2.4 GHz models), NuPhy (WH80 and other wireless models using the NuPhyIO G-COME protocol; other models work over Bluetooth), CAROTMAS Mars68, GANSS, EWEADN X87, Teevolution, RK (the tri-mode keyboards its official driver lists, including the R98Pro, R98Pro V2, M100, M87, S98, L75, F75 and R65, over the 2.4G receiver or the cable, except the original R98 (R98 RGB), which does not report its battery level over 2.4G; and the K99, R87Pro V2, R98Pro GT, R99, T87 and T98), Rapoo (V700DIY-98, V700DIY-87, V700DIY-75, the Long Battery Editions of the V700DIY-98 and V700DIY-75, A83 Air, VT68), Dareu (EK75, EK75 Pro, EK87 PRO, A87 PRO, A98, A98 RT, A104, A104 PRO 8K V2, A75 PRO, Z82, Z82 PRO, COOL 98, FK98 and FLEX 87 included), other brands' receivers on the same platform as MonsGeek's, other brands' keyboards on the same platform as GravaStar K1's, and other brands' wired keyboards on the same platform as AULA HERO's | Known models |

**Headsets**

| Brand | Coverage |
| --- | --- |
| Jabra, FIFINE, XIBERIA | Whole brand |
| Logitech (G PRO X 2 included), SteelSeries (GameBuds X included), HyperX, Corsair (Virtuoso, HS80 and Void series included), Razer, Sony INZONE and PULSE Explore, ASUS ROG, ASTRO A50, Audeze Maxwell, Skullcandy PLYR, AKG N9, MCHOSE (V9 PRO and G9 PRO included), AULA (G9, A9), JBL Quantum 910, PULSE 3D, ATK (N9 Pro, N9 Ultra, N9 V2 series), Lenovo, DARKRIM, Edifier Halo Space, ZhuAudio (ZG4, ZG3), EPOS (H3PRO Hybrid, GSP 670, GSP 370, GTW 270 Hybrid), IQUNIX ITX Pro, MOONDROP GM01 Pro | Known models |

**Controllers**

| Brand | Coverage |
| --- | --- |
| Xbox, BETOP, Flydigi, GameSir, 8BitDo | Whole brand |
| PlayStation (DualSense, DualSense Edge, DualShock 4), Steam Controller, NVIDIA SHIELD, Xbox 360 wireless receiver | Known models |

- Many models are implemented from public protocol notes and have not been checked on real hardware. If a battery does not show or reads wrong, please report the model, and the receiver's hardware ID from Device Manager, in [Issues](https://github.com/MoFeng2223/BrimDeck/issues).
- Battery reads for BETOP Sparta 2, Asura 2 series, Asura 3S, PanGu and Zeus controllers follow BETOP’s driver and await hardware verification. Zeus Pro and Zeus 2 report battery steps. Unlisted BETOP controllers are also probed on compatible interfaces. If a legacy reply could give either a battery level or a firmware version, the page shows “No battery reported”.
- Flydigi controllers, the Xbox 360 wireless receiver and some headsets report only a few steps; their level shows as an estimate.
- An Xbox controller on Bluetooth shows the level Windows' Bluetooth gives; where Windows gives none, it may show "No battery reported". On the Xbox Wireless Adapter most controllers report only four steps: 10, 40, 70 and 100%.
- Razer mice with a replaceable battery (Orochi V2, Basilisk X HyperSpeed, Basilisk V3 X HyperSpeed, DeathAdder V2 X HyperSpeed, Viper V3 HyperSpeed, Naga V2 HyperSpeed, Pro Click Mini) estimate their own level, and the type of battery affects it. It shows in steps of 10%, like the battery icon in Razer Synapse.
- While a device sleeps or is out of range, the last level is shown.

## How devices are read, and safety

- Only battery reads are sent, never a command that changes a setting.
- Where a brand has several reads, they are tried in turn only when the device is first seen, three rounds at most. The read that answers is kept on this computer and is the only one sent from then on, across updates. If it stops answering for a long time, the others are tried once more.
- A read during which the device misbehaves (it disconnects right after, or BrimDeck ends while waiting for the answer) is never sent to it again; after two such reads the device is no longer read.
- A device recognized without a reading shows "No battery reported". Turning "Read" off for it in the device list stops every request to it.

## Display and settings

- **Battery thresholds**: at or under the warning threshold (25% by default) a battery shows as getting low, in the warning color; at or under the critical threshold (15% by default) it shows as low, in the critical color. A charging device shows a bolt.
- **Notices** (on by default): when a device connects, when a charging device reaches 80%, and when a device not charging falls to the warning threshold and again to the critical threshold, its name and battery show briefly on the island; they are not kept in the notice history. Several show one after another. BrimDeck reads the devices only while the collapsed island shows them or the devices page is open, so nothing shows at other times.
- **Battery time estimates** (off by default): when on, BrimDeck keeps recent battery readings on this PC (`%LocalAppData%\BrimDeck`) to estimate how long a device will last or take to charge across restarts. Each device learns how fast it drains and charges, in percent per hour of use: every time the percent goes past the lowest it had reached (the highest while charging) and BrimDeck saw the device the whole time since it got there, the time that took per percent moves the learned time per percent a quarter of the way toward it. A reading that goes back by one percent and returns does not count. An interval with a gap (BrimDeck closed, the devices not read, the device gone, or the PC asleep) does not count, as it is unknown whether the device was used then. The estimate is the charge left, or still to fill, divided by that rate, so it is hours of use and shows in hours (for example "~81 h left"). Until a device has learned a rate, the estimate comes from how its percent moved over the elapsed time. The expanded devices page says it is collecting battery data until there is enough to go on for a new device, then shows the estimate; a known device keeps its estimate after a reconnect. The readings are shared by every profile and are kept when the option is turned off or the profile changes; "Clear readings" deletes them. Nothing is sent anywhere. Stepped readings are not estimated.
- **Device list**: rename a device, drag to reorder, set the color of each state, and choose separately whether it shows on the page and when collapsed, and whether its battery is read. Once you have changed the list, disconnected devices stay in it; choose "Forget" for one you no longer need.
- **When collapsed**: turn on "Device batteries" for the notch or capsule under Settings › Collapsed view › Content, and each device shows as a ring; the figures beside the rings are optional. Without auto width, when they do not fit, the batteries narrow together with the other parts, each in proportion to its width, and scroll back and forth in the room they keep, as the notices part does.

## Acknowledgements

Parts of the protocols are ported from or follow these open-source projects; the full licenses are in [ThirdPartyNotices.txt](../../src/BrimDeck/ThirdPartyNotices.txt):

- [device-battery-viewer](https://github.com/CharlesGool/device-battery-viewer) (Logitech HID++)
- [razer-battery-report](https://github.com/xzeldon/razer-battery-report) (Razer)
- [ATK-A9-Battery](https://github.com/Lkig/ATK-A9-Battery), [atkctl](https://github.com/cobanov/atkctl) (ATK, VXE)
- [InphicBatteryTray](https://github.com/Tan-TanZi/InphicBatteryTray) (Inphic)
- [aj179-linux](https://github.com/Rockeyxx/aj179-linux) (AJAZZ)
- [HaloBattery](https://github.com/HeyOkay/HaloBattery), [vigil-watt](https://github.com/evren-oct/vigil-watt), [mousedock](https://github.com/late-autumn-gif/mousedock), [Voltide](https://github.com/sdparklab/Voltide) (mice, keyboards, headsets and controllers of many brands)
- [mouse-battery-tray](https://github.com/incconutwo/mouse-battery-tray) (incconutwo), [mouse-battery-tray](https://github.com/misaka310/mouse-battery-tray) (misaka310)
- [rapoo-tray](https://github.com/Iris-0109/rapoo-tray), [mousectl](https://github.com/D3m0nZOnFire/mousectl), [rapoo-software-linux](https://github.com/pedro3z0/rapoo-software-linux) (Rapoo)
- [rivalcfg](https://github.com/flozz/rivalcfg) (SteelSeries mice)
- [SDL](https://github.com/libsdl-org/SDL) (Flydigi, 8BitDo, NVIDIA SHIELD, Xbox 360 controllers)
- [betop-battery](https://github.com/oitsukiii/betop-battery) (BETOP)
- [GamesirBatteryTray](https://github.com/WWWyyy452/GamesirBatteryTray), [gamesir-battery-tray](https://github.com/agnostos-t/gamesir-battery-tray) (GameSir)
- [darmoshark-m3-configurator](https://github.com/Barba2k2/darmoshark-m3-configurator) (Darmoshark)
- [Jingzao-JZM5-Battery](https://github.com/LANMIN-X/Jingzao-JZM5-Battery) (JD Jingzao)
- [pulsar-x3-python](https://github.com/jonkristian/pulsar-x3-python) (Pulsar)
- [YesCharge](https://github.com/Yesid-Robayo/YesCharge) (CAROTMAS)
- [aula-keyboard-battery-tray](https://github.com/KhromotozzDevOut/aula-keyboard-battery-tray), [Aula-F75-Max-Driver](https://github.com/VitalyArt/Aula-F75-Max-Driver) (AULA keyboards)
- [mchose-macos](https://github.com/Klegus/mchose-macos) (MCHOSE)
- [ShowMeTheConnection](https://github.com/NaoCoding/ShowMeTheConnection) (KZZI)
- [Headroom](https://github.com/patalbansishashank/Headroom) (Skullcandy, Audeze), [eh-fifty](https://github.com/tdryer/eh-fifty) (ASTRO A50)
