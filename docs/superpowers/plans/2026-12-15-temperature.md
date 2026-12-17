# Temperature (Now and Climate) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** One Temperature layer with two views: hourly air temperature that follows the time bar (Now), and yearly difference from the 1951–1980 average since 1880 (Climate).

**Architecture:** Small readers in EarthWatch3D.Core turn NOAA GRIB2 and NASA NetCDF files into a `ScalarGrid`. One App image layer colors any grid straight into the globe image. A `TemperatureViewModel` drives the card, the year bar and what else is visible. GlobeCore gets one additive method for downloading part of a file.

**Tech Stack:** .NET 10 WPF, CommunityToolkit.Mvvm, GlobeCore, xUnit. No new packages.

**Spec:** `docs/superpowers/specs/2026-12-15-temperature-design.md` (approved 2026-12-15). It wins over this plan.

Stage 1 is Tasks 1–6 (Now) and can be released alone. Stage 2 is Tasks 7–10 (Climate).

## Global Constraints

- Local commits on the branches named here only. Never push, merge, tag or release; those need the owner's word.
- Release build: 0 warnings. Regular tests: `dotnet test --filter "Category!=Perf&Category!=Network"` (638 pass today).
- GlobeCore: additive only. If an existing member would have to change, stop and tell the owner.
- Never capture the screen. Visual checks use `--snapshot` with `--offline-samples`. At most one app launch per task that asks for one (antivirus).
- New text on screen uses US spelling and gives temperatures as °F first, then °C in parentheses.
- A difference converts by ×1.8 only; a temperature by ×1.8 + 32.
- Anything in a file that differs from the layout described here throws `FormatException`. Never guess.
- Nothing downloads while Temperature is off or the daily limit is reached. All bytes count toward the download meter.
- Now must say "NOAA GFS weather model, not thermometer readings". Climate must say "Difference from the 1951–1980 average".

## Review Focus

1. The pointer or a square at 180°, 0° and the poles: right value, no seam and no crash. (Tasks 2, 5)
2. Fast replay outrunning downloads: the card names the hour of the map on screen, never the clock's hour. (Tasks 4, 6)
3. Clicking empty globe while Temperature is on still clears the selected event. (Task 5)
4. January: "2027 so far (Jan)" from a file with one month of the new year. (Task 7)
5. Leaving Climate brings back exactly the layers and the replay time from before. (Task 9)

## Files

| File | Responsibility |
|---|---|
| `Core/Temperature/ScalarGrid.cs`, `ColorScale.cs`, `TemperatureText.cs` | A global grid, its colors, its wording |
| `Core/Temperature/Gfs/Grib2Temperature.cs`, `GfsFile.cs`, `TemperatureStore.cs`, `TemperatureFeed.cs` | Now: decode, choose the run, keep, download |
| `Core/Temperature/Climate/NetCdfClassic.cs`, `Gistemp.cs`, `ClimateStore.cs`, `ClimateFeed.cs` | Climate: read, yearly values, keep, download |
| `App/Layers/ScalarGridImageLayer.cs`, `TemperatureLayer.cs` | Draw the grid; hover reading |
| `App/ViewModels/TemperatureViewModel.cs`, `App/Views/TemperatureCard.xaml`, `YearBar.xaml`, `App/Controllers/TemperatureController.cs` | State, card, year bar, wiring |

`Core/` is `src/EarthWatch3D.Core/`, `App/` is `src/EarthWatch3D.App/`.

---

# Stage 1: Now

### Task 1: GlobeCore: download part of a file

**Files:** in `C:\repos\GlobeCore`, branch `feed-range`:
- Modify: `src/GlobeCore/Feeds/FeedHttp.cs`, and `SampleHttpHandler` (in `src/GlobeCore/Feeds`)
- Test: `tests/GlobeCore.Tests/FeedHttpTests.cs`

**Interfaces:**
- Produces: `Task<byte[]> FeedHttp.GetRangeAsync(Uri u, long from, long toInclusive, CancellationToken ct)`. `SampleHttpHandler` answers a request with a `Range` header with 206 and that slice.

- [ ] **Step 1: Write the failing tests** (use the file's `FuncHandler`):
  - `RangeAsksForAndReturnsThePart`: the request's Range header is `bytes=5-9`; a 206 with 5 bytes returns them and counts 5 bytes.
  - `RangeRefusesAFullAnswer`: a 200 throws `HttpRequestException` **without reading the body** (the body stream fails the test if read).
  - `RangeRefusesAShortPart`: a 206 with 4 of 5 bytes throws `HttpRequestException`.
  - `SampleHandlerServesRanges`: mapped text `0123456789`, range 2–4 → `234`.
- [ ] **Step 2: Run** them; expect build errors.
- [ ] **Step 3: Implement.** Reuse `SendRawAsync`, so timeouts, firewall pauses and 401/403 behave as for other requests. Check the status before reading.
- [ ] **Step 4: Run** all GlobeCore tests; expect PASS, and no change to any existing test.
- [ ] **Step 5: Commit** in GlobeCore: `Feeds: download part of a file (GetRangeAsync)`. In EarthWatch3D create branch `temperature`, point `external/GlobeCore` at that commit, run EarthWatch3D's tests, commit `Use GlobeCore with partial downloads`.

### Task 2: Grid, colors and wording

**Files:** Create the first three Core files above. Test: `ScalarGridTests.cs`, `ColorScaleTests.cs`, `TemperatureTextTests.cs`.

**Interfaces (produces):**
- `sealed class ScalarGrid(int width, int height, double firstLat, double latStep, double firstLon, double lonStep, float[] values)`: values in rows from `firstLat`; NaN is no data; longitude wraps. `double Nearest(double latDeg, double lonDeg)`, `double Smooth(double latDeg, double lonDeg)` (bilinear; if any neighbor is NaN, `Nearest`). Latitudes past the first or last row use that row.
- `sealed class ColorScale`: `uint Argb(double value)` (opaque; linear between stops, clamped at the ends; NaN → `0xFF787878`), `Min`, `Max`, `static ColorScale Now`, `static ColorScale Climate`.
- `static class TemperatureText`: `Reading(double c)`, `Difference(double c)`.

Stops (value °C → RGB), the ones in the approved pictures:

| Now | | Climate | |
|---|---|---|---|
| −40 | 120,60,160 | −4 | 5,48,97 |
| −25 | 60,60,180 | −2 | 67,147,195 |
| −10 | 50,130,215 | −0.5 | 209,229,240 |
| 0 | 170,220,240 | 0 | 250,250,250 |
| 10 | 90,185,120 | 0.5 | 253,219,199 |
| 20 | 245,225,100 | 2 | 214,96,77 |
| 30 | 240,130,40 | 4 | 103,0,31 |
| 40 | 190,25,30 | | |
| 50 | 90,0,40 | | |

- [ ] **Step 1: Write the failing tests:**
  - Grid 4×3 (lat 90, 0, −90; lon 0, 90, 180, 270): `Nearest` at lon −90 equals lon 270; at ±180 the same value; `Smooth(0, 315)` is the mean of columns 270 and 0; ±90 latitude does not throw; `Smooth` beside a NaN equals `Nearest`.
  - A grid starting at lat −89, lon −179 with steps of 2: (−90, −180) → first cell, (90, 179.9) → last cell.
  - Every stop returns its own color; 5 °C on Now is halfway between its neighbors; 60 equals 50; NaN is gray; `Climate.Argb(0)` is 250,250,250.
  - `Reading(5) == "41 °F (5 °C)"`, `Reading(-40) == "−40 °F (−40 °C)"`, `Reading(-0.2) == "32 °F (0 °C)"`.
  - `Difference(1.0) == "+1.8 °F (+1.0 °C)"`, `Difference(-0.5) == "−0.9 °F (−0.5 °C)"`, `Difference(0) == "0.0 °F (0.0 °C)"`.
- [ ] **Step 2: Run**; expect build errors.  **Step 3: Implement.**  **Step 4: Run**; expect PASS.
- [ ] **Step 5: Commit** `Temperature: grid, color scales and wording`.

### Task 3: Read NOAA's temperature record

**Files:**
- Create: `Core/Temperature/Gfs/Grib2Temperature.cs`, `tools/make-temperature-samples.py`, `tests/Samples/gfs_t2m.grib2` (about 0.88 MB), `tests/Samples/gfs_t2m.csv`
- Test: `Grib2TemperatureTests.cs`

**Interfaces (produces):** `sealed record TemperatureMap(DateTime ValidUtc, DateTime RunUtc, ScalarGrid Grid)` and `static TemperatureMap Grib2Temperature.Read(byte[] message)`.

- [ ] **Step 1: Samples.** The script downloads one `TMP:2 m above ground` record (run 2026-12-15 12Z, hour 7) and writes 200 evenly spaced points as `lat,lon,celsius` using `eccodes`. It also has a `--climate` mode for Task 7. Install `eccodes`, `numpy` and `netCDF4` into a scratch folder, not the repo. Commit the sample files.
- [ ] **Step 2: Write the failing tests:**
  - `MatchesEccodes`: every CSV point within 0.001 °C; minimum −52.0 and maximum 41.7 to one decimal; 1440 × 721.
  - `ReadsItsTimes`: run 2026-12-15 12:00, valid 19:00 UTC.
  - `RefusesOtherContent`: changing the parameter, level, grid template, data template, scan mode, missing-value octet or bitmap octet throws `FormatException`; so does a message cut short at 100 places spread over its length, with no other exception type.
- [ ] **Step 3: Run**; expect build errors.
- [ ] **Step 4: Implement.** Integers are big-endian; signed ones are sign-and-magnitude, not two's complement. Required: discipline 0, parameter 0/0, surface type 103 value 2, grid template 3.0 (1440 × 721, 90°N 0°E, 0.25°, scan mode 0), data template 5.3, missing-value octet 23 = 0, bitmap 255. Section 5 octets: reference value R 12–15 (float), binary scale E 16–17, decimal scale D 18–19, reference bits 20, number of groups 32–35, width reference 36, width bits 37, length reference 38–41, length increment 42, last group's length 43–46, length bits 47, order 48, extra octets 49. Then section 7:

```text
extra: order first values (unsigned), then the overall minimum (signed), each "extra octets" long
group references (N × reference bits)        then skip to the next whole byte
group widths     (N × width bits) + width reference     then skip to the next whole byte
group lengths    (N × length bits) × increment + length reference; last = last group's length; then next whole byte
values: for each group, length × width bits, groups back to back with NO byte alignment; add the group's reference
add the overall minimum to every value after the first "order" values; those take the extra values
order 2: x[n] += 2·x[n−1] − x[n−2]        order 1: x[n] += x[n−1]
kelvin = (R + x · 2^E) / 10^D;  celsius = kelvin − 273.15
```

- [ ] **Step 5: Run**; expect PASS.  **Step 6: Commit** `Temperature: read NOAA GFS 2 m temperature (GRIB2)`.

### Task 4: Choose, download and keep the hourly maps

**Files:** Create `GfsFile.cs`, `TemperatureStore.cs`, `TemperatureFeed.cs`; modify `Core/Storage/AppPaths.cs` (`TemperatureDir` = `cache\temperature`). Test: `GfsFileTests.cs`, `TemperatureStoreTests.cs`, `TemperatureFeedTests.cs`.

**Interfaces (produces):**
- `sealed record GfsFile(DateTime RunUtc, int LeadHours)` with `Uri Data`, `Uri Index`; `static IReadOnlyList<GfsFile> Candidates(DateTime hourUtc, DateTime nowUtc)`; `static (long From, long To) FindTemperature(string index)`; `static DateTime NearestHour(DateTime utc)`.
- `sealed class TemperatureStore(string dir, IClock clock, IAppLog log)`: `TemperatureMap? TryGet(DateTime hourUtc)`, `bool Has(DateTime hourUtc)`, `void Put(DateTime hourUtc, byte[] message)`, `void Prune()`. Keeps the 8 newest-used maps in memory. Thread-safe.
- `sealed class TemperatureFeed(FeedHttp http, TemperatureStore store, IClock clock, Func<bool> wanted, Func<bool> paused, Func<DateTime> displayTime, Func<int> hoursAhead, IAppLog log) : IFeed, IFeedStatusNote`: `Name` "Temperature", `Interval` 1 minute, `event EventHandler<DateTime>? MapReady`.

- [ ] **Step 1: Write the failing tests:**
  - Candidates for hour 19:00 at 19:20: `12Z f007`, `06Z f013` is left out (lead over 12 h). Runs younger than 3 hours are skipped. Hour 12:00 a day ago: `12Z f000`, `06Z f006`, `00Z f012`. Hour 00:00 crosses to the day before correctly.
  - URLs match spec §4 exactly, for example `.../gfs.20261215/12/atmos/gfs.t12z.pgrb2.0p25.f007` and the same plus `.idx`.
  - `FindTemperature` returns this record's offset and the next line's offset − 1, picks `TMP:2 m above ground` and not `APTMP`, and throws `FormatException` if it is missing or last.
  - `NearestHour`: 18:29:59 → 18:00, 18:30 → 19:00, 23:45 → 00:00 next day.
  - Store: put then get; survives a new instance; a damaged file returns null and is deleted; `Prune` deletes hours more than 7 days and 1 hour old; a file holding another hour is refused and deleted.
  - Feed: off → `Skipped` and no request; limit reached → `Paused`, also between two downloads; a stored hour makes no request; index 404 falls back to the next candidate; every candidate 404 → fails with a message naming the hour; a record whose valid time is not the wanted hour → `FormatException`; with 3 hours ahead it fetches hour, +1, +2, +3 but never an hour after now's nearest; a display time that moves during a run is followed in the same run; at most 12 downloads a run.
- [ ] **Step 2: Run**; expect build errors.  **Step 3: Implement** (write to a temporary name, then rename).  **Step 4: Run**; expect PASS.
- [ ] **Step 5: Commit** `Temperature: hourly maps from NOAA, kept for the 7-day replay`.

### Task 5: Draw it

**Files:** Create `App/Layers/ScalarGridImageLayer.cs`, `App/Layers/TemperatureLayer.cs`, `App/ViewModels/TemperatureViewModel.cs` (only `IsOn` for now); modify `LinesImageLayer.cs`, `SceneController.cs`, `MainViewModel.cs` (`Temperature`). Test: `TemperatureLayerTests.cs`, `LayerWiringTests.cs`. Docs: `docs/perf.md`.

**Interfaces (produces):**
- `sealed class ScalarGridImageLayer(ScalarGrid grid, ColorScale scale, bool smooth, int width, int height, int order) : IImageLayer`, pass `Surface`. Colors each row directly from the grid, so no full-size image is kept.
- `sealed class TemperatureLayer : ImageLayer, IPickable`, `Order` 15 (above clouds 10, below US alert areas 20): `void Show(ScalarGrid grid, ColorScale scale, bool smooth, Func<double, GeoPosition, string> hoverText)`, `void Clear()`.
- `LinesImageLayer.DarkLines` (bool). `MainViewModel.Temperature` with an observable `IsOn`.

- [ ] **Step 1: Speed first.** A `Category=Perf` test composes 4096 × 2048 with a 1440 × 721 smooth grid and with a 180 × 90 nearest grid. **Expected: under 150 ms each** on this PC. Record both in `docs/perf.md`. If slower, precompute column weights and a color table before going on; if still slower, stop and report.
- [ ] **Step 2: Write the failing tests:**
  - A drawn pixel equals `scale.Argb(grid value at that pixel's center)` at the equator, both poles and both edges of the image.
  - Every pixel is opaque, including gray ones.
  - Hover gives the text for the place under the mouse; off the globe gives null; **a click (`hover: false`) always gives null**; hidden or empty gives null; an event under the mouse still wins.
  - With Temperature on: clouds hidden, night strength 0, terminator off, lines dark; with it off, each returns to the user's setting. US alert areas are drawn over the temperature.
- [ ] **Step 3: Run**; expect failures.
- [ ] **Step 4: Implement.** `SceneController` reads one flag, `Temperature.IsOn`, in its `IlluminationAt` function and for clouds and lines. Dark coastlines and borders are RGB 40,40,40 at alpha 200; plates keep their colors. `Show` calls `InvalidateNow`.
- [ ] **Step 5: Run** everything; expect PASS.  **Step 6: Commit** `Temperature: draw a grid on the globe, with readings`.

### Task 6: Button, card and wiring

**Files:** Create `TemperatureCard.xaml(.cs)`, `TemperatureController.cs`; modify `TemperatureViewModel.cs`, `AppSettings.cs`, `LayersViewModel.cs`, `LayerStrip.xaml`, `MainViewModel.cs`, `MainWindow.xaml(.cs)`, `App.xaml.cs`, `LaunchOptions.cs`, `OfflineSamples.cs`, `AboutViewModel.cs`, `README.md`, `docs/data-sources.md`, `docs/manual-test.md`. Test: `TemperatureViewModelTests.cs`, and the existing tests for each changed file.

**Interfaces (produces):**
- `AppSettings.ShowTemperature` (default false); `LayersViewModel.ShowTemperature`; layer name `temperature` for `--layers` and snapshot scenes.
- `enum TemperatureView { Now, Climate }`; `TemperatureViewModel`: `IsOn`, `View` (starts as `Now` on every launch, never saved), `IsClimate` (`IsOn && View == Climate`), `Title`, `Detail`, `SourceText`, `Message`.

- [ ] **Step 1: Write the failing tests:**
  - On with a map: `Detail == "Air 2 m above ground, 15 Dec 19:00 UTC"`, `SourceText == "NOAA GFS weather model, not thermometer readings"`.
  - Clock at 23:00 with the 19:00 map still drawn: `Detail` still says 19:00.
  - While fetching with no map: `Message == "Loading temperatures…"`. After a failure: the old map is removed and `Message == "No temperature map for 19:00 UTC"`. Limit reached: `"Paused: daily download limit reached"`.
  - The switch is off by default, saved when changed, and not saved by `--layers temperature`.
  - The feed is told its hour again (`RunSoon`) when the nearest hour changes, not on every tick; `hoursAhead` is 3 while playing, otherwise 0.
  - Offline samples serve the 2026-12-15 19:00 map; other hours answer 404.
  - The legend's color at each labeled tick equals `ColorScale.Now.Argb`.
- [ ] **Step 2: Run**; expect failures.
- [ ] **Step 3: Implement.** The controller loads maps from the store off the UI thread and drops a result if the hour has changed. The card sits at the lower left above the time bar and joins `HoverBlockers`. The Climate side of the switch stays hidden until Task 9. Button tooltip: what it shows, the source, and "about 21 MB a day while on". Temperature joins the offline wait list only when its layer is on, like clouds. About credits: "Air temperature: NOAA/NCEP Global Forecast System (GFS)", `https://registry.opendata.aws/noaa-gfs-bdp-pds/`.
- [ ] **Step 4: Run** everything; expect PASS, 0 warnings.
- [ ] **Step 5: One launch:** snapshot with `--offline-samples tests\Samples --display-time 2026-12-15T19:00:00Z --layers temperature,coastlines --look-at 20,20`. Compare with the approved picture: same colors, dark coastlines, card readable.
- [ ] **Step 6: Commit** `Temperature: Now view, button and card`.

**Stage 1 ends here:** whole-branch review, then the owner tries it (live, replay at 3600×, readings).

---

# Stage 2: Climate

### Task 7: Read NASA's record and make yearly maps

**Files:** Create `NetCdfClassic.cs`, `Gistemp.cs`, `tests/Samples/gistemp_sample.nc.gz`, `gistemp_years.csv`, `gistemp_global.csv`. Test: `GistempTests.cs`.

**Interfaces (produces):**
- `sealed record ClimateYear(int Year, int Months, int LastMonth, bool IsPartial, ScalarGrid Map, double? GlobalMeanC)` with `string Label`.
- `static IReadOnlyList<ClimateYear> Gistemp.Read(byte[] file, string globalTableCsv)`.

- [ ] **Step 1: Samples** with the script's `--climate` mode: a NetCDF classic file holding the months of 1880, 1881, 2025 and January–November 2026 from the real file; 200 yearly values from `netCDF4` and the 9-month rule; NASA's real table.
- [ ] **Step 2: Write the failing tests:**
  - Yearly values match the CSV within 0.005 °C, with the same gray squares. Squares are 2°, first center (−89, −179).
  - Our 2025 map's area-weighted mean is 1.19 ± 0.01, and so is `GlobalMeanC`. 1880 has a full year of data over 82 ± 1% of the globe.
  - A square with 9 of 12 months has a value; with 8 it is gray. In a part year it needs at least three quarters of the months so far.
  - 2026: `Label == "2026 so far (Jan–Nov)"`, `GlobalMeanC` is the mean of the table's 11 months (1.31 ± 0.01). One month: `"2027 so far (Jan)"`. 2025: `Label == "2025"`.
  - Works for the file gzipped or already unpacked. A record (unlimited) time dimension, another scale factor, missing variables, a shape other than 90 × 180, or a cut file throw `FormatException`.
- [ ] **Step 3: Run**; expect build errors.
- [ ] **Step 4: Implement.** NetCDF classic versions 1 and 2, big-endian: read the header for names, types, shapes and offsets. `time` is days since 1800-01-01. `tempanomaly` is int16, `scale_factor` 0.01, fill 32767. In the table, `***` is missing and the full-year column is `J-D`.
- [ ] **Step 5: Run**; expect PASS.  **Step 6: Commit** `Climate: yearly maps from NASA GISTEMP`.

### Task 8: Download and keep the climate record

**Files:** Create `ClimateStore.cs`, `ClimateFeed.cs`; modify `AppPaths.cs` (`ClimateDir` = `cache\climate`). Test: `ClimateFeedTests.cs`.

**Interfaces (produces):**
- `sealed record ClimateRecord(IReadOnlyList<ClimateYear> Years, DateTime DownloadedUtc)`.
- `sealed class ClimateStore(string dir, IAppLog log)`: `ClimateRecord? Load()`, `void Save(ClimateRecord record, string? mapETag, string? tableETag)`, `ETags`, `DateTime? CheckedUtc`.
- `sealed class ClimateFeed(FeedHttp http, ClimateStore store, IClock clock, Func<bool> wanted, Func<bool> paused, IAppLog log) : IFeed, IFeedStatusNote`: `Name` "Climate", `Interval` 1 hour, `event EventHandler<ClimateRecord>? RecordReady`, `long DownloadedBytes`.

- [ ] **Step 1: Write the failing tests:**
  - Not wanted → `Skipped`, no request. Limit reached → `Paused`.
  - Nothing saved: downloads both files, saves yearly maps only (no raw file left), raises `RecordReady`.
  - Checked under 24 hours ago → no request. Over: both ETags sent; two 304 answers only update the check time; either changed → both are read again and every year replaced.
  - A failed or damaged download keeps the old record. A damaged saved file is deleted and fetched again.
  - Save then load gives identical values, gray squares and labels.
- [ ] **Step 2: Run**; expect build errors.
- [ ] **Step 3: Implement.** The feed gets its own `FeedHttp`: 10-minute timeout, 100 MB cap, its `BytesReceived` also feeding the app's meter and the progress shown ("12 of 26 MB"). Read and average on the pool.
- [ ] **Step 4: Run**; expect PASS.  **Step 5: Commit** `Climate: download monthly, keep the yearly maps`.

### Task 9: Climate view, year bar and graph

**Files:** Create `App/Views/YearBar.xaml(.cs)`; modify `TemperatureViewModel.cs`, `TemperatureCard.xaml`, `TemperatureController.cs`, `SceneController.cs`, `MainWindow.xaml(.cs)`, `App.xaml.cs`. Test: `TemperatureViewModelTests.cs`, `LayerWiringTests.cs`.

**Interfaces (produces):** on `TemperatureViewModel`: `SelectedYear`, `FirstYear`, `LastYear`, `IsPlayingYears`, `PlayYearsCommand`, `StepYearCommand(int)`, `YearLabel`, `GlobalMeanText`, `Advance(TimeSpan)`, `GraphPoints`.

- [ ] **Step 1: Write the failing tests:**
  - First opening selects the last **complete** year (2025); later openings in the same run keep the year.
  - Play moves 4 years a second and stops on the last year; Play from the last year starts at 1880; moving the slider stops Play.
  - `YearLabel`, `GlobalMeanText == "+2.1 °F (+1.2 °C) vs. 1951–1980 average"` for 2025; hover text `"+2.3 °F (+1.3 °C) vs. 1951–1980 · 2025 · 52.0°N 3.0°W"`; gray gives `"No data · 1880 · …"`.
  - Graph: one point a year from NASA's table, the part year hollow, a marker on the selected year.
  - Entering Climate hides events, labels, lightning, alert areas, Sun and Moon and their card, clears the selection, pauses a playing replay, and stops lightning downloads; leaving (to Now, or by switching off) restores each from its own setting and leaves the display time alone. No saved setting changes either way.
  - Lines and plates keep their own buttons in both views.
- [ ] **Step 2: Run**; expect failures.
- [ ] **Step 3: Implement.** The year bar replaces the time bar and shows the same status dots and download text. The status dots keep working in both. The card's Now | Climate switch becomes visible. Card text: `SourceText == "NASA GISTEMP v4. Color spreads up to 1,200 km from each station."`, title line "Difference from the 1951–1980 average". Failures follow spec §5: saved maps keep showing with their download date; with none saved, a message and **Try again** (`RunSoon`).
- [ ] **Step 4: Run** everything; expect PASS.  **Step 5: Commit** `Climate: play the years since 1880`.

### Task 10: Finish Climate

**Files:** modify `LaunchOptions.cs` (`--climate-year <year>`), `OfflineSamples.cs`, `AboutViewModel.cs`, `THIRD-PARTY-NOTICES.txt`, `README.md`, `docs/data-sources.md`, `docs/manual-test.md`, `docs/perf.md`. Test: their existing test files; `TemperatureLiveTests.cs` (`Category=Network`).

- [ ] **Step 1: Write the failing tests:** `--climate-year 1880` turns Temperature on in Climate for this run only, and a bad year is reported like other bad options; offline samples serve both NASA files; About names GISTEMP Team 2026 with the date of the saved download, and Lenssen et al. 2024, doi:10.1029/2023JD040179.
- [ ] **Step 2: Implement**, then run everything; expect PASS, 0 warnings.
- [ ] **Step 3: Live check** (no app launch): run `TemperatureLiveTests` once. It gets the current hour from NOAA and NASA's record, and checks that temperatures lie between −95 and 60 °C and that our last complete year's mean is within 0.02 °C of NASA's table.
- [ ] **Step 4: One launch:** snapshot of 2025 in Climate with offline samples. Compare with the approved picture.
- [ ] **Step 5: Measure** a year change in a `Category=Perf` test (take the map, color it, compose the globe; no launch). **Expected: under 250 ms.** Record it in `docs/perf.md`.
- [ ] **Step 6: Commit** `Climate: samples, credits, documents and checks`.

**Stage 2 ends here:** whole-branch review, then the owner plays 1880 to today. Pull requests (GlobeCore first, then EarthWatch3D) and a release wait for the owner's word.
