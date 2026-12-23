# System monitor readings

The system monitor page shows the CPU, GPU, memory, network, drives, temperatures, power, battery and frame rate. This page explains where each reading comes from and what its limits are. The settings are under Settings › Display and readings.

Every reading is read and shown only on this PC, never saved or sent. Unless stated otherwise, reading needs no administrator rights and installs no driver.

## Readings at a glance

| Reading | Default | Where to switch it | Notes |
| --- | --- | --- | --- |
| CPU, memory, download, upload | Shown | When expanded › What the page shows | The CPU also shows the usage of each core |
| GPU | Shown | When expanded › What the page shows | With more than one graphics card, choose which one shows |
| Busiest apps | Shown | When expanded › What the page shows › Process list | Sorted by CPU, memory or GPU; click an app for its details |
| Drives | Shown | When expanded › What the page shows › Drives | Internal drives only |
| System power and this PC's battery | Shown | When expanded › What the page shows › Power and battery | PCs without a battery show no battery |
| Temperatures | Hidden | When expanded › What the page shows › Temperatures | CPU, GPU and solid-state drives |
| Frame rate | Hidden | When expanded › What the page shows › Frame rate | Needs permission the first time |

The readings shown in the notch and capsule are chosen under "When collapsed".

## Choosing what the expanded page shows

Under "When expanded", "What the page shows" has a chip for each reading, clicked to show or hide it: CPU, GPU, memory, download, upload, frame rate, drives, power and battery, the process list, and temperatures. The temperatures are shown beside the CPU and the GPU; a drive's is at the end of its line when there is room, and in the drives' tooltip.

"Order on the page" under it is a sketch of the expanded page, with a block for each part of the page: the CPU and GPU are one block, memory, download and upload another, and the frame rate, drives, and power and battery one each. Drag a block, or select it and press Alt+Up/Down, to move it up or down the page. Memory and the network share a block, memory on one line and the network on the next; on a very short panel they share one line, in the same order. The download and the upload sit side by side on the network's line: drag either across the other to change sides, or up or down to move memory, download and upload as one block. Drag memory up or down within the block to change it round with the network; dragged out of the block, it takes the whole block. The process list is drawn with a dashed outline: the panel's size places it, at the side or below, and it cannot be dragged. "Restore the default order" puts the order back without changing what is shown; it is grey while the order is the default.

- The checks here only affect the expanded page, and the checks under "When collapsed" only affect the notch and capsule; neither changes the other.
- The page lays itself out for what is chosen: a single reading fills the page; when room runs short, minor lines such as the frame rate and drives go first, then the network and memory are compressed, and nothing overlaps or leaves the page. Download and upload share one line and can be shown one at a time.
- With nothing chosen, the expanded page shows a note and an "Open settings" button, and asks for no data. A reading that is not chosen is not requested by the expanded page; collapsed rows and the delay-retention window still read what they need.
- Until you change these switches or the order, the expanded page is exactly as before the upgrade; the old switches for the process list, drives, power and battery, and frame rate are now part of "What the page shows".
- With both the CPU and the GPU shown, click the smaller one on the expanded page to choose which one is shown large.

Under **When expanded › Layout mode**, choose **Reorder only** or **Grid layout**. In reorder mode, drag reading groups to change their order.

In grid mode, each row has four columns. Drag available readings into the grid. Drag a tile to move it, and the other tiles make room as you go. Drag the handles on its edges to resize it. Click the cross at a tile's top right to remove it from the grid. A CPU or GPU tile one row high shows total usage (with the last minute's curve when two columns or wider); two rows or more show its own graph. Memory can take two rows; download, upload, a drive, the frame rate, and power and battery take one. Memory, download, upload, and each drive letter can be placed independently. Power and battery, frame rate, and the process list can also be placed in the grid. Use arrow keys to move a tile, Shift+arrows to resize it, or Delete to remove it.

Each mode keeps its own settings, and the grid is saved in the profile. A disconnected drive keeps its position and resumes showing readings when it returns. Each column is always a quarter of the expanded page; a layout using fewer columns sits in the middle. Resizing the panel keeps the arrangement, and every row has a fixed height: to make a CPU or GPU graph or the process list taller, give it more rows in the settings. Rows that do not fill the panel sit in its middle; on a panel too short for every row, scroll the grid. A download or upload tile one column wide shows the rate and its curve; from two columns it also shows the traffic over the chosen period.

## CPU and GPU

- CPU usage is worked out from the time the processor is busy (including WSL2 and virtual machines), as Task Manager does from Windows 11 24H2.
- With more than one graphics card, the discrete one shows by default. Click the large GPU reading on the page to show the next card, or choose one under General › GPU.
- GPU usage comes from the graphics driver by default (NVIDIA, AMD, Intel), which matches nvidia-smi and HWiNFO; where the driver gives no reading, it is worked out as Task Manager does. If the driver's reading is wrong, choose Windows under Sources › GPU usage.
- In the process list, each process's GPU is the same as in the GPU column of Task Manager's Processes tab: its busiest engine across all graphics cards.
- For an app with several processes, their use of each engine is added up first, and the busiest engine is taken then. Task Manager's group row takes only its highest process, so when several processes use the same engine at once, the figure here is higher than Task Manager's. The list here also puts every process of one program in one row, while Task Manager groups a program only with the processes it started.
- A process's GPU reading always comes from Windows, whatever the GPU usage source, so it may not match the GPU usage on the page.
- A wide process list shows CPU, memory and GPU in each row, each column under its sort button; a narrow one shows only the figure it is sorted by. When the list opens, GPU shows "—" until a following update brings the figure. PCs that cannot read a process's GPU show neither the GPU column nor the GPU sort.

## Core display: columns and dot matrix

By default each of the CPU's logical processors is drawn as a thin column. A machine with many threads (192, for example) cannot fit that many columns, so the cores can be drawn as a dot matrix instead: one small square per logical processor, filled from the top down and then to the right with the fastest kind of core first. The brighter the square, the higher the load; a core at the warning or critical level takes that level's color. The matrix works on the expanded page, in the notch, the capsule and the side column, and on the expanded page pointing at a square shows the core's name, load and frequency (the collapsed readings never took the mouse, so they have no tooltip).

Choose it under "General > Core display":

- Auto (default): columns while there are few cores, exactly as before. The matrix takes over when the columns would be thinner than 2 device pixels (expanded page), or no longer fit the collapsed reading's room (about 37 cores and more). A usual 8 to 32 core PC is not affected.
- Columns: always columns.
- Dot matrix: always the matrix.

Set **Cores per matrix row** to 0 for automatic layout. Auto favors a complete rectangle when the cells remain readable, and centers the last short column in tight spaces. Choose 1–64 to set a preferred row width. If a panel cannot fit that width, it temporarily uses automatic layout and keeps your saved preference. This option applies only to the dot matrix.

The squares are as large as the room allows, on whole device pixels at any display scale, with a one-pixel gap where there is room and touching where there is not. The frequency line of a column has no equivalent in the matrix; point at a square to see it.

## GPU engines when collapsed

The readings table under "When collapsed" has a "GPU engines" row, off by default. Turned on, the notch, the capsule and the side bar show the usage of the current graphics card's engines as boxes: the engine's short name inside, the outline showing the usage, without figures. They are drawn like the drive letters' boxes.

Choose which engines show in the row's menu; 3D, video decode and video encode are chosen by default. With "Only the highest", only the busiest of the chosen engines shows, changing with the readings.

| Short name | Engine |
| --- | --- |
| 3D | 3D rendering |
| CMP | Compute |
| CPY | Copy |
| DEC | Video decode |
| ENC | Video encode |
| VP | Video processing |

Other engines show the first three letters of their name. The menu lists only the engines the current card has, or those in the table and those already chosen before the card has been read and while it sleeps. The short names and the data are those of the GPU engine graph on the expanded page, and come from Windows. The outline takes the GPU color, or the warning or critical color once that engine's usage reaches the level.

The boxes appear once the engines have first been read. While the card sleeps they stay, empty; a PC whose engines cannot be read does not show them. The Full and Brief presets leave this row as it is.

## Traffic

On the expanded page, the network line shows the traffic over a period after the download and upload rates, such as "Today 2.31 GB"; with less room it shows the figure alone, and with less still only in the tooltip. In the collapsed row, the readings table has "Downloaded" and "Uploaded" rows of their own, shown with a double arrow; turn either on alongside the rates or without them.

Choose the period under General › Traffic period:

- Today: from midnight local time, starting over each midnight.
- 1 day, 7 days, 30 days: that long back from now.

The traffic comes from Windows' own record, the one the Data usage page in Windows Settings shows, so it includes the time BrimDeck was not running and does not start over when it restarts. Wi-Fi, Ethernet and cellular networks are counted; a VPN or another virtual network is not counted again, as its traffic is already counted on the network it runs over. Windows updates its record a little later, so traffic that has just happened may be counted some time afterwards.

## Used and free

Memory and the drives show what is in use by default. Choose Free under General › Memory and drives, and the collapsed row and the expanded page show what is left instead: the figures, the dials and the bars all show how much remains. The color still follows the share in use, so little room left shows in the warning or critical color.

Free memory matches Task Manager's "Available" and includes the system file cache; on the expanded page's bar the cache is the lighter part.

## Drives

- The expanded page has a line for each physical drive. It starts with a box for each of the drive's letters, whose outline shows the drive's activity: the share of time the drive is busy with reads and writes, the same as Task Manager's "Active time".
- After the boxes come the data the drive reads and writes each second, and a bar and percentage of its space in use (or free, see the section above). The bar has a part for each letter, sized to the letter's capacity. With Temperatures on and room enough, the line ends with a solid-state drive's temperature.
- High activity, a nearly full drive or a high temperature shows in the warning or critical color.
- On a narrow page the line tightens its spacing, leaves out the bar, shortens the rate units ("110 MB/s" becomes "110M"), then leaves out the temperature, and last the percentage. When the page has no room for every drive, the remaining drives share one line.
- The tooltip lists each drive's space in use (and that of each letter on a split drive), temperature, reads, writes and activity.
- In the collapsed row, each chosen letter has a box with the letter inside, and the letters on one drive sit side by side. The outline shows usage (the share of the letter's space in use, the default) or activity, chosen under Boxes in the drives' figures menu.
- With Value on, the boxes can be followed by the read/write rates, usage, activity and the temperature, any of them together; read/write is the default. The figures do not depend on what the boxes show: with the boxes showing activity, the figures can show usage. Layout chooses two lines or one line; in two lines, reads stand above writes and the other figures stand two by two. Usage is shown for each letter; read/write, activity and temperature belong to the physical drive, so the letters on one drive show them once. Only solid-state drives show a temperature. With Value off, only the boxes show.
- With "Only the highest" chosen under Letters, the collapsed row shows one of the chosen letters: the one with the highest share of space in use when the boxes show usage, or the most active one when they show activity, changing with the readings. The read/write rates and the temperature are those of the drive holding that letter.
- Read/write and activity come from Windows' own drive statistics and are read only while the page or the collapsed row shows them. Reading them sends nothing to the drive, does not wake a sleeping drive, and needs no administrator rights.
- Only internal drives are listed, not USB sticks, SD cards, external, network or optical drives.

## Temperatures

"Show temperatures" is off by default. Temperatures that cannot be read are not shown.

| Item | Source |
| --- | --- |
| CPU | By default, the ACPI thermal zones the motherboard firmware provides. Many PCs do not provide them, and on some the figure is the motherboard's rather than the CPU's own |
| GPU | The temperature the graphics driver reports to Windows, as Task Manager shows it; where there is none, the interfaces that NVIDIA's, AMD's and Intel's drivers ship |
| Drives | The temperature a solid-state drive reports. Drives in RAID mode (for example Intel Rapid Storage Technology) are not asked for a temperature |

When the CPU temperature cannot be read, there are two ways to get it:

- Turn on [enhanced sensors](enhanced-sensors.md), so BrimDeck's sensor service reads it from the processor.
- Run HWiNFO (with shared memory on) or LibreHardwareMonitor (with its remote web server on); BrimDeck reads the figure from them.

The tooltip of a temperature names its source.

If the PC freezes while a temperature or a power figure is being read, BrimDeck stops reading that item the next time it starts. Stopped items are listed under "When expanded" and can be turned back on one by one.

## System power

The page shows the whole machine's power draw in watts with the last minute as a curve; the tooltip lists what the figure is made of and where it was read. The figure is taken in this order:

1. **The PC's own power meter**: a measured reading of the machine's draw, where Windows exposes one. Some desktops report a figure that misses the discrete GPU's rail; a reading below the processor plus the discrete GPU board power is treated as incomplete and replaced by the component sum.
2. **The battery's discharge**: while a laptop runs on battery, what the battery supplies is what the machine draws.
3. **The sum of the components**: the processor's power plus the board power of discrete graphics cards (NVIDIA, AMD, Intel). This is an estimate that leaves out the display, drives, fans and power-supply loss, and the tooltip says so.

Power is read only while the system monitor page is open or the notch or capsule shows it. An NVIDIA card's board power is read through nvidia-smi, which ships with its driver, and only while the card is working, so a sleeping discrete card is never woken.

PCs whose CPU power cannot be read (some AMD PCs, for example) can turn on [enhanced sensors](enhanced-sensors.md) for that too.

## This PC's battery

Laptops and tablets show their own battery at the right end of the power line:

- The charge, followed by the time left or the time to full where Windows gives one. While the PC is plugged in, the battery icon shows a plug.
- The tooltip has the charge or discharge rate, the Windows power mode, Battery saver and the battery's health (full-charge capacity against design capacity).
- While the PC runs on battery, a charge of 25% or less takes the warning color and 15% or less the critical color; a plugged-in battery never takes either.

This is the PC's own battery. For wireless mice, keyboards, headsets and other devices, see [Supported devices](devices.md).

## Frame rate

With "Show the frame rate" on, the page shows the frame rate of the program in front under the network rates, with its name and its display's refresh rate; while that program draws nothing, it shows the last program that did.

Reading frame rates needs the current user in Windows' Performance Log Users group. The first time you turn it on, Windows asks an administrator to confirm once, and it works from the next sign-in. The frame rate is read only while the system monitor page is open or the notch or capsule shows it.

## Colors

The readings' colors follow the panel theme by default; presets and your own colors are under "General".
