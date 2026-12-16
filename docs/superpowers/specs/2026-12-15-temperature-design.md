# Temperature on the globe: Now and Climate

Date: 2026-12-15. Status: approved by the owner on 2026-12-15; built (Stage 1 and Stage 2), not yet released.

## 1. What and why

The owner asked: "I'd like to observe current conditions as well as climate change." EarthWatch3D gets one
**Temperature** layer with two views:

- **Now:** air temperature around the world for the time shown on the time bar.
- **Climate:** how each year since 1880 differed from the 1951–1980 average, played year by year.

Both were drawn from real data on 2026-12-15 to test the sources and the colors:

![Now](images/2026-12-15-temperature-now.png)

![Climate](images/2026-12-15-temperature-climate.png)

These are test drawings, not app screenshots.

**Success:** you can tell at a glance where it is hot and cold right now, read the temperature at any point, and watch the
planet warm from 1880 to today, without ever mistaking one for the other.

**Failure, even if it works:** forecast or model values passed off as measurements, a hot day that looks like climate
change, or colors that don't match their legend.

## 2. Decisions

**Owner's:** show current conditions and climate change; for climate, "Warming since 1880" instead of "Today vs. normal".

**Proposed with the owner's pick** (one button, two views, separate color scales, Now first then Climate): §3 to §5.

**R. Claude's calls**, for the owner to check, are marked **(call)** where they appear.

## 3. The button and the card

- The layer strip gets a **Temperature** button, off by default because it downloads data. Its state is saved.
- While it is on, a **Temperature card** stays on screen with: the **Now | Climate** switch, the color legend, the time or
  year shown, and the source. Everything needed to read the map is visible without hovering. **(call)**

```
 ┌ Temperature ──────────  [ Now | Climate ] ┐
 │ -40 ▇▇▇▇▇▇▇▇▇▇▇▇▇▇▇▇▇▇▇▇▇▇▇▇▇▇▇▇▇▇ 122 °F   │
 │ -40          0          25         50 °C   │
 │ Air 2 m above ground, 15 Dec 19:00 UTC     │
 │ NOAA GFS weather model, not thermometers   │
 └────────────────────────────────────────────┘
```

- Legends and readings give **both °F and °C**, so no new setting is needed. **(call)**
- Temperature colors are solid, so they match the legend exactly. Land shapes come from the Boundaries layer, drawn in a
  dark line while Temperature is on, because the usual pale lines vanish on light colors. **(call)**
- Clouds are not drawn while Temperature is on; the Clouds button keeps its setting. White clouds would look like a
  temperature. **(call)**
- Temperature is not darkened by the night shading, so its colors mean the same day and night.
- The app always opens in Now, never in Climate, because Climate hides the live events (§5). **(call)**

## 4. Now

### What you see

- Quakes, storms, alerts and lightning stay on top.
- Pointing at the globe shows the reading, for example `41 °F (5 °C) · 45.0°N 93.3°W`. An event under the pointer still
  wins and shows its own tooltip.
- The map follows the time bar: the nearest whole hour, live or in the 7-day replay.
- During fast replay the map can fall behind the clock. The card always names the hour **of the map being shown**. The
  last map stays up until the next is ready.

### Data

- NOAA GFS 0.25° weather model (about 28 km), variable `TMP:2 m above ground`. Public archive, no key:
  `https://noaa-gfs-bdp-pds.s3.amazonaws.com/gfs.YYYYMMDD/HH/atmos/gfs.tHHz.pgrb2.0p25.fFFF`, with a text index at
  `.idx` (40 KB) giving each record's position.
- Runs start at 00, 06, 12 and 18 UTC. In the runs checked, the hour-6 file was posted 3 h 33 min to 3 h 50 min after the
  run started. So "now" is always a short forecast, usually 4 to 10 hours ahead.
- Read the index, then download only the temperature record: about 0.88 MB an hour, about 22 MB a day while on and live (with the indexes).
- For each hour, use the newest posted run that started at or before it. If the only one available is more than 12 hours
  old, show no map and say so. A map already saved for an hour is kept, even if a newer run comes out later. **(call)**
- Keep maps on disk for the 7-day window (about 150 MB when full) and delete older ones. While playing, fetch the next few
  hours ahead. **(call)**
- Nothing is downloaded while the layer is off, the view is Climate, or the daily download limit is reached.

### Format (verified)

GRIB2, grid template 3.0, 1440 × 721 points, starting at 90°N 0°E and running east, then south. Values use data template
5.3 (complex packing with second-order spatial differencing). A decoder written from the specification matched ECMWF's
`eccodes` library to within 1e-13 °C on a real file. The app gets its own small decoder for this one layout; anything else
is reported as a changed format, never guessed at.

### Colors

Scale from −40 to 50 °C (−40 to 122 °F): violet, blue, pale blue at freezing, green, yellow, orange, red, dark red.
Values beyond the ends take the end color; the reading still gives the true value.

## 5. Climate

### What you see

- Each place is colored by its difference from its own 1951–1980 average. **White is the average, blue is cooler and red
  is warmer. Gray is no data.**
- The time bar is replaced by a **year bar**: a slider from 1880 to this year, step buttons, and **Play** at 4 years a
  second (about 37 seconds in all). Play from the last year starts again at 1880.
- The card shows the year in large type, the global average for that year, and a **small graph** of the global average
  since 1880 with a marker that moves with the year.
- Pointing gives, for example, `+2.3 °F (+1.3 °C) vs. 1951–1980 · 2025 · 52.0°N 3.0°W`.
- Live events, lightning, storm labels and the Sun and Moon are hidden: today's earthquakes don't belong on a map of 1950.
  Their buttons keep their settings, and everything comes back with Now or when Temperature is switched off. **(call)**
- While Climate is open, lightning stops downloading (about 80 MB an hour); the other live feeds carry on. **(call)**
- The time bar comes back as you left it: still live, or paused at the same replay time.
- The 2° squares (about 220 km) are drawn as squares, not smoothed, so the map doesn't promise detail it lacks. **(call)**

**Added on 2026-12-15 after the Stage 2 review:**

- Play pressed at the last complete year (where Climate opens) or later starts at 1880; at any earlier year it goes on from
  there.
- The map shows air temperature over land and sea ice, and the temperature of the water's surface over open sea. The card
  says so: "Air over land and sea ice, surface water over open sea. NASA may revise recent months."
- The graph's right end is labeled "2026 so far" while the last year is a part year, with the hollow ring that marks it.
- For a year with fewer than 6 months the card adds, for example, "Only 1 month so far: single months swing more than whole
  years."

### Data

- NASA GISTEMP v4, the land and ocean file:
  `https://data.giss.nasa.gov/pub/gistemp/gistemp1200_GHCNv4_ERSSTv5.nc.gz`. 26 MB, 57 MB unpacked.
- Global averages for the graph come from NASA's own table, not from our map:
  `https://data.giss.nasa.gov/gistemp/tabledata_v4/GLB.Ts+dSST.csv` (13 KB).
- Download the map file the first time Climate is opened, with progress and its size on screen. After that, opening
  Climate checks at most once a day whether NASA has a newer file (both have ETags) and downloads only if so. **(call)**
- Keep only the yearly maps we compute from it, not the raw file. NASA recalculates the whole record each month, so a new
  file replaces every year.
- If a check or download fails, keep showing the saved maps and say when they date from. With nothing saved yet, the card
  says the download failed and offers **Try again**.
- **Added on 2026-12-15 after the Stage 2 review:** a map file that can't be used (unreadable or incomplete) is remembered by
  its ETag, also after a restart, and not downloaded again; without an ETag, at most once a day. The table is read before the
  map is asked for. With saved maps the card says "Showing NASA's record from 9 Dec 2026. NASA's newer file couldn't be used;
  the app will look for another."; without, "NASA's file couldn't be read. The app will look for another." When the daily
  limit puts a check off: "Not checked today: daily download limit reached." The dates on the card are local.
- **Added on 2026-12-15 after the Stage 2 review:** a map download that has begun is finished and kept, also when Climate is
  left or Temperature is switched off.

### Format (verified)

NetCDF classic (`CDF\x01`), which the app's PureHDF library can't read, so it needs a small reader of its own.
`tempanomaly` is int16 (time 1763, lat 90, lon 180), scale 0.01 K, fill 32767, with latitudes from −89 to 89 and longitudes
from −179 to 179 (cell centers). Months run from January 1880 to November 2026.

### Yearly values

- A square's yearly value is the mean of its months, and needs at least 9 of the 12; otherwise it is gray. **(call)**
- The current year is the mean of the months so far, needs at least three quarters of them, and is always labeled, for
  example **"2026 so far (Jan–Nov)"**. On the graph it is a hollow dot.
- Checked: our 2025 map averages +1.19 °C over the globe, the same as NASA's table.

### Colors

Scale from −4 to +4 °C (−7.2 to +7.2 °F), blue to white to red, with the same amount of color on each side. 98% of squares
in 2025 were between 0.0 and +4.3 °C. Values beyond the ends take the end color.

**A difference converts by ×1.8 only.** +1.0 °C is +1.8 °F, not +33.8 °F. Tests must pin this.

## 6. What the app must say

- **Now:** "NOAA GFS weather model, not thermometer readings." The model starts from observations, but the values shown are
  calculated.
- **Climate:** "Difference from the 1951–1980 average." NASA spreads each station's reading up to 1,200 km, so color does
  not mean there was a thermometer there. 82% of the globe has a full year of data in 1880, 94% in 1950, and 99% in each later
  year checked (1960, 1980, 2000 and 2025).
- Recent months can be revised by NASA, as late reports and corrections come in.
- **Added on 2026-12-15 after the Stage 2 review:** the map shows surface air temperature over land and sea ice, and
  sea-surface water temperature over open sea. The differences of the two behave alike, which is why NASA joins them
  (https://data.giss.nasa.gov/gistemp/faq/).
- **About** credits NOAA/NCEP GFS and NASA as NASA asks: GISTEMP Team, 2026, with the date of access, and Lenssen et al.,
  2024, doi:10.1029/2023JD040179.
- No text in the app explains causes or predicts the future.

## 7. Approaches considered

| Approach | For | Against |
|---|---|---|
| **Read the data, draw it ourselves (picked)** | Real numbers under the pointer; hourly; back to 1880; our own honest scales | Two small file readers to write |
| Show ready-made NASA map images, as Clouds does | Least work | No hourly air temperature, climate maps only since 1980, fixed colors, no readings |
| Climate as "Today vs. normal" | Answers "is this unusual for today?" | The model and the "normal" come from different sources, and their mismatch can look like climate change |

The owner was offered "Warming since 1880" and "Today vs. normal" and picked the first. Drawing the data ourselves was part
of that proposal.

## 8. Order of work

1. **Now.** Useful and releasable alone.
2. **Climate.**

## 9. Effect on the shared libraries

- **AstroCore:** none.
- **GlobeCore:** one addition. `FeedHttp` can't yet ask for part of a file, which Now needs (the full file is over 500 MB).
  It gets one new method; nothing existing changes, so EarthRelief3D is unaffected. It must refuse a full-file answer
  instead of downloading it.
- The climate file can take longer than `FeedHttp`'s 30-second limit. A second client with a longer limit solves that in
  EarthWatch3D. Its bytes must count toward the download meter and the daily limit.

## 10. Failures

- Each source gets a status dot, like the other feeds: gray when not in use, blue when paused, red with the reason on
  failure.
- Switching years, hours or views never freezes the globe. Target: a new year or hour is on screen within 250 ms of its data
  being in memory.
- A damaged or half-downloaded file is deleted and fetched again, never drawn.

## 11. Tests and checks

- **Decoders:** against values from `eccodes` and `netCDF4` for small real samples kept in `tests/Samples`.
- **Positions:** known places land on the right square, including at 180°, 0° and both poles.
- **Colors:** every legend tick's color equals the color drawn for that value.
- **Numbers:** °F conversions for temperatures and for differences; the 9-month rule; the part-year label; our global average
  against NASA's table.
- **Choosing the run:** just before and after a run is posted, a late run, a missing hour, midnight.
- **Offline samples and snapshots** for both views. No screen capture, and few launches (antivirus).
- **Owner's check:** watch Now live and in replay, then play 1880 to today.

## 12. Not included

Forecasts beyond the present hour, future climate projections, "Today vs. normal", month-by-month climate maps, sea surface
temperature as its own layer, wind, rain, and a °F/°C setting.

## 13. Left to the builder

Card and year bar styling, exact placement, the button's icon, class layout, cache file formats, and how the dark boundary
lines are made.

## 14. Decisions made while building

Made by R. Claude on 2026-12-15 so the work could continue, for the owner to check. Each can be changed.

| # | Decision | Cost if wrong |
|---|---|---|
| R-1 | Every step committed on local branches (`temperature`; GlobeCore `feed-range`); nothing pushed | Branches to delete |
| R-2 | The app, not the feed, creates the second download client with the long time limit | A few lines move |
| R-3 | Clouds, dark lines and night shading follow the Temperature button, even before a map has arrived | A plain bright globe while the first map loads |
| R-4 | Built in place, without a separate copy of the repository | None |
| R-5 | Only the hour shown decides whether a download run failed; an hour fetched ahead may fail quietly (logged) | One condition |
| R-6 | Saved hourly maps are read from disk one at a time | A few milliseconds |
| R-7 | The card sits at the lower left, right of the layer strip | One margin |
| R-8 | Turning Temperature on fetches at once | One call |
| R-9 | In fast replay a late map is shown if it is nearer the wanted hour than the one on the globe; the card names its hour | One condition |
| R-10 | Storm and quake labels get a dark plate while Temperature is on | A style change |
| R-11 | Up to 200 hourly maps in one run, so a week's replay isn't interrupted | One number |
| R-12 | While playing, the next 10 seconds of replay are fetched ahead (10 hours at 3600×) | Up to 9 MB not watched |
| R-13, R-15, R-22, R-26, R-28 | Small review findings were fixed at once instead of being left for later; the graph stays in °F only | Larger changes to review |
| R-14 | Stage 1 and Stage 2 each got their own full review | One extra review |
| R-16 | A missing map says "Still trying." | One sentence |
| R-17 | US alert areas still tint the colors and answer the pointer first: **for the owner to decide** | A small change |
| R-18, R-23 | Climate was started before the owner had answered about Now | Small rework of the card |
| R-19 | A path with a user name was removed from an unpublished commit by rewriting that commit | A changed commit id |
| R-20 | If NASA's table lacks a month the maps have, no global average is shown for that year | A missing number for a few days |
| R-21 | Only a change of NASA's map file causes the 26 MB download; a change of the small table updates just the averages | One branch |
| R-24 | The Climate dot is green while Climate is open and NASA was asked within a day | One value |
| R-25 | The Now and Climate buttons move when the view changes, because the cards differ in height: **for the owner to decide** | A layout change |
| R-27 | "NASA may revise recent months" is on the card; the coverage percentages are in the README | One line |

**Known and left:** the Sun and Moon arrows are faint on bright colors (**for the owner to decide**); below a window of
about 1010 × 625 the Climate card can be cut off; if NASA's small table is unreadable and nothing is saved, the next try
is an hour later or on reopening Climate; a connection that dies silently can show "Downloading" for up to an hour; the
Climate dot's tooltip gives its date in UTC; after a refused NASA file the averages stay from the saved edition too.
