# Weather

The weather page shows the weather of the current location or a saved city: the left column is the weather now and what needs attention, and the right column switches between the hourly forecast, the daily forecast and the details. The source depends on the place: [Xiaomi Weather](#xiaomi-weather) for places in mainland China and [Open-Meteo](#open-meteo) elsewhere, neither needing any setup; [QWeather](#qweather) can be chosen instead (with your own API host and API key).

## The weather page

**Left column: now**

- **Place**: an arrow before the name means the current location. A click opens the city menu with the current location and the saved cities, each with its last temperature; "Manage cities…" opens the weather settings.
- **Temperature and weather**: the temperature now, the weather, and today's range (such as "45–59°F"). Every temperature carries its unit (°C or °F).
- **Hints**, only what matters now:
  - Weather warnings, colored by level with a weather hazard icon; several show as "+N" with severity dots. Clicking a warning shows its full text, active time, and safety advice in the right column (or inline when the panel is narrow and short), where you can step through or jump between warnings; click again or Back to return.
  - One sentence: rain or snow within two hours comes first, when it starts and stops (Xiaomi Weather's and QWeather's own words for it are used as they are, in Chinese only). Otherwise, in Chinese, the source's own summary (Xiaomi Weather's), followed by the difference from yesterday when it is 3 degrees or more; without a summary from the source (and always in English), when precipitation comes within 24 hours, or when the sky clears or clouds over, then tonight's low and the difference from yesterday.
  - The next two hours' precipitation, when there is any: five minutes a bar in China; fifteen minutes a bar abroad, where only central Europe, the area around France and North America have it. Each bar is as tall as the precipitation in its span. For rain, bands on the left name the grades (light, moderate, heavy and so on), from the grade of the lightest bar to the one above the heaviest, so a bar shows how far it is within its grade. In China the grades are the China Meteorological Service Association's short-duration rainfall grades (T/CMSA 0013—2019, the 10-minute figures halved for 5 minutes); elsewhere the American Meteorological Society's rain rates (the hourly figures quartered for 15 minutes). Snow has no grades. When room is short, the summary's second line, then the grades, then the times under the bars give way, and at last the bars.
- **Four readings**: feels like, humidity, wind and air quality.
- **Update time and source**, with the update button at the right. After a failed update the line turns to the caution color and says "Update failed"; when the data is more than an hour old, the temperature and readings are dimmed, the sentence says how old the data is, and the hours that have passed are left out of the chart.
- **Dot-matrix style** (Settings › Weather › Display › View style): pairs an animated dot-matrix sky on the left—reflecting current conditions (cloud cover, wind, rain and snow intensity, visibility, daylight and moon phase, as well as freezing fog, dust, blizzard, hail, and extreme temperatures) above a horizon that automatically adapts to the place's elevation, landform, and surroundings across 14 scenery types (such as alpine peaks, karst hills, coastal bays, riverside lakes, city skylines, pine ridges, desert dunes, and polar icefields), or can be picked manually under "Dot-matrix sky backdrop"—with the city switcher, current readings, Live status (showing local time only for cities in another time zone), an hourly dot-icon forecast, and daily temperature range bars on the right. Click the sky card to switch to Details; when warnings are active, a warning pill appears in the top-left corner and clicking it shows the warning's full text and advice on the right. The dot-matrix sky and 7×7 glyphs are ported from [bilibili-margin](https://github.com/jiuyang5354/bilibili-margin) (MIT License, adapted from [Weather Widget](https://21st.dev/@vijayksingh/components/weather) by vijayksingh on 21st.dev, MIT License), with colors adapted to the active panel theme.

**Right column: Hourly, Daily, Details**, chosen with the switch at the top right; the choice is kept.

- **Hourly**: the temperature and the chance of precipitation in one chart (each point lies at the hour's actual temperature; the figures are rounded), each bar of the chance with its percentage, one column an hour, as many hours as the width holds, from one to three hours before the current one (earlier when more hours fit), each hour with its icon, temperature and time; the past is dimmed and a line marks now. The daytime is slightly lighter, with the sunset, the sunrise (each with its icon) and the next day marked below. The title names the day the chart starts on, with its date. Point at an hour to see its weather, temperature (as the source gives it, to two decimals at most), chance of precipitation, wind, air quality and more. The arrows beside the title (one hour a step; the chart slides there), the mouse wheel or a drag go back to midnight yesterday and on to 72 hours ahead at most (as far as the source goes; Xiaomi Weather gives 23 hours); the panel opens at the default place again. Today's past hours come from Open-Meteo itself; Xiaomi Weather and QWeather give none, so they come from the hours this PC recorded (the observation where one was read at the time, otherwise the forecast of the time) and, where it has none, from Open-Meteo. Hours with no data are not drawn.
- **Daily**: a row a day with the weather, the chance of precipitation (from 30%), the low and the high, and a bar whose place and length show the day's range among the listed days; today's bar has a dot at the temperature now. Point at a day to see its wind and, where the source gives it, its air quality beside the title.
- **Details**: Now, Sun and moon, Air quality and Indices; readings and groups the source does not give are left out. Indices show their level; point at one for its advice.

**First use**: when the location could only be estimated from the network address, the hints say so and offer "Use precise location" (opens the Windows location settings) and "Choose a city". After either, the hint does not show again.

**Panel size**: under 600 wide the page has one column; under 220 high the left column keeps the place, the temperature and one line, and the hourly chart becomes a row of cells, one an hour, as many as the width holds, which the arrows and the mouse wheel move the same way. The page's size is set in Settings › Expanded view.

## When collapsed

Turn on "Weather" for the notch or the capsule in Settings › Collapsed view › Content, and the island shows the weather icon and the temperature; with the dot-matrix page style the icon is a 7×7 dot-matrix one, and when weather warnings are active, a small severity dot appears in the top-right corner of the weather icon. Settings › Weather › When collapsed adds the place name (its last level) and the condition, and chooses the actual or the felt temperature. Once the observation is two hours old, the island uses the cached forecast for the current hour at that location. If there is no matching forecast, the last observation stays visible. To see the observation time, open the weather page and select Details.

## Alerts

Alerts are [live notices](notices.md) that show once on the island, for the place the panel shows only:

- **Weather warnings**: when a new warning is issued or escalates in severity for the place, showing its name, active time, and safety advice in its Blue/Yellow/Orange/Red color. Clicking a weather warning notice on the island opens that warning on the weather page (if the weather page is turned off or the warning is no longer active, it opens the panel as any other notice does: on the notices page by default, see [Notices](notices.md)). Places in mainland China have warnings from Xiaomi Weather (or QWeather when it is chosen), places in the US from the US National Weather Service; Open-Meteo gives none.
- **Rain alerts**: once when rain or snow is to start within two hours, such as "Rain in 25 min"; once per spell. In the notice list it gives the times, such as "Rain expected from about 10:30, stopping around 11:10, up to moderate." (without the end when it cannot be seen yet; snow and sleet have no grade), and each place keeps only its latest. Clicking a rain alert on the island opens the weather page with the next two hours' bars (when the weather page is turned off, it opens the panel as any other notice does). The source must give minute precipitation: Xiaomi Weather or QWeather (in China only, a value every 5 minutes), or Open-Meteo (only in central Europe, around France and in North America, a value every 15 minutes); elsewhere there are no rain alerts.

Both can be turned off in Settings › Weather › Alerts, and both are kept in the notice list. A notice names the place by the lowest two levels of its name: Chinese names from the larger to the smaller, such as "余杭区五常街道", others from the smaller with a comma, such as "Brooklyn, New York". While notices are off, paused, or held back during focus and presentations, neither shows on the island or plays a sound.

### Updates in the background

While the weather page is not open, BrimDeck updates in the background only what is in use: the current conditions and warnings when the collapsed island shows the weather, warnings when weather warnings are on, and minute precipitation when rain alerts are on. With none of these, and the weather page not updated in the background, nothing is fetched and the location is not looked up. How often depends on Settings › General › Resource use:

| Resource use | Background updates | Location |
|---|---|---|
| Smooth | Every 10 minutes (QWeather) or 15 (the other sources); with the weather page on, the hourly and daily forecasts, air quality and the rest are kept up to date too, so the page opens on current data | Every hour |
| Balanced | Every 15 minutes; the rest of the weather page is updated when the page opens | Every hour |
| Saver | Every 30 minutes; the rest of the weather page is updated when the page opens | Every 2 hours |

When the weather page opens, it shows the last data at once and updates meanwhile, replacing it in place when the update is done; the update button in the footer turns while it runs. Data more than an hour old is dimmed until an update succeeds.

## Settings

- **Location**: "Use current location", with the place found and how it was found below it; the saved cities, which can be dragged into order and removed (up to 10); "Add city" opens a search window: type a province, city, district, town or subdistrict, in part if you like. The first result is chosen at once; press Enter or click to add it, or move the choice with the arrow keys. A province lists its cities below it, a city its districts, and a district its towns and subdistricts.

**Services the search and the location use**: words in Chinese are looked up in Xiaomi Weather's place search (cities and districts, and places abroad) and China Weather's (towns and subdistricts), and a province's cities in China Weather's list of places; words in Latin letters in Open-Meteo's place names, or Xiaomi Weather's when Open-Meteo cannot be reached. To name the current location, its position is sent to BigDataCloud (in mainland China too); in mainland China the position is also sent to Xiaomi Weather to find the district, whose full name may then be looked up by its name in Xiaomi Weather's place search. Without the Windows position, the network address is looked up at China Weather first, and at ipwho.is when it is outside mainland China or that fails; the position ipwho.is gives is named as above. These services receive only the words searched, the position or the network address, never an account or other personal details. Where the weather data comes from is described under [Data sources](#data-sources).
- **Display**: view style (Classic or Dot matrix, each keeping its own expanded panel size; the dot-matrix sky stays still when BrimDeck animations are off, Windows Reduced Motion is active, or High Contrast is enabled), dot-matrix sky backdrop (for Dot matrix style: adapts automatically to the place's topography by default, or lets you pick any of 15 scenery styles), temperature unit (Celsius or Fahrenheit; with Fahrenheit, pressure is in inHg and distances in miles), and wind speed unit (Beaufort scale, km/h, m/s or mph).
- **When collapsed** and **Alerts**: see above.
- **Data source**: "Automatic" picks a suitable weather service for the region of each place (see [Data sources](#data-sources)); "QWeather" gets the weather from QWeather and needs your API Host and API Key.

## Data sources

With "Automatic", the source is decided by each place's own position, not by the PC's network address or the current location: when the panel switches to another city, the source switches with it. Xiaomi Weather gives places in mainland China a number starting with `weathercn:`; such places use Xiaomi Weather, the others Open-Meteo. Cities in China added by search carry the number; for a place without it (such as a city saved earlier, or the current location), BrimDeck sends its position to Xiaomi Weather once and remembers the answer; when that fails, the place uses Open-Meteo and is looked up again later. When Xiaomi Weather cannot be reached or answers with an error, the place uses Open-Meteo for a while and then tries Xiaomi Weather again. The footer names the service the data actually came from.

Places in the US also get their warnings from the US National Weather Service, whichever source is chosen. A place's country code decides; for a place without one (such as a city abroad added by a Chinese search, or the current location), the service is asked once, and the answer remembered, only when the position lies within the rough area of the US (the mainland, Alaska, Hawaii); places outside it are not asked.

What each service receives: Xiaomi Weather the place's position and its Xiaomi Weather number (for a place without the number, the position is sent to Xiaomi Weather once to find it); China Weather the position; Open-Meteo the position; the US National Weather Service the position of a place in the US; QWeather, when chosen, the position and your own API key. Positions carry at most 4 decimals (about 10 m), 2 for QWeather. None of these needs an account or carries other personal details.

When the dot-matrix sky backdrop is set to Auto or any preset except Classic hills, BrimDeck queries Open-Meteo for nearby elevations, including in mainland China and when you use QWeather. It rounds the center to a 0.05° grid (about 5.6 km north to south, with east–west spacing varying by latitude) and calculates 16 surrounding sample points from that center. BrimDeck caches elevations locally and tries to refresh them on the next use after 90 days. If the refresh fails, the previous terrain remains available. Entries unused for 14 days are removed.

### Xiaomi Weather

Used by default for places in mainland China; free, with no setup. It gives the current conditions, hourly data (the next 23 hours, with the chance of precipitation), a 14-day forecast, yesterday's high and low, sunrise and sunset, air quality (China's standard), two hours of minute precipitation, warnings and a one-sentence summary; it has no issuer of warnings, no visibility and no indices. The temperature, humidity, wind and weather under "now" come from China Weather's conditions at the position, which are closer to the place than the district's; when they cannot be had, Xiaomi Weather's own are shown. With the grid's temperature, the feels-like is Xiaomi Weather's moved by the difference between the two temperatures, so it keeps Xiaomi Weather's own gap to the temperature. The requests carry the place's position and its Xiaomi Weather number.

These services of Xiaomi Weather and China Weather are not published for public use and may change or stop at any time; when that happens, Open-Meteo is used instead.

### Open-Meteo

Used by default outside mainland China; free, with no sign-up or setup. It gives the current conditions, hourly data (from midnight yesterday to 72 hours ahead), daily forecasts, air quality (US AQI) and minute precipitation (only in central Europe, around France and in North America), but no warnings or indices.

### QWeather

Optional; when chosen, it is used for every place. Needs your own API host and API key: sign up in the [QWeather console](https://console.qweather.com), create a project and a credential, then click "Set up" under Settings › Weather › Data source › QWeather, where you can test the connection (it counts toward your usage). The key is stored encrypted on this PC. The free plan is enough for everyday use.

QWeather gives the current conditions, hourly and daily forecasts, air quality, minute precipitation (in China), warnings and indices; missing days of its daily forecast are filled from China Weather in China and from Open-Meteo elsewhere.

### Location

1. Windows location first (GPS or Wi-Fi, tens to hundreds of metres); the position is named down to the subdistrict or town in mainland China, and to the city elsewhere.
2. When Windows gives only a rough position, the place shows to the city only.
3. Without Windows location, the city is estimated from the network address.

### Updates and cache

While the weather page is open it updates every 15 minutes; after a failed update it tries again in 5 minutes, and at once when the network is back. Each kind of data is cached on its own and used while it is current, which saves requests; after a failed update the last data is still shown. The cache is kept on this PC, and entries unused for 14 days are removed.
