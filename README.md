# EarthWatch3D

A Windows desktop app (C#, WPF, HelixToolkit) that shows a 3D Earth with what is happening on it now.

> **Status:** plans 1–4 are done, including lightning over Europe and Africa (Meteosat MTG, which needs a free
> EUMETSAT key).

## What works today

- **Globe:** NASA Blue Marble imagery with Natural Earth coastlines and country borders (the **Boundaries** layer). Rotate it and zoom in and out. An optional layer (off by default) draws the tectonic plate boundaries, coloured by type: red converging, yellow spreading, blue sliding past.
- **Night shading:** the night side is darkened with a slight blue tint, with a soft twilight edge, and a thin gold
  line marks the day/night boundary (sunset and sunrise), so it shows even over dark ocean. The image is recomposed every minute (and after the PC wakes from sleep), so the line moves.
- **Sun and Moon markers:** the points directly under the Sun and the Moon are marked on the globe. The Moon marker
  shows the current phase. Hover over a marker for a tooltip: it is where that body is directly overhead, which is
  also the closest point on Earth to it.
- **Arrows:** when the Sun or Moon is off screen, an arrow at the window edge points toward it
  ("Sun (behind)" / "Moon (behind)" when it is behind you, the camera: for example the Sun while you look at the day
  side). Arrows keep clear of the Sun & Moon card. When the Sun or Moon is in view but the Earth is in the way, its icon
  is dimmed and labelled "Sun (behind Earth)" / "Moon (behind Earth)".
- **Sun & Moon card** (top right): the sub-solar and sub-lunar points, the Moon's distance and how much of it is lit,
  updated every second, with **Face Sun** and **Face Moon** buttons. The chevron collapses the card.
- **Earthquakes** (USGS, every minute): a disc on the globe for each quake, sized by magnitude and coloured by age,
  with a label on M5 and above. Quakes under an hour old pulse while the view is live.
- **Tropical cyclones** (NHC every 15 min, GDACS every 15 min): a glyph coloured by category, the past track as a
  solid white line, the forecast track dashed, the forecast cone in white and the GDACS wind areas, all drawn
  correctly across the date line. When NHC and GDACS report the same storm it is shown once, from NHC.
  In replay a storm moves along its observed track (NHC best track, GDACS track points), never along the forecast; a
  grey glyph means its strength at that time isn't known.
- **US weather alerts** (NWS, every 2 min): the alert areas drawn on the globe in the standard NWS colours. Alerts that
  name forecast zones instead of giving an outline are drawn once the zone outlines have downloaded (kept on disk for
  30 days). Warnings are shown by default; watches, advisories and statements can be added.
- **Severe storms** (NASA EONET, every 30 min): a dot with its recent track, for storms not already shown from NHC or
  GDACS.
- **Volcanoes** (Smithsonian / USGS weekly report, and USGS alert levels; off by default): a triangle for each volcano in
  the newest Weekly Volcanic Activity Report (filled white for new activity, outlined for continuing), with its name
  beside the new ones, and a ring in the USGS aviation color code (yellow, orange or red) for a US volcano with a raised
  USGS alert; the alert level (Advisory, Watch, Warning) is on the card and in the hover. The report's feed can lag the
  Smithsonian's website by weeks; the card says which report is shown and how old it is, and the US alert counts. The
  report is read every 3 hours and the alerts every 30 minutes; both are saved, so an older time on the time bar shows the
  report in force then, and the alerts only if the app checked them within the hour before (otherwise the card says they
  were not checked at that time).
- **Hover and click:** hovering over an event shows a one-line tooltip; clicking it opens a details panel with a link
  to the source's own page.
- **Lightning** (live only): flashes over the Americas and the Pacific from NOAA GOES (about every 20 seconds), coloured
  by age with the newest brightest; the newest 30,000 are drawn. On by default; the Display options choose how long a
  flash stays on the globe (5 to 60 minutes). It is hidden while you replay the past.
- **Lightning over Europe and Africa** (Meteosat MTG, with your own free EUMETSAT key from Settings): updated every
  10 minutes, so the newest flashes are a few minutes old; the legend's MTG line says how old. With the 5- and
  10-minute windows Europe and Africa can be empty for part of each 10-minute Meteosat cycle; use 15 minutes or more to
  avoid that. Contains EUMETSAT data.
- **Clouds** (NASA GIBS): a cloud image from the previous day's VIIRS satellite pass, fetched once a day. Off by
  default.
- **Temperature** (NOAA GFS weather model): the air temperature 2 m above ground around the world, for the hour nearest
  the time bar, live or in the replay. A card at the lower left shows the color legend in °F and °C, the hour of the map
  on the globe and the source; pointing at the globe gives the reading there. The values are a weather model's, not
  thermometer readings. Off by default: about 22 MB a day while on, plus about 0.9 MB for each earlier hour you replay
  (about 150 MB for a whole week of replay), kept on disk for the 7 days. While it is on, clouds and night shading are
  hidden, so each color always means the same, and flashes, quakes and storms have a dark edge, so they show on every
  color.
- **Temperature, Climate view** (NASA GISTEMP v4): the card's **Climate** button shows each year since 1880 as its difference
  from the 1951–1980 average (the card says "Difference from the 1951–1980 average"). **White is the average, blue is cooler,
  red is warmer, gray is no data.** The scale runs from −4 to +4 °C (−7.2 to +7.2 °F), and a difference is shown with its
  sign and converted by ×1.8 only (+1.0 °C is +1.8 °F). The time bar is replaced by a year bar: a slider, step buttons and
  **Play** (4 years a second, about 37 seconds from 1880 to now). Climate opens on the last complete year, and Play from
  there or from the year in progress plays the whole record from 1880; from any earlier year it goes on from that year. The
  card shows the year in large type ("2025", or for the year in progress "2026 so far (Jan–Nov)"), NASA's global average for
  that year, and a small graph of it since 1880, where a hollow ring marks the year in progress ("2026 so far"). While that
  year has fewer than 6 months, the card says that single months swing more than whole years. Pointing at the globe gives for
  example "+2.3 °F (+1.3 °C) vs. 1951–1980 · 2025 · 52.0°N 3.0°W". The squares are 2° (about 220 km) and are drawn as
  squares. The colors are not thermometer readings: NASA spreads each station's reading up to 1,200 km, so color does not
  mean there was a thermometer there (82% of the globe has a full year of data in 1880, 94% in 1950 and 99% in each later
  year checked). **On land and sea ice the map shows the air's temperature, on open sea the water's surface temperature.**
  Their differences from average behave much alike, which is why NASA joins the two (see [NASA's questions and
  answers](https://data.giss.nasa.gov/gistemp/faq/)). NASA may revise recent months, as late reports and corrections come in.
  The app explains no causes and makes no predictions. **Live events are hidden in Climate** (quakes, storms, alerts,
  lightning, labels, and the Sun and Moon); their buttons keep their settings, and everything comes back with **Now** or when
  Temperature is switched off, with the time bar as you left it (still live, or at the same replay time). While Climate is
  open, lightning stops downloading. The first time Climate is opened it downloads about 26 MB, with the progress on the
  card; after that the app asks NASA at most once a day and downloads again only when NASA has published a new version of the
  maps. A download of the maps that has begun is finished and kept, also when you leave Climate, switch Temperature off or
  reach the daily limit on the way. Only the yearly maps are kept on disk (about 6 MB, in `cache\climate`), not NASA's file.
  If NASA cannot be reached, NASA's newer file cannot be used, or the daily limit put the check off, the saved maps are shown
  and the card says why and from which date they are. A file that cannot be used is not downloaded again; the app waits for
  another. With no maps saved, the card says what is wrong, and after a failed download offers **Try again**.
- **Data use:** the status bar shows how much has been downloaded today ("Today: 123 MB"). Settings can set a daily
  limit; when it is reached, lightning and temperature (Now and Climate) pause and the status bar says so, and the other layers carry on.
- **Settings** (gear button): the daily limit, km or miles, and your free EUMETSAT key and secret for MTG lightning. The
  key is stored encrypted for your Windows account.
- **About** (**i** button): version, credits, licences, the data folder and a button that opens the licence texts.
  **Welcome** appears on the first start and explains the basics.
- **Time bar** (bottom): the display time is live, or any time in the last 7 days. Step back or forward by 10 minutes
  or an hour, drag the slider, or play the replay at 1×, 60×, 600× or 3600×. The Sun, Moon, night side and events all
  follow the display time. **LIVE** jumps back to now.
- **Layer strip and Display options** (top left): show or hide each layer, choose the minimum quake magnitude, 24 h or
  7 days of quakes, which kinds of US alerts to show, the night-shade strength and the day/night line. Choices are
  saved.
- **Status dots** (bottom right): one per data source, green when its last update worked, amber while it is retrying
  and red after three failures in a row; hover for details. Events are cached on disk, so a restart without a network
  still shows them.
- **Errors:** a failed update affects only that source, and an unexpected error is logged and shown once, while the
  app keeps running. An error that repeats is logged in full once and then counted (one summary line a minute); if
  errors keep coming (more than 50 in 10 seconds) the app closes rather than hang. Each day's log file is capped at
  20 MB. If the globe image ever fails to compose, the plain Blue Marble is shown until the next try.
  The log folder is shown in About (Data and logs): `%LOCALAPPDATA%\EarthWatch3D\logs`.

## Install

You need Windows 10 (version 1809 or later) or Windows 11 on a 64-bit (x64) PC.

1. Download **`EarthWatch3D-Setup.exe`** from the [latest release](https://github.com/johnovanni/EarthWatch3D/releases/latest)
   or from [qapow.com](https://qapow.com/p/earthwatch3d/).
2. Run it. It installs to `C:\Program Files\Qapow\EarthWatch3D` unless you pick another folder, and adds
   **Qapow EarthWatch3D** to the Start menu (in the Qapow folder).

To update, run the newer setup; it installs over the old version and keeps your settings. Settings, caches and logs are
in `%LOCALAPPDATA%\EarthWatch3D`. To uninstall, find Qapow EarthWatch3D in
Settings → Apps → Installed apps.

If you installed the earlier MSIX package (v1.0.0), uninstall it first.

How the installer is built and signed is in [docs/release.md](docs/release.md).

## Build and run

You need Windows 10 or 11 and the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```
git clone --recursive https://github.com/johnovanni/EarthWatch3D.git
cd EarthWatch3D
dotnet run --project src/EarthWatch3D.App -c Release
```

`--recursive` also fetches the `external/AstroCore` submodule (the astronomy library) and `external/GlobeCore` (the
shared globe library). If you cloned without it, run `git submodule update --init`. That is enough: the app builds
GlobeCore against its own `external/AstroCore`, so GlobeCore's nested AstroCore need not be fetched (no `--recursive`
needed).

Run the tests with `dotnet test --filter "Category!=Perf&Category!=Network"`. The `Network` tests (for example, that every link in the About window still answers) use the internet; run them with `dotnet test --filter Category=Network`. The compose-time test is tagged `Perf`; run it in Release
with `dotnet test -c Release --filter Category=Perf`.

## Controls

| Action | What it does |
|---|---|
| Left-drag | Rotate the globe |
| Mouse wheel | Zoom in and out (closest about 300 km altitude) |
| Double-click the globe | Turn that point to the centre |
| Home | Back to the starting view (20° N, 40° W) |
| **Face Sun** / **Face Moon** (card) | Turn the globe so the point under the Sun or the Moon faces you |
| Hover over an event | A one-line tooltip (quake, storm, alert area or EONET storm; also the Sun and Moon markers) |
| Click an event | Open its details panel; click empty space, **×** or press Esc to close it |
| Layer strip buttons | Show or hide earthquakes, cyclones, US alerts, EONET storms, volcanoes, lightning, clouds, temperature, boundaries (coastlines and country borders), plate boundaries; ☰ shows the labels |
| **⋯** / **Display ▸** | Display options: minimum magnitude, 24 h or 7 days, alert types, night shade, day/night line |
| ◀◀ ▾ / ▾ ▶▶ | Step the display time back or forward (10 min or 1 hour) |
| Time slider | Pick any time in the last 7 days |
| ▶ and the speed box | Play the replay at 1×, 60×, 600× or 3600×; it becomes live when it reaches now |
| **LIVE** | Back to the present |

## Diagnostics

These command-line options are for checking the app without a screen capture tool. A bad value for
`--offline-samples`, `--display-time`, `--look-at` or `--climate-year` shows a message saying what is wrong, and the app closes.

| Option | What it does |
|---|---|
| `--snapshot <png path>` | Once the globe image is shown, saves a picture of the window (rendered by the app itself, at the window's DPI) as a PNG and exits. Exit code 1 if saving failed. |
| `--face-sun` | Once the globe image is shown, turns the camera to the Sun (as the Face Sun button does). With `--snapshot`, the picture is taken after the turn. |
| `--layers <list>` | Switches the named layers on for this run only (nothing is saved): any of `quakes`, `cyclones`, `alerts`, `eonet`, `volcanoes`, `coastlines` (or `boundaries`, the same layer: the Boundaries button), `plates`, `lightning`, `clouds`, `temperature`, separated by commas, for example `--layers plates`. |
| `--climate-year <year>` | Turns Temperature on in its Climate view at that year (1880 up to this year), for this run only (no setting is saved; a record that has to be downloaded is kept as usual). If the record has no map for that year, the nearest year it has is shown, and the log says so. With `--offline-samples` the record has four years: 1880, 1881, 2025 and 2026 to November. A year outside the range shows a message saying what is wrong, and the app closes. |
| `--look-at <lat,lon>` | Once the globe image is shown, turns the camera at once to look straight down on that point, in degrees (north and east positive), for example `--look-at 10,-165`. |
| `--delay-ms <N>` | With `--snapshot`: wait N milliseconds before the picture (default 1500). |
| `--dialog <about\|welcome>` | Once the globe is shown, opens that dialog over the main window. With `--snapshot`, the picture is of the dialog alone (the main window is not saved) and the app then exits. Without `--offline-samples`, closing the Welcome marks it as seen in your real settings. |
| `--snapshot-scenes <json> --snapshot-out <dir>` | With `--offline-samples`: one launch, one picture per scene in the JSON file (see `tests\SnapshotScenes\scenes.json`), saved as `<dir>\<name>.png`. Each scene has a display time, an optional `lookAt` or `faceSun` (neither: the home view) and the layers that are on (all others off). Exits 1 if any picture failed. `tools\PngDiff <dirA> <dirB> [--tolerance D] [--bbox]` compares two such folders pixel by pixel. |
| `--snapshot-recompose` | With `--snapshot <png path>`: saves two pictures instead of one, `<name>-a.png` and `<name>-b.png`. The second is taken after the app's clock is moved 6 hours ahead and the globe image recomposed and shown, so the night side should have moved about 90° west. This checks that a later recompose reaches the screen, not only the first. |
| `--display-time <UTC time>` | Starts in replay at that time, written in ISO form with a `Z` or an offset, for example `2026-11-11T20:00:00Z`. A time more than 7 days ago is moved to the start of the 7 days. With `--offline-samples`, the app's clock starts at that time instead (see below). |
| `--offline-samples <folder>` | Answers every data request from the sample files in the folder (`tests\Samples`) instead of the network. The event cache, zone outlines and settings go to a temporary folder (`%TEMP%\EarthWatch3D-offline-…`, deleted on exit), so your own cache and saved choices are not touched; the log still goes to the usual folder. With `--display-time`, the app's clock starts at that time, so the samples aren't treated as days old, and runs on from there. Sample data never looks live: the window title ends with "— SAMPLE DATA (offline)", and the time readout says **SAMPLE** (for example "SAMPLE 11 Nov 20:00 UTC") where it would say LIVE; the LIVE button reads NOW and is not lit. Folders left by offline runs that were killed are deleted at the next start once they are a day old. With `--snapshot`, the picture waits (at most 20 s) until every source has reported once, the zone outlines have loaded and any alert and cyclone areas are on the globe. |

The samples were captured around 19:15–20:30 UTC on 2026-11-11. They hold the outline of only one NWS zone (PZZ150,
off the Washington coast), so offline every alert that names zones is drawn in that one zone: enough to see that
zones load and draw, not where those alerts really were. The GDACS track and wind areas are Pena's only; the other
GDACS storms appear as glyphs without tracks. The temperature sample is one later map, valid 2026-12-15 19:00 UTC, so
`--layers temperature` needs `--display-time 2026-12-15T19:00:00Z`; at any other hour the card says there is no map. The
Climate record needs no time: `--climate-year 2025` shows that year from the four the samples hold.

For example:

```
dotnet run --project src/EarthWatch3D.App -c Release -- --face-sun --snapshot %TEMP%\earth.png
dotnet run --project src/EarthWatch3D.App -c Release -- --face-sun --snapshot %TEMP%\earth.png --snapshot-recompose
dotnet run --project src/EarthWatch3D.App -c Release -- --offline-samples tests\Samples --display-time 2026-11-11T20:00:00Z --look-at 10,-165 --snapshot %TEMP%\pena.png
```

The second command writes `earth-a.png` (the day side, facing the Sun) and `earth-b.png` (6 hours later: the
terminator runs down the middle of the view, with the night side on the right). The third shows Tropical Storm Pena in
the central Pacific with its tracks, cone and wind areas, from the samples.

For hands-on checks (the mouse, the time bar, the network), see [docs/manual-test.md](docs/manual-test.md).

Performance logging is compiled in only when you ask for it:

```
dotnet build src/EarthWatch3D.App -c Release "-p:DefineConstants=TRACE%3BRELEASE%3BPERF_LOG"
```

`%3B` is an escaped `;`. Setting `DefineConstants` replaces the SDK's own list, so the command repeats `TRACE` and
`RELEASE` (the .NET SDK has no `ExtraDefineConstants` property to add to the list instead).

That build appends load timings, memory use and the compose timings to `%TEMP%\EarthWatch3D-perf.log` (the compose
lines are written by GlobeCore's layer host, whose log the app names after itself at start-up). It accepts `--bench`,
which spins the globe once (360° over 5 s) and logs the frame rate. With `--offline-samples`, the bench
waits until the sample events are drawn, so it measures the globe with events on it. Rebuild normally afterwards. The
measured numbers are in [docs/perf.md](docs/perf.md).

## Credits

- **Imagery:** NASA Earth Observatory, *Blue Marble: Next Generation* with topography and bathymetry (R. Stöckli, July 2004).
- **Coastlines and borders:** [Natural Earth](https://www.naturalearthdata.com/) (public domain). The borders are
  Natural Earth 5.1.2 (2022-05-13) as shipped; once a day the app asks GitHub whether a newer Natural Earth release
  exists, and adopts it only after it passes its checks (the same rules must still apply, and
  test points such as Kyiv, Khartoum and Fiji must land in the right country); a rejected release changes nothing
  and turns the **Borders** status dot amber. Crimea and Sevastopol are shown as part of
  Ukraine, as on UN maps (UN General Assembly resolution 68/262); that rule is in `data\boundary-rules.json` and is
  applied to every edition. The Boundaries button's tooltip names the edition in use and the rule. Adopting a new
  release downloads about 6.2 MB (countries 3.08 MB, lines 0.76 MB, admin-1 2.33 MB), once per release, counted by
  the daily download limit; the daily check is a few KB. A rejected release is not downloaded again, and after a
  failed download the next try waits 6 hours.
- **Plate boundaries:** Peter Bird (2003), An updated digital model of plate boundaries, G³ 4(3):1027; GIS data by Hugo Ahlenius, Nordpil (ODC-By 1.0, https://opendatacommons.org/licenses/by/1-0/).
- **Globe:** GlobeCore, the shared globe library (the globe mesh, layers, camera, feeds and the Earth assets) that was
  taken out of this app (included as a git submodule).
- **Astronomy:** AstroCore, the shared astronomy library that grew out of the author's SolarSystem3D project
  (included as a git submodule).
- **3D:** [HelixToolkit.Wpf](https://github.com/helix-toolkit/helix-toolkit).
- **MVVM:** [CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet).
- **Earthquakes:** [U.S. Geological Survey](https://earthquake.usgs.gov/earthquakes/feed/) real-time GeoJSON feeds.
- **Tropical cyclones:** [NOAA National Hurricane Center](https://www.nhc.noaa.gov/) (current storms, forecast tracks
  and cones) and [GDACS](https://www.gdacs.org/), the Global Disaster Alert and Coordination System (European
  Commission and United Nations).
- **US weather alerts:** [NOAA National Weather Service](https://www.weather.gov/) API, alerts and forecast zones.
- **Air temperature:** NOAA/NCEP [Global Forecast System (GFS)](https://registry.opendata.aws/noaa-gfs-bdp-pds/), a
  weather model.
- **Yearly temperature difference:** NASA [GISTEMP](https://data.giss.nasa.gov/gistemp/) v4: GISTEMP Team, 2026: GISS
  Surface Temperature Analysis (GISTEMP), version 4. NASA Goddard Institute for Space Studies (the About window gives the
  date the saved data was accessed). Lenssen, N., et al., 2024: A GISTEMPv4 observational uncertainty ensemble. J. Geophys.
  Res. Atmos., 129(17), e2023JD040179, [doi:10.1029/2023JD040179](https://doi.org/10.1029/2023JD040179).
- **Volcanoes:** the [Weekly Volcanic Activity Report](https://volcano.si.edu/reports_weekly.cfm) of the Smithsonian
  Institution's Global Volcanism Program and the US Geological Survey, and the alert levels of the
  [USGS Volcano Hazards Program](https://www.usgs.gov/programs/VHP) (public domain). The app also bundles the Global
  Volcanism Program's list of volcanoes ([volcano.si.edu](https://volcano.si.edu/)), used for names and places. The
  Smithsonian's data is free for personal, educational and other non-commercial use with credit; commercial use needs the
  Smithsonian's written permission. The bundled volcano list is Smithsonian data under those terms and is not covered by
  this app's MIT license.
- **Severe storms:** [NASA EONET](https://eonet.gsfc.nasa.gov/), the Earth Observatory Natural Event Tracker.

The data sources, their URLs and how often they are read are listed in [docs/data-sources.md](docs/data-sources.md).
The events are shown for interest, not for safety decisions: follow your local weather service and authorities.

## Licence

EarthWatch3D's own code is under the MIT licence: see [LICENSE](LICENSE). The data and libraries credited above keep
their own terms (`THIRD-PARTY-NOTICES.txt`); in particular the bundled Smithsonian volcano list is not MIT-licensed (see Credits).
