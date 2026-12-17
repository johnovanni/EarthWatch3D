# Volcanoes Layer Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A Volcanoes layer showing this week's erupting volcanoes (Smithsonian/USGS weekly report) and the official USGS
alert levels of US volcanoes, with the report's age always said in words.

**Architecture:** Core gets a `Volcanoes` folder: two readers, a bundled volcano list, and a `VolcanoStore` that keeps
reports and USGS alert snapshots (its own cache file, not the event cache) and answers "what is shown at this display
time". Two feeds fill the store. The app draws the markers on the overlay canvas (fixed screen size, crisp rings), reuses
the selection/details panel through a new `EarthEvent` record, and adds a small card.

**Tech Stack:** .NET 10, WPF, CommunityToolkit.Mvvm, xUnit; GlobeCore feeds (`IFeed`, `FeedHttp`, `FeedScheduler`) and
overlay layers (`OverlayLayer`, `IPickable`, `LabelOverlay`).

**Spec:** `docs/superpowers/specs/2026-12-17-volcanoes-design.md`

## Global Constraints

- App wording in US spelling; text from the Smithsonian or USGS is shown **as sent** (no respelling; the feed's own "?"
  for a lost apostrophe is kept).
- The weekly report is ISO-8859-1 (declared in its XML header).
- USGS wording is "notice sent", never "since".
- Off by default (`AppSettings.ShowVolcanoes = false`).
- GlobeCore and AstroCore: no changes expected; any needed change must be additive, otherwise stop and ask the owner.
- Nothing committed may contain a path on the owner's PC, a user name or an e-mail address (the sample's two editor
  e-mail lines were removed for this reason).
- Visual checks only through the app's own `--snapshot-scenes`; never PowerShell screen capture.
- Regular test run: `dotnet test -c Release --filter "Category!=Perf&Category!=Network"` from the repo root; Release
  build must have 0 warnings.
- Commits only as each task's last step says; never push.

## Review Focus

1. A report whose dates cross a month or a year ("29 December 2026-4 January 2027") must read correctly (Task 1 test).
2. A fetch with zero items, or an HTML error page, must not replace the saved report with an empty one (Task 3 test).
3. The same volcano number twice (in the report, or in both sources) must give one marker (Task 3 test).
4. A damaged `volcanoes.json` must start empty with a warning, not crash (Task 3 test).
5. `[]` from USGS ("none above normal") must differ from "never checked" and from "check failing" on the card (Task 3 and 6 tests).

---

### Task 1: Weekly report reader

**Files:**
- Create: `src/EarthWatch3D.Core/Volcanoes/WeeklyReport.cs`, `src/EarthWatch3D.Core/Volcanoes/WeeklyReportReader.cs`
- Test: `tests/EarthWatch3D.Tests/WeeklyReportReaderTests.cs` (sample `tests/Samples/gvp_weekly_rss.xml`, already in place)

**Interfaces:**
- Produces:
  - `public enum EruptionKind { New, Continuing }`
  - `public sealed record WeeklyItem(int Vnum, string Name, string Country, EruptionKind Kind, string Title, string Summary, GeoPosition? Position)`
  - `public sealed record WeeklyReport(DateOnly From, DateOnly To, DateTime PublishedUtc, IReadOnlyList<WeeklyItem> Items)`
  - `public static class WeeklyReportReader { public static WeeklyReport? Read(Stream s, IAppLog log); public static (DateOnly From, DateOnly To)? ParseRange(string text); }`
    (null when no item could be read)

- [ ] **Step 1: Write the failing tests**
  - `TheSampleHas23VolcanoesFromOneWeek`: `From == new DateOnly(2026,11,26)`, `To == new DateOnly(2026,12,2)`,
    `PublishedUtc == new DateTime(2026,12,2,8,8,7,DateTimeKind.Utc)`, `Items.Count == 23`.
  - `AnItemHasItsNameCountryKindNumberAndPlace`: the Aira item: `Name == "Aira"`, `Country == "Japan"`,
    `Kind == Continuing`, `Vnum == 282080`, `Position` ≈ (31.5772, 130.6589); the Pelorus Reef item: `Kind == New`, `Vnum == 243018`.
  - `TheSummaryIsPlainTextAsSent`: Aira's summary contains `"Aira Caldera?s Sakurajima volcano"`, contains no `<` or
    `&lt;`, has its two paragraphs separated by `"\n\n"`, and ends with `"Source: Japan Meteorological Agency (JMA)"`.
  - `AccentsAreRead` : an item whose summary contains `"Nevados de Chillán"`.
  - `ParseRange` theory: `"26 November-2 December 2026"` → (2026-11-26, 2026-12-02); `"3-9 December 2026"` →
    (2026-12-03, 2026-12-09); `"29 December 2026-4 January 2027"` → (2026-12-29, 2027-01-04); `"next week"` → null.
  - `AnUnreadableItemIsSkippedAndLogged`: the sample with one item's `<title>` replaced by `"Something else"` gives 22
    items and one warning in `RecordingLog`.
  - `ItemsFromAnotherWeekAreLeftOut`: one item's title range changed to `"19-25 November 2026"`: 22 items, a warning.
- [ ] **Step 2: Run them to see them fail** (`--filter FullyQualifiedName~WeeklyReportReaderTests`: compile errors).
- [ ] **Step 3: Implement.** `XmlReader` honors the ISO-8859-1 declaration (do not read the bytes as UTF-8). Title
  pattern `^(?<name>.+) \((?<country>[^)]+)\) - Report for (?<range>.+?) - (?<kind>New|Continuing) Eruptive Activity$`.
  Vnum from the guid's `#vn_(\d+)`. `georss:point` is `lat lon`. The week is the range most items share. HTML: decode
  entities, `</p>` → paragraph break, drop other tags, trim.
- [ ] **Step 4: Run the tests; they pass.**
- [ ] **Step 5: Commit** `Volcanoes: read the Smithsonian/USGS weekly report`.

### Task 2: USGS alerts and the bundled volcano list

**Files:**
- Create: `src/EarthWatch3D.Core/Volcanoes/UsgsVolcanoReader.cs`, `src/EarthWatch3D.Core/Volcanoes/VolcanoList.cs`,
  `src/EarthWatch3D.Core/Volcanoes/holocene-volcanoes.csv` (embedded resource), `tools/make-volcano-list.py`
- Modify: `src/EarthWatch3D.Core/EarthWatch3D.Core.csproj` (embed the CSV)
- Test: `tests/EarthWatch3D.Tests/UsgsVolcanoReaderTests.cs`, `tests/EarthWatch3D.Tests/VolcanoListTests.cs`
  (sample `tests/Samples/usgs_volcano_elevated.json`, already in place)

**Interfaces:**
- Produces:
  - `public sealed record UsgsAlert(int Vnum, string Name, string AlertLevel, string ColorCode, DateTime NoticeSentUtc, Uri? NoticeUrl)`
  - `public static class UsgsVolcanoReader { public static IReadOnlyList<UsgsAlert> Read(Stream s, IAppLog log); }`
    (throws `FormatException` when the JSON is not an array: a changed format is a failed check)
  - `public sealed record KnownVolcano(int Vnum, string Name, string Country, GeoPosition Position)`
  - `public sealed class VolcanoList { public static VolcanoList Bundled { get; } public KnownVolcano? Find(int vnum); public int Count { get; } public string Citation { get; } }`

- [ ] **Step 1: Make the list.** `tools/make-volcano-list.py --version 5.4.1 --released 2026-11-15` (check both on
  volcano.si.edu first and use what it says) fetches
  `https://webservices.volcano.si.edu/geoserver/GVP-VOTW/ows?service=WFS&version=1.0.0&request=GetFeature&typeName=GVP-VOTW:Smithsonian_VOTW_Holocene_Volcanoes&outputFormat=application/json`
  and writes `vnum,name,country,lat,lon` rows, sorted by vnum, after three header lines starting `# `:
  the citation `Global Volcanism Program, 2026. Volcanoes of the World (v. 5.4.1; 15 Nov 2026). Distributed by Smithsonian Institution, compiled by Venzke, E. https://doi.org/10.5479/si.GVP.VOTW5-2026.5.4`,
  `Downloaded <yyyy-MM-dd>`, and `Smithsonian data under its terms of use (non-commercial); not covered by the app's MIT license`.
  Names with commas are quoted. 1,209 rows on 2026-12-17.
- [ ] **Step 2: Write the failing tests**
  - `TheSampleHasThreeAlerts`: Great Sitkin `(311120, "WATCH", "ORANGE", 2026-12-11 20:56:26 UTC)`, Kilauea
    `ADVISORY/YELLOW`, Ahyi Seamount `ADVISORY/YELLOW`; `NoticeUrl` set.
  - `AnEmptyArrayIsNoAlerts`: `"[]"` → empty list. `NotAnArrayIsAFormatError`: `"{}"` and `"<html>"` throw `FormatException`.
  - `AnAlertWithoutAVolcanoNumberIsSkippedAndLogged`.
  - `TheBundledListHasTheVolcanoes`: `Count >= 1200`; `Find(311120)` is Great Sitkin, United States, (52.076, −176.13);
    `Find(1)` is null; `Citation` starts with `"Global Volcanism Program, "`.
- [ ] **Step 3: Run them to see them fail.**
- [ ] **Step 4: Implement** (`sent_utc` is `yyyy-MM-dd HH:mm:ss` in UTC; `vnum` is a string in the JSON).
- [ ] **Step 5: Run the tests; they pass.**
- [ ] **Step 6: Commit** `Volcanoes: USGS alerts and the Smithsonian volcano list`.

### Task 3: The store: what is shown at a display time

**Files:**
- Create: `src/EarthWatch3D.Core/Volcanoes/VolcanoStore.cs`, `src/EarthWatch3D.Core/Volcanoes/VolcanoView.cs`
- Modify: `src/EarthWatch3D.Core/Events/EarthEvents.cs` (add `Volcano` at the **end** of `EventSource`; add `VolcanoMarker`),
  `src/EarthWatch3D.Core/Storage/AppPaths.cs` (`VolcanoesFile => Path.Combine(CacheDir, "volcanoes.json")`)
- Test: `tests/EarthWatch3D.Tests/VolcanoStoreTests.cs`

**Interfaces:**
- Consumes: Task 1 and 2 records; `IClock`, `IAppLog`, `AtomicFile`.
- Produces:
  - `public sealed record VolcanoMarker(string Id, DateTime TimeUtc, GeoPosition Location, string Title, Uri? Link, int Vnum, string Country, WeeklyItem? Report, WeeklyReport? Week, UsgsAlert? Alert) : EarthEvent(EventSource.Volcano, Id, TimeUtc, Location, Title, Link)`
    (`Id = "vn" + vnum`, `Title` = name as in `NamesFollowTheSources`, `Link = https://volcano.si.edu/volcano.cfm?vn=<vnum>`, `TimeUtc` = the week's
    `PublishedUtc` or the alert's `NoticeSentUtc`)
  - `public enum AlertsState { NotYetChecked, NoneSavedBefore, Current, Stale, Unknown }`
  - `public sealed record VolcanoView(IReadOnlyList<VolcanoMarker> Markers, WeeklyReport? Week, bool NoReportBefore, bool ReportCheckFailing, DateTime? ReportCheckedUtc, IReadOnlyList<UsgsAlert> Alerts, AlertsState AlertsState, DateTime? AlertsCheckedUtc)`
  - `public sealed class VolcanoStore(IClock clock, VolcanoList list, string? file, IAppLog log)` with
    `void Load()`, `void AddReport(WeeklyReport r)`, `void AddAlerts(IReadOnlyList<UsgsAlert> alerts)` (a successful
    check, at `clock.UtcNow`), `void ReportCheckFailed()`, `void AlertsCheckFailed()`, `VolcanoView At(DateTime displayUtc, bool live)`,
    `event EventHandler? Changed` (raised on the writing thread). Thread-safe like `EventStore`.
  - `public static readonly TimeSpan AlertsStaleAfter = TimeSpan.FromHours(24)`; report retention 56 days; alert
    snapshot retention 8 days (keeping the newest snapshot older than the cutoff as the baseline).

- [ ] **Step 1: Write the failing tests** (use `TestClock`, `RecordingLog`, the two samples):
  - `LiveShowsTheNewestReportAndTheAlerts`: the 23 report markers (Great Sitkin and Kilauea carry their alerts) + Ahyi
    Seamount (vnum 284141) as the one alert-only marker = **24 markers**; `AlertsState == Current`.
  - `NamesFollowTheSources`: a marker's `Title` is the report's name, else the USGS name, else the list's
    (Ahyi's is `"Ahyi Seamount"`, the list says `"Ahyi"`); its `Country` comes from the list (`"United States"`), else the report.
  - `OneMarkerPerVolcano`: a report with the same vnum twice → one marker; Great Sitkin's position comes from the list.
  - `APositionFromTheReportOnlyWhenTheListHasNone`.
  - `AnAlertWhoseVolcanoIsUnknownIsLoggedAndNotDrawn`.
  - `ReplayShowsTheReportInForce`: reports published 2 Dec and 9 Dec; `At(5 Dec)` shows the 2 Dec week; `At(1 Dec)` has
    `NoReportBefore == true` and no report markers.
  - `ReplayShowsTheAlertsInForce`: snapshots at 10:00 (`[GreatSitkin]`) and 12:00 (`[]`); `At(11:00)` has one alert,
    `At(13:00)` none with `AlertsState == Current`; `At(09:00)` → `NoneSavedBefore`.
  - `AnEmptyCheckIsNotNeverChecked`: new store → `NotYetChecked`; after `AddAlerts([])` → `Current`, no alerts.
  - `FailingChecksAreStatedAndOldAlertsGoAfter24Hours`: `AddAlerts(sample)` at 10:00, `AlertsCheckFailed()` at 11:00 →
    live `At(11:00)` is `Stale`, alerts kept, `AlertsCheckedUtc == 10:00`; at next day 10:01 → `Unknown`, no alerts, no
    alert-only markers. `ReportCheckFailed()` sets `ReportCheckFailing` until the next `AddReport`.
  - `AnEmptyReportDoesNotReplaceTheSavedOne`: `AddReport` with zero items is ignored (logged).
  - `SavedAndLoadedAgain`: a second store on the same file shows the same view; `DamagedFileStartsEmpty`: the file
    holds `"{not json"` → empty view and one warning.
  - `OldDataIsDropped`: a report 57 days old and alert snapshots older than 8 days (but the baseline) are gone after the next add.
- [ ] **Step 2: Run them to see them fail.**
- [ ] **Step 3: Implement.** Snapshots are saved only when they differ from the one before (compare vnum, level, color,
  notice time). Write the file after each change with `AtomicFile`; JSON with a `"version": 1` field.
- [ ] **Step 4: Run the tests; they pass.**
- [ ] **Step 5: Commit** `Volcanoes: keep reports and alerts, and say what is shown when`.

### Task 4: Feeds, wiring and offline samples

**Files:**
- Create: `src/EarthWatch3D.Core/Volcanoes/WeeklyReportFeed.cs`, `src/EarthWatch3D.Core/Volcanoes/UsgsVolcanoFeed.cs`
- Modify: `src/EarthWatch3D.App/App.xaml.cs` (store, `Load()`, both feeds in the feed list, pass the store to the
  view model/scene), `src/EarthWatch3D.App/Diagnostics/OfflineSamples.cs` (map both URLs to the samples)
- Test: `tests/EarthWatch3D.Tests/VolcanoFeedTests.cs`

**Interfaces:**
- Produces: `public sealed class WeeklyReportFeed(FeedHttp http, VolcanoStore store, IAppLog log) : IFeed` with
  `Name = "Volcano reports"`, `Interval = 3 h`, URL `https://volcano.si.edu/news/WeeklyVolcanoRSS.xml`;
  `public sealed class UsgsVolcanoFeed(FeedHttp http, VolcanoStore store, IAppLog log) : IFeed` with
  `Name = "USGS volcanoes"`, `Interval = 30 min`, URL `https://volcanoes.usgs.gov/hans-public/api/volcano/getElevatedVolcanoes`.
  On any failure each calls `ReportCheckFailed()` / `AlertsCheckFailed()` and rethrows (the scheduler shows the dot).
  A report that reads as null is a failure (`FormatException`).

- [ ] **Step 1: Write the failing tests** with `SampleHttpHandler`: `TheReportFeedFillsTheStore` (23 items, `Ok`);
  `TheAlertsFeedFillsTheStore`; `AFailedFetchIsRecordedAndThrown` (404 → `ReportCheckFailing`, the exception surfaces);
  `AnHtmlPageIsAFailure` (`MapText` of `"<html>...</html>"` for each URL).
- [ ] **Step 2: Run them to see them fail.**
- [ ] **Step 3: Implement the feeds; wire them in `App.xaml.cs` after `EonetFeed`; add the two `Map` lines in
  `OfflineSamples` (`gvp_weekly_rss.xml`, `usgs_volcano_elevated.json`).**
- [ ] **Step 4: Run all regular tests; they pass** (the existing offline-samples tests must still pass with two more feeds).
- [ ] **Step 5: Commit** `Volcanoes: fetch the weekly report and the USGS alerts`.

### Task 5: The layer: switch, markers, hover and details

**Files:**
- Create: `src/EarthWatch3D.App/Layers/VolcanoOverlayLayer.cs`, `src/EarthWatch3D.App/Rendering/VolcanoStyle.cs`
- Modify: `src/EarthWatch3D.Core/Storage/AppSettings.cs` (`ShowVolcanoes = false`), `ViewModels/LayersViewModel.cs`
  (`ShowVolcanoes`, saved and in `TurnOnForThisRun` as `"volcanoes"`), `Diagnostics/LaunchOptions.cs` (`"volcanoes"` in
  `LayerNames`), `Diagnostics/SnapshotDiagnostic.cs` (set it per scene), `Views/LayerStrip.xaml` (button between EONET
  storms and Lightning, key tooltip), `Controllers/SceneController.cs` (create and add the layer; follow the time),
  `ViewModels/SelectionViewModel.cs` (title, lines, hover text, description, second link), `Views/DetailsPanel.xaml`
  (the second link)
- Test: `tests/EarthWatch3D.Tests/VolcanoLayerTests.cs`

**Interfaces:**
- Consumes: `VolcanoStore.At`, `VolcanoMarker`, `VolcanoView`.
- Produces: `public sealed class VolcanoOverlayLayer : OverlayLayer, IPickable` (`LayerId = "volcanoes"`, `Order = 190`);
  `SelectionViewModel.MoreLink` (`Uri?`) and `MoreLinkText` (`"USGS notice"`); `VolcanoStyle` constants:
  triangle side 14 px, edge `#1A1A1A` 1.5 px, fill `#FFFFFF`, continuing interior `#1A1A1A`, ring radius 12 px and
  3 px wide, ring colors YELLOW `#FFD400`, ORANGE `#FF8C00`, RED `#E00000`, unknown `#9AA0A6`; pick radius 10 px.

- [ ] **Step 1: Write the failing tests**
  - `HoverTextNamesTheReportWeek`: Aira → `"Aira, Japan · Continuing eruptive activity · report for 26 Nov–2 Dec 2026"`;
    Great Sitkin → ends with `" · USGS: WATCH / ORANGE (notice sent 11 Dec 2026)"`; Ahyi Seamount (alert only) →
    `"Ahyi Seamount, United States · USGS: ADVISORY / YELLOW (notice sent 11 Dec 2026)"`.
  - `DetailsHaveTheSummaryAndBothLinks`: lines `("Activity", "Continuing eruptive activity")`, `("Report", "26 Nov–2 Dec 2026")`,
    `("Source", "Smithsonian / USGS Weekly Volcanic Activity Report")`, and for Great Sitkin
    `("USGS", "WATCH / ORANGE, notice sent 11 Dec 2026 20:56 UTC")`; `Description` is the summary; `Link` is the
    Smithsonian page; `MoreLink` is the USGS notice (null when no alert).
  - `ReportDatesInWords` theory: (2026-11-26, 2026-12-02) → `"26 Nov–2 Dec 2026"`; (2026-12-03, 2026-12-09) →
    `"3–9 Dec 2026"`; (2026-12-29, 2027-01-04) → `"29 Dec 2026–4 Jan 2027"`.
  - `OnlyNewEruptionsAreLabeled`: the sample's one `New` item (Pelorus Reef) is the only label drawn.
  - `MarkerLook`: report New → filled white; Continuing → white outline; alert-only → outline in the alert color with a
    ring; report + alert → ring; an unknown color code (`"PURPLE"`) → gray `#9AA0A6` ring, and the hover says `PURPLE` as sent.
  - `OffByDefaultAndSaved`; `LayersVolcanoesTurnsItOnWithoutSaving`.
- [ ] **Step 2: Run them to see them fail.**
- [ ] **Step 3: Implement.** Draw on the overlay canvas: only markers on the side facing the camera (the test
  `EventScene.DrawLabels` uses: the eye above the point's horizon plane). Redraw on `VolcanoStore.Changed` (marshalled
  like `EventsSceneLayer`), on display time changes and on camera changes. The key tooltip lists the shapes, the USGS
  colors and both sources.
- [ ] **Step 4: Run all regular tests; they pass.**
- [ ] **Step 5: Commit** `Volcanoes: the layer, its markers and their details`.

### Task 6: The card

**Files:**
- Create: `src/EarthWatch3D.App/ViewModels/VolcanoCardViewModel.cs`, `src/EarthWatch3D.App/Views/VolcanoCard.xaml(.cs)`
- Modify: `MainViewModel.cs` (the card's view model), `MainWindow.xaml` (bottom left; above the Temperature card when
  both show; the Sun/Moon arrows keep clear of it as of the Temperature card)
- Test: `tests/EarthWatch3D.Tests/VolcanoCardTests.cs`

**Interfaces:**
- Consumes: `VolcanoView`.
- Produces: `VolcanoCardViewModel.Lines` (`IReadOnlyList<string>`), refreshed on store changes and each tick.

- [ ] **Step 1: Write the failing tests** for the exact lines (title `"Volcanoes"` is the card's heading, not a line):
  - normal: `"Weekly report for 26 Nov–2 Dec 2026 (Smithsonian / USGS)"`, `"US alerts: 1 Watch, 2 Advisory"`
    (order Warning, Watch, Advisory; zero counts left out).
  - none above normal: `"No US volcano above normal"`.
  - old report (display date more than 10 days after `To`): adds `"No newer report yet. Smithsonian publishes one each Wednesday."`.
  - report check failing: adds `"Could not check for a newer report since 14:05 UTC. Still trying."` (the last success).
  - alerts stale: `"US alerts as of 14:05 UTC; could not check since. Still trying."`; unknown:
    `"US volcano alerts unknown: could not check since 17 Dec 14:05 UTC."`.
  - replay before any: `"No volcano report saved from before this time"`, `"No US alerts saved from before this time"`.
  - nothing yet: `"Loading volcano reports…"`.
  - `TheCardOverlapsNothingInTheDefaultWindow` with the Temperature card also on (as `TemperatureViewModelTests` does).
- [ ] **Step 2: Run them to see them fail.**
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run all regular tests; they pass.**
- [ ] **Step 5: Commit** `Volcanoes: a card that says how old the report is`.

### Task 7: Credits, documents and pictures

**Files:**
- Modify: `ViewModels/AboutViewModel.cs` (credits below), `README.md` (data section: both sources, the bundled list,
  the non-commercial terms), `docs/manual-test.md` (a Volcanoes line), `tests/SnapshotScenes/scenes.json`
  (`volcanoes-pacific` lookAt [0, 150] and `volcanoes-alaska` lookAt [55, -165], layers `volcanoes`, `coastlines`)
- Test: `tests/EarthWatch3D.Tests/AboutViewModelTests.cs` (the new credits are listed)

- [ ] **Step 1: Write the failing test** that `Credits` contains entries named `"Smithsonian / USGS"` with text
  `"Weekly Volcanic Activity Report, Smithsonian Institution and US Geological Survey"`, `"USGS Volcano Hazards"` with
  text `"Volcano alerts: US Geological Survey Volcano Hazards Program (public domain)"`, and `"Global Volcanism Program"`
  with text equal to `VolcanoList.Bundled.Citation`.
- [ ] **Step 2: Run it to see it fail; implement; run all regular tests; they pass.**
- [ ] **Step 3: Pictures.** Run the app once with `--offline-samples tests\Samples --snapshot-scenes tests\SnapshotScenes\scenes.json --snapshot-out <scratch>`
  and look at both volcano scenes, plus one with `temperature` and `clouds` added: triangles readable on day, night,
  clouds and temperature colors; labels for new eruptions only; Great Sitkin's ring orange. Note what was seen in the
  ledger.
- [ ] **Step 4: Commit** `Volcanoes: credits, documents and snapshot scenes`.
