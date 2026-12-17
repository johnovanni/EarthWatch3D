# EarthWatch3D data sources (verified)

Spike for plan 1, task 1. Every source in spec section 12 was fetched live on **2026-11-11 (about 19:15 to 20:30 UTC)**.
Plans 2 and 3 take their endpoints and field names from this file. Sample responses are in `tests/Samples/`
and can be re-captured with `tools/capture-samples.ps1` (no credentials needed).

All requests used the User-Agent `EarthWatch3D/0.1.0 (+https://github.com/johnovanni/EarthWatch3D)`.
Latency figures are one measurement from one home connection, not a benchmark.

Summary:

| Source | Status | One-line result |
| --- | --- | --- |
| USGS | verified | As in the spec. Week feed 1.3 MB, hour feed about 4 KB. |
| GDACS | verified | Geometry endpoint found: the `url.geometry` link inside each event. |
| NHC | verified | `CurrentStorms.json` has direct KMZ links. KMZ longitudes are **not** wrapped to +-180. |
| NWS | verified | History and paging work. 94 to 98 percent of alerts have no geometry. 24 h history is about 1,100 alerts over 4 pages (roughly 5 MB, estimated). |
| EONET | verified | Point tracks only (JTWC sourced), `closed` is null while open. |
| GOES GLM | verified | 20 s files. G19 about 72 MB/h, G18 about 30 MB/h. `flash_lat` and `flash_lon` are plain floats. |
| PureHDF | verified | 2.2.0 reads the real file with no extra filter package. |
| EUMETSAT MTG LI | verified (2026-11-13) | 10 min products (zip, ~300 KB), public ~37 s after the period ends. Free Core data, no licence. |
| GIBS clouds | verified | No global geostationary IR layer exists. Chosen: daily VIIRS NOAA-21 true colour. |
| NOAA GFS temperature | verified (2026-12-15) | 0.25° model, hourly. One record of about 0.88 MB by byte range; the full file is over 500 MB. |
| NASA GISTEMP v4 | verified (2026-12-15) | Monthly 2° maps since 1880 (NetCDF classic, 26 MB gzipped) and a 13 KB table of global means. Both have ETags. |
| Static assets | verified | NASA Blue Marble URL in the brief is dead. Replacement URL below. |

---

## 1. USGS earthquakes (spec 5.1)

- URLs (GET, no parameters, no auth):
  - `https://earthquake.usgs.gov/earthquakes/feed/v1.0/summary/all_hour.geojson`
  - `https://earthquake.usgs.gov/earthquakes/feed/v1.0/summary/all_week.geojson`
- Size and latency: week = 1,314,164 bytes (1,850 features, 0.27 s). Hour = 5,214 bytes (7 features, 0.15 s;
  a later capture was 3,826 bytes).
- Cadence: USGS regenerates the feeds every minute (`metadata.generated` is in epoch ms; both feeds had `generated` equal to within 1 s; source: the feed's own `generated` stamp, not a provider statement). **Recommended poll: 60 s for the hour feed, 30 min for the week feed** (spec).
- Structure: `FeatureCollection` with `metadata` (`generated`, `url`, `title`, `status`, `api`, `count`), `features`, `bbox`.
- Fields confirmed on each feature:
  - `id` (string, e.g. `us7000txmx`), top level, next to `type`, `properties`, `geometry`.
  - `properties.mag` (number, can be null for some events), `properties.place` (string), `properties.time` and
    `properties.updated` (both **epoch milliseconds**), `properties.url` (event page), `properties.detail`
    (per-event GeoJSON), plus `status` (`automatic` / `reviewed`), `tsunami`, `sig`, `magType`, `type`, `title`, `alert`, `felt`, `net`.
  - `geometry.coordinates` = `[lon, lat, depth_km]`.
- Surprises: none. `properties.type` is not always `earthquake` (quarry blasts and explosions appear); filter on it if wanted.
- Sample: `tests/Samples/usgs_all_week.geojson` (full, untrimmed, 1.3 MB) and `usgs_all_hour.geojson`.

## 2. GDACS tropical cyclones (spec 5.2)

- Event list (exact URL used, dates are `yyyy-MM-dd`):
  `https://www.gdacs.org/gdacsapi/api/events/geteventlist/SEARCH?eventlist=TC&alertlevel=green;orange;red&fromdate=2026-11-04&todate=2026-11-11`
  (the `;` is sent literally and works). 5,526 bytes, 4 events, 0.9 s.
- Event list structure: GeoJSON `FeatureCollection`, one `Point` feature per **event** (the current episode). `properties`:
  `eventtype` (`TC`), `eventid` (int), `episodeid` (int), `eventname` (e.g. `PENA-26`), `name`, `alertlevel` /
  `episodealertlevel` (`Green`, `Orange`, `Red`), `alertscore`, `iscurrent` (**string** `"true"`/`"false"`),
  `istemporary`, `fromdate`, `todate`, `datemodified` (ISO, no zone, UTC), `source` (NOAA, JTWC, RSMC),
  `severitydata` {`severity`, `severitytext`, `severityunit` (km/h)}, `country`, `iso3`, and
  `url` = {`geometry`, `report`, `details`}.
- **Geometry endpoint (the answer to "verify")**: the link is in each event, `properties.url.geometry`:
  `https://www.gdacs.org/gdacsapi/api/polygons/getgeometry?eventtype=TC&eventid=1001348&episodeid=20`
  Returns GeoJSON `FeatureCollection`, 224 KB for a 5-day storm (288 KB for another), 1.7 to 1.8 s.
  Swagger (`https://www.gdacs.org/gdacsapi/swagger/v1/swagger.json`, 152 KB; the UI is
  `https://www.gdacs.org/gdacsapi/swagger/index.html`) lists it as `GET /api/Polygons/getgeometry`.
  Other useful paths from Swagger: `/api/Events/geteventdata`, `/api/Events/getepisodedata`, `/api/Events/geteventlist/latest`.
- **How geometry roles are labelled.** Every feature repeats the event properties and adds `Class` and `polygonlabel`
  (and `polygondate`, `featuretype` on some). The role is in `properties.Class`:

  | `Class` | geometry | `polygonlabel` | Meaning |
  | --- | --- | --- | --- |
  | `Point_Centroid` | Point | `Centroid` | Current position |
  | `Line_Line_<n>` | LineString | storm type, e.g. `TD`, `TS` | One track segment per step; `n` is the step index (25 in the example) |
  | `Point_Polygon_Point_<n>` | Polygon | `dd/MM HH:mm UTC` | Small circle (radii polygon) around the track point `n`; has `featuretype` = `PointRadii`, `key` |
  | `Poly_Cones` | MultiPolygon | `Uncertainty Cones` | Forecast uncertainty cone |
  | `Poly_Green` / `Poly_Orange` / `Poly_Red` | Polygon | `60 km/h`, `90 km/h`, `120 km/h`... for the current wind areas, or `dd/MM HH:mm` for forecast times | Wind-speed bands (colour = threshold). `polygondate` = time of the band |

  Rule for the reader: group by `Class` prefix, not by `polygonlabel` text. Wind bands with `polygonlabel` ending in
  `km/h` are the current ones; those with a time label are forecast steps.
- Surprises:
  - The list's `iscurrent` is a string. Closed storms (`iscurrent: "false"`) are still returned for the date window.
  - Event `source` is the agency; NOAA events here are the same storms as NHC (Pena in the sample is NHC `cp042026`).
  - Longitudes are cut at +-180 (the cone is a MultiPolygon, min/max = -180/180). NHC KMZ files are not cut. See section 3.
- Samples: `tests/Samples/gdacs_events_tc.json`, `gdacs_geometry.json` (event 1001348, episode 20).
- Cadence (observed in the feed's own fields; GDACS publishes no schedule that we found): episodes follow the agency advisories. PENA-26 is on episode 20 and ran from `fromdate`
  2026-11-06T21:00 to `todate` 2026-11-11T15:00 (114 h; 114 h / 19 episode steps = 6 h per episode). CEMPAKA-26 is on episode 22 and ran from 2026-11-06T06:00 to 2026-11-11T12:00 (126 h; 126 h / 21 steps = 6 h per episode). `datemodified` was 14:51:55 for the 15:00 episode, i.e. the update appeared
  before the nominal episode time. Another event (RSMC, `02-20262027-27`) had not changed since 2026-11-09T19:35. **Recommended poll: 15 min** (the spec value; 30 min would also be fine). The API's own caching could not be determined.

## 3. NHC tropical cyclones (spec 5.3)

- URL: `https://www.nhc.noaa.gov/CurrentStorms.json`. 4,626 bytes, 0.27 s. A storm (Pena, `cp042026`) was active, so the live
  structure was recorded (no archive needed).
- Cadence: `advNum` 020 for `cp042026` was issued 2026-11-11T15:00Z, and `fileUpdateTime` of the products was 14:35 to 14:38Z (about 25 min before the issue time). The storm has had 20 advisories since GDACS `fromdate`
  2026-11-06T21:00Z, which fits one every 6 h. Standard NHC practice (provider documentation, not re-verified here) is advisories every 6 h at 03/09/15/21 UTC (the example above is issued at 15Z),
  with 3 h intermediate advisories when a storm threatens land. `CurrentStorms.json` is served by a CDN with `Cache-Control: max-age=300` and `Last-Modified` 15:24 GMT when fetched at 20:26 GMT (content changes with advisories).
  **Recommended poll: 15 min** (nothing is gained below 5 min because of the cache).
- Structure: `{ "activeStorms": [ ... ] }` (empty array when nothing is active). Each storm:
  - Identity: `id` (`cp042026` = basin + number + year), `binNumber`, `name` (capitalised, `Pena`), `classification` (`TS`, `HU`, `TD`...),
    `intensity` (knots, **string**), `pressure` (mb, string), `latitude`/`longitude` (strings like `9.9N`, `167.7W`),
    `latitudeNumeric`/`longitudeNumeric` (numbers; west is negative), `movementDir`, `movementSpeed`, `lastUpdate` (ISO, `Z`).
  - Product blocks, each `{ advNum, issuance, fileUpdateTime, url | zipFile | kmzFile }`: `publicAdvisory`, `forecastAdvisory`,
    `windSpeedProbabilities`, `forecastDiscussion`, `forecastGraphics`, **`forecastTrack`**, **`trackCone`**,
    `initialWindExtent`, `forecastWindRadiiGIS`, `bestTrackGIS`, `earliestArrivalTimeTSWindsGIS`, `mostLikelyTimeTSWindsGIS`,
    `windSpeedProbabilitiesGIS`; and `windWatchesWarnings`, `stormSurgeWatchWarningGIS`, `potentialStormSurgeFloodingGIS`, `peakSurgeKML`
    (null when absent).
- Links to use:
  - Track: `activeStorms[i].forecastTrack.kmzFile` = `https://www.nhc.noaa.gov/storm_graphics/api/CP042026_020adv_TRACK.kmz` (7.9 KB).
  - Cone: `activeStorms[i].trackCone.kmzFile` = `.../CP042026_020adv_CONE.kmz` (11.7 KB).
  - Current wind radii (optional): `initialWindExtent.kmzFile` = `.../CP042026_initialradii_020adv.kmz` (3.1 KB).
  - The `zipFile` entries are shapefile archives; ignore them.
  - Change detection: compare `advNum` / `fileUpdateTime` of `forecastTrack` and `trackCone` with the last seen values.
- KMZ layout (zip containing one `.kml` plus PNG icons):
  - Track: 8 placemarks. `LineString` (`#72_line`, `#120_line` = 72 h and 120 h segments) and `Point` (`#initial_point`, `#s_point`...). Coordinates `lon,lat,0`.
    `ExtendedData/Data[@name]` on the line carries `stormType`, `basin`, `fcstpd`, `storm`, `atcfid`, `advisoryNum`, `maxWindKnots`, `maxWindMPH`, `maxGustKnots`, `stormMovement`, `minimumPressure`, `pubAdvTime`, `TCInitLocation`.
  - Cone: one `Polygon` placemark (`#120`), the outer ring only, with `stormType`, `advisoryDate`, `fcstpd`... in `ExtendedData`.
  - Radii: `Folder` named `wind_field`, one `Polygon` per threshold (`<name>34</name>`; 50 and 64 kt when present).
- **Surprise: longitudes are not wrapped.** For a storm near the date line the cone spans lon 177.28 to 192.56 and the track
  runs to -181.6 (the cone is shifted to above 180 while the point is -167.7). The KML reader must normalise longitudes (and
  split or unwrap polygons that cross +-180) before drawing.
- Merge with GDACS (spec): GDACS had the same storm as event 1001348 (name `PENA-26`, source NOAA, position 9.9 N 167.7 W =
  NHC lat/lon). Name matching must tolerate the GDACS `-26` suffix (NHC `Pena`, GDACS `PENA-26`).
- Samples: `nhc_CurrentStorms.json`, `nhc_track.kmz`, `nhc_cone.kmz`.

## 4. NWS alerts (spec 5.4)

- Active: `https://api.weather.gov/alerts/active`. 1,813,492 bytes (427 alerts, 0.87 s). **No `pagination` object** (the whole set is one response).
  Top level: `@context`, `type`, `features`, `title`, `updated`. A User-Agent is required (done).
- **History works**: `https://api.weather.gov/alerts?start=2026-11-10T20:14:26Z` (ISO UTC) returned 200. First page = 500 alerts, 2.27 MB, 1.7 s.
  The default page size is already 500; `&limit=500` gives the same page. Paging: `pagination.next` is a full URL with a `cursor`
  (adds `&cursor=...`); follow it until `pagination` is absent. 24 h of history = **1,114 alerts in 4 pages** (the first has 500; the rest were walked and counted but their sizes were not recorded). The first page is 2.27 MB, so the total is
  roughly 5 MB (estimate). Plan for several MB at startup. Filtering with
  `event=`/`status=actual` was **not** tested.
- Feature fields: `id` (a URN), `properties.event` (e.g. `Flood Warning`), `severity`, `certainty`, `urgency`, `status`, `messageType`,
  `sent`, `effective`, `onset`, `expires`, `ends`, `headline`, `description`, `areaDesc`, `geocode` {`SAME`, `UGC`},
  `affectedZones` (array of zone URLs), `senderName`, `references`.
- **Geometry**: `geometry` is `null` for most alerts. Active: **418 of 427 (97.9 percent)** are null; 24 h history: **1,053 of 1,114 (94.5 percent)**
  (the sample day had hundreds of marine advisories: Small Craft Advisory 220, Gale Warning 100). The zone fallback is therefore the normal case, not the exception.
- Zones: `https://api.weather.gov/zones/forecast/LMZ323` returns a `Feature` with `geometry` = `Polygon` (marine zone: 120 KB, geometry part 30 KB, 0.37 s;
  land zone `MIZ031`: 20 KB). Expect `MultiPolygon` for some zones. `properties` has `id`, `name`, `state`, `forecastOffice`, `effectiveDate`.
  An alert lists several zones (5 in the example), so one alert can mean several downloads. Cache them (spec `cache/zones/`).
- Sample: `nws_active.json` (1.8 MB, untrimmed), `nws_zone.json` (from `affectedZones[0]` of the first geometry-less alert).
- Cadence: the `updated` field of `/alerts/active` was 20:22:18 at one fetch and 20:25:06 at three fetches 20 s apart (it changed between fetches 3 min apart and stayed the same within 1 min; the count went 427 to 428).
  Headers: `Cache-Control: public, max-age=1, s-maxage=5`, so the cache is not the limit. Alerts are issued by local offices at any time. The exact refresh rate of the endpoint was not determined beyond "under 3 min".
  **Recommended poll: 2 min** (the spec value).

## 5. NASA EONET (spec 5.5)

- URL: `https://eonet.gsfc.nasa.gov/api/v3/events?category=severeStorms&status=all&days=7`. 18,984 bytes, 4 events, 2.9 to 4.3 s (slow).
- Cadence: the newest fix of each storm was 12:00Z or earlier on 2026-11-11 (fixes every 6 h: 00Z, 06Z, 12Z...), matching the JTWC 6-hourly schedule they come from (inference from the fix dates, not a provider statement). How often EONET itself refreshes
  could not be determined (the response carries `Cache-Control: no-cache, private` and no `Last-Modified`). **Recommended poll: 30 min** (the spec value; 60 min would lose nothing given 6-hourly fixes).
- Structure: `{ title, description, link, events: [...] }`. Event: `id` (`EONET_26159`), `title`, `description` (often null), `link`,
  **`closed`** (`null` while open, ISO `...Z` string when closed), `categories`, `sources` [{`id` (e.g. `JTWC`), `url`}],
  `geometry` (array).
- Geometry list: each item is `{ "magnitudeValue": 35.0, "magnitudeUnit": "kts", "date": "2026-11-07T18:00:00Z", "type": "Point", "coordinates": [lon, lat] }`.
  Points only, one per fix (5, 19, 20 and 51 fixes in the sample). Track = the points sorted by `date`. No cones or polygons.
- Surprise: all four events are sourced from JTWC (`sources[].id`), including Pena, which is also an NHC storm. EONET adds little over GDACS, and the same storm appears in GDACS, NHC and EONET under different names/ids.
- Sample: `eonet_storms.json`.

## 6. GOES GLM lightning (spec 5.7)

### Listing

- URL: `https://noaa-goes19.s3.amazonaws.com/?list-type=2&prefix=GLM-L2-LCFA/2026/315/19/` (year / **day of year, 3 digits** / hour, UTC). Same for `noaa-goes18`.
  Anonymous access works (S3 ListObjectsV2 XML). 0.35 to 0.45 s.
- Response: `ListBucketResult` with `KeyCount` (180), `MaxKeys` (1000), `IsTruncated` (false), and `Contents` with `Key`, `LastModified`
  (`2026-11-11T19:00:39.000Z`), `ETag`, `Size`. One hour is 180 objects, so a single listing call is enough (no continuation token needed).
- Key pattern: `GLM-L2-LCFA/2026/315/19/OR_GLM-L2-LCFA_G19_s20263151900000_e20263151900200_c20263151900219.nc`
  = `s` start, `e` end, `c` created; each is `yyyydddHHMMSSt` (t = tenth of a second). Each file covers **20 s** exactly.
- Polling without relisting the hour: add `&start-after=<last key>`. A test with a key 20 s from the end of the hour returned `KeyCount` 4. Roll the
  prefix over at each hour (and at midnight, day-of-year changes).
- Latency: `LastModified` minus the end time `e` was **median 10 s (min 6, max 55)** for G19 and median 9 s (5 to 27) for G18 over one hour.
  So a flash is available about 10 to 40 s after it occurred, and a 20 s poll is right.

### Sizes (measured)

| Satellite | Files in sampled hour (2026-11-11 19 UTC) | Mean file | Hour total |
| --- | --- | --- | --- |
| GOES-19 (East) | 180 | 397,588 bytes (3 downloaded: 392,919 / 388,890 / 375,453, mean 385,754) | 71.6 MB |
| GOES-18 (West) | 180 | 167,688 bytes (3 downloaded: 164,883 / 168,512 / 167,819, mean 167,071) | 30.2 MB |

- **Data use per hour per satellite = measured mean x 180 files/hour: GOES-19 = 397,588 x 180 = 71.6 MB/h (1.72 GB/day); GOES-18 = 167,688 x 180 = 30.2 MB/h (0.72 GB/day).**
  Both satellites together = about 102 MB/h (2.4 GB/day), consistent with the spec's 2 to 3 GB/day estimate.
- Variation (other hours of 2026-11-10): G19 = 62.4, 51.3, 38.8, 68.7 MB/h at 00, 06, 12, 21 UTC; G18 = 31.2, 31.0, 30.9, 30.4 MB/h.
  G19 is storm-dependent (active land convection), G18 is nearly constant.
- A G18 file with only 4 to 12 flashes is still about 165 KB, so there is a large fixed part per file (event/group/field-of-view variables). A G19 file with 690 to 757 flashes is about 390 KB.
  Size is not proportional to flash count. Typical flashes per 20 s file: G19 690 to 757 here, G18 4 to 12 here.

### Measured in the app (2026-11-12, 10 minutes live, default view of the Americas)

The app's download meter counts the bytes on the wire for every request. In 10 minutes with lightning on it counted
33.1 MB: **20.5 MB in the first minute** (the 15-minute catch-up, at most 45 files per satellite, plus the other feeds'
first downloads) and then **11.9 MB over the next 9 minutes, about 1.3 MB per minute or about 80 MB per hour** for both
GLM feeds together (the other feeds add only a few MB per day). Both feeds were polled the whole time (West's flashes
held grew from 353 to 593). The hour was lower than the 102 MB/h of the 2026-11-11 19 UTC sample above, which is
consistent with GOES-19's hour-to-hour variation (38.8 to 71.6 MB/h in the hours recorded above; GOES-18 stays near
30 MB/h). Details in `docs/perf.md`.

### File layout (NetCDF-4 / HDF5, read with netCDF4 and PureHDF)

- Dimensions: `number_of_flashes`, `number_of_groups`, `number_of_events`, `number_of_time_bounds`, plus field-of-view and wavelength bounds.
- All variables use **shuffle + deflate (zlib level 5)**.
- Variables the app needs (flash level):

  | Variable | Stored type | Packing | Use |
  | --- | --- | --- | --- |
  | `flash_lat` | float32 | **none** (plain degrees_north) | latitude |
  | `flash_lon` | float32 | **none** (plain degrees_east) | longitude |
  | `flash_energy` | int16, `_Unsigned = "true"` (read as uint16) | `scale_factor` 9.99996e-16, `add_offset` 2.8515e-16, `_FillValue` -1 (= 65535 unsigned), `valid_range` [0, -6] | radiant energy, joules |
  | `flash_time_offset_of_first_event` | int16, `_Unsigned = "true"` | `scale_factor` 0.0003814756, `add_offset` -5.0; units `seconds since <file start>` | time of flash, seconds |
  | `product_time` | float64 scalar | none; `seconds since 2000-01-01 12:00:00` | file start time |
  | `product_time_bounds` | float64 [2] | none | file start and end |

  Flash time = `product_time` + (`raw` x `scale_factor` + `add_offset`). Global attributes: `time_coverage_start/_end`, `platform_ID` (`G19`), `dataset_name`.
- **Surprise 1:** `flash_lat` and `flash_lon` are **not** packed integers (the spec says they might be). Only `flash_energy` and `flash_time_offset_of_first_event` need scale/offset and unsigned handling.
- **Surprise 2:** flash times range from about **1.15 s before** the file start to 19.4 s after it (sample file: -1.148 to +19.358 s). A flash can belong to the file of the previous 20 s, so de-duplicate by time + position (or by `flash_id`, which is per-file), not by file window.
- Sample (the numbers here, 757 flashes and 392,919 bytes, describe the **committed** files only; `capture-samples.ps1` re-captures from the previous UTC hour, so a re-run gives different numbers and regenerates the CSV to match, or warns if no Python is given): `tests/Samples/glm_g19_sample.nc` (G19, 19:00:00, 757 flashes, 392,919 bytes), `glm_g19_sample.csv` (`time_utc,lat,lon,energy`), and `glm_g18_sample.nc` (G18, 164,883 bytes).
- Tool: `tools/dump_flashes.py <in.nc> <out.csv>` prints the flash count (757 for the sample) and writes the CSV. Needs `pip install netCDF4`.
- Cadence: a new 20 s file every 20 s per satellite (180 per hour, from the key timestamps), appearing 6 to 55 s (median 10 s) after the file's end time (`LastModified`). **Recommended poll: 20 s** (spec).

## 7. PureHDF check (spec 5.7, step 7)

- Throwaway console project (outside the repo), `net10.0`, SDK 10.0.401, package **PureHDF 2.2.0** (the latest 2.x; no other packages).
- **No filter package was needed.** Shuffle and deflate were read with the built-in filters. (The optional `PureHDF.Filters.Deflate.*` packages
  are only for speed.)
- API used: `H5File.OpenRead(path)`, `file.Dataset("flash_lat").Read<float[]>()`, `Read<ushort[]>()` for `flash_energy` and
  `flash_time_offset_of_first_event` (raw uint16, the `_Unsigned` attribute is not applied automatically, so the app reads `ushort` and applies scale/offset itself),
  `Read<double>()` for the scalar `product_time`, and `dataset.Attribute("scale_factor").Read<float[]>()[0]` for attributes.
- Result: n = 757 flashes read. The first 10 rows (time, lat, lon, energy) match `glm_g19_sample.csv` (made by netCDF4) exactly at the printed precision
  (5 decimals, 7 significant digits). The one difference seen: the energy `3.8285e-14` printed as `3.828500e-14` by PureHDF (double arithmetic) and `3.828499e-14` by Python
  (float32 arithmetic), which is rounding only. Scale and offset are float32 attributes; the app should compute in double.
- Conclusion: spec 5.7 holds. PureHDF can read the GLM files. No change to the design.
- Cadence: not applicable (a library check, not a feed).

## 8. EUMETSAT MTG LI (spec 5.7)

Verified on 2026-11-13 with the user's key (Plan 3 Task 1). The key and secret were read from the git-ignored
`tools/eumetsat.local.json` and never printed, logged or put in a URL.

**Licence.** None needed. EUMETSAT Data Policy (January 2026), Article 4: "LI Derived Products" (Level 2) are **Core**
data, free and unrestricted (CC BY 4.0, credit "Contains EUMETSAT data"). Only raw Level 1 data under 1 hour old is
"Recommended" and paid. The Data Store licences offered in the user portal are for Level 1 data and are not needed.

**Token.** `POST https://api.eumetsat.int/token`, HTTP Basic `key:secret`, form body `grant_type=client_credentials`.
Answer 200 `{"access_token", "scope": "am_application_scope default", "token_type": "Bearer", "expires_in"}`
(`expires_in` 2629 to 3284 s seen: the token's remaining life, under one hour). Sample:
`tests/Samples/eumetsat_token.json` (token replaced by `REDACTED`).
A wrong key answers **401** `{"error": "invalid_client", ...}`, so 401/403 = "key rejected" is right.

**Search.** `GET https://api.eumetsat.int/data/search-products/1.0.0/os?format=json&pi=EO:EUM:DAT:0691&dtstart=<ISO Z>&sort=start,time,0&c=20&si=0`
- Works without a token (public), but the app sends its bearer token anyway.
- `sort=start,time,0` = newest first. `c` = page size, `si` = start index.
- `dtstart` matches products whose period **ends** at or after it (dtstart 21:20:02 returned the 21:10:05–21:20:05
  product), so keep a "last product end" and also drop already-read product ids.
- JSON: `totalResults`, `features[]`. Per feature: `id` (product id), `properties.date` = `"<start>/<end>"` (ISO, Z),
  `properties.updated` (publish time), `properties.productInformation.size` (KB),
  `properties.links.data[0].href` (the download URL; already URL-encoded).
- About 8 KB of JSON per product returned, so poll with a recent `dtstart`. Sample: `tests/Samples/mtg_search.json`
  (4 products, 2026-11-13 21:10–21:50 UTC).

**Products.**
- One product per 10 minutes (periods start at hh:m0:05). Id pattern:
  `W_XX-EUMETSAT-Darmstadt,IMG+SAT,MTI1+LI-2-LFL--FD--x-x--ARC-x_C_EUMT_<created>_L2PF_OPE_<start>_<end>_N__O_<cycle>_0000`
  (MTI1 = MTG-I1, Meteosat-12, at 0°).
- **Latency:** published 28.7 to 43.0 s after the period ends (median 36.9 s, 20 products over 3 h 20 min). So a
  flash is about 0.6 to 10.7 min old when its product appears, and just before the next product the newest MTG flash
  is about 10.7 min old. MTG is never "live" the way GLM is.
- **Download:** `GET <links.data href>` with `Authorization: Bearer <token>` → `application/zip`, 272 KB for the
  sample (search sizes: median 310 KB, max 352 KB over 20 products at night). About **1.9 MB/h**. A bad token → 401;
  no token → 404.
- Zip entries: `...LI-2-LFL--FD--CHK-BODY--ARC-NC4E_..._0001.nc` (the flashes, 398 KB), `...CHK-TRAIL...0002.nc`
  (statistics only), `manifest.xml`, `EOPMetadata.xml`, quicklook PNG/JPG. Read the entry whose name contains
  `CHK-BODY`. (The entry names are long: do not extract them to disk under a deep folder; read them from the zip.)
- Sample: `tests/Samples/mtg_lfl_sample.zip` (product 2026-11-13 21:30:05–21:40:05 UTC).

**Layout of the BODY file** (NetCDF-4, all variables in the root group, no compression filters):

| Variable | Type | Packing | Meaning |
|---|---|---|---|
| `latitude`, `longitude` | int16 | `scale_factor` 0.0027 (float32), `add_offset` 0, `_FillValue` −32767 | degrees |
| `flash_time` | float64 | none | seconds since 2000-01-01 00:00:00 UTC |
| `radiance` | uint16 (`_Unsigned`) | scale 1, `_FillValue` 65535 | mW m⁻² sr⁻¹ (not energy) |
| `flash_filter_confidence` | uint8 | scale 0.004, `_FillValue` 255 | **0 = high confidence of a true flash, 1 = low** |
| also | | | `flash_duration` (ms), `flash_footprint`, `flash_id`, `number_of_events`, `number_of_groups`, `truncated_flashes` |

- Flashes are **not in time order** (1.2 % of steps go backwards). Times lie inside the product's period
  (21:30:03.4 to 21:40:04.4 for 21:30:05–21:40:05).
- `flash_filter_confidence`: the format spec (EUM/MTG/SPE/10/0452 v5C) defines it with the **opposite sense** to the
  event and group QA values (where 1 = high). The data agree with the spec: in the sample, 11,643 flashes have 0
  (median 11 groups, 42 events, radiance 167), 1,186 have 0.052, and **873 (6 %) have 1.0** (median 2 groups,
  5 events, radiance 17). The app and `dump_flashes.py --mtg` leave out flashes above 0.5: **12,829** flashes kept.
- The sample (night): latitude −29.3 to 43.8, longitude −78.9 to 67.5. 9,372 flashes lie west of 37.6°W
  (South America), which the overlap rule gives to GOES-East. MTG sees to about 79°W, so the 37.6°W boundary leaves
  no gap. About 80,000 flashes an hour over the full disc at this time.
- `tools/dump_flashes.py --mtg` (defaults now the real names) dumps the BODY file; `tests/Samples/mtg_lfl_sample.csv`
  holds the first 100 of the 12,829 kept flashes in file order (the `energy` column is radiance for MTG).

**PureHDF 2.2.0** reads every variable above (`short[]`, `double[]`, `ushort[]`, `byte[]`, float and short attributes),
with values matching h5py (throwaway console project outside the repo).

## 9. GIBS clouds (spec 5.6)

- GetCapabilities: `https://gibs.earthdata.nasa.gov/wms/epsg4326/best/wms.cgi?SERVICE=WMS&REQUEST=GetCapabilities&VERSION=1.3.0` = 2,577,571 bytes, 1.3 s.
- Geostationary IR layers (all with a 10 minute time step, `PT10M`, bounding box -180..180 / -90..90):

  | Layer | Newest time at 20:15 UTC | Coverage seen in the 4096x2048 image |
  | --- | --- | --- |
  | `GOES-East_ABI_Band13_Clean_Infrared` | 19:30 | lon -156.4 to +6.2 |
  | `GOES-West_ABI_Band13_Clean_Infrared` | 19:40 (blank at that time; 19:30 worked) | wraps across the date line |
  | `Himawari_AHI_Band13_Clean_Infrared` | 19:30 | wraps across the date line |

  Also present: `*_ABI_Air_Mass`, `*_ABI_GeoColor` (visible by day), `*_Dust`, `*_FireTemp`, `*_Band2_Red_Visible_1km`, `IMERG_Precipitation_Rate_30min`.
  There is **no Meteosat or other layer for Europe, Africa and the western Indian Ocean**, and no merged global IR layer.
- Measured: the union of the three IR images covers 71.8 percent of the map (81.2 percent area-weighted). The hole is lon about +6 to +60 at the equator, +3 to +67 at 45 degrees,
  and -4 to +76 at 64 degrees. The disks overlap and each has soft, banded edges. The IR layer is a **colour-enhanced palette** (rainbow over grey, alpha steps 0/64/128/191/255),
  not raw brightness, so "white where cold" would need a palette inversion. Each IR image is 3.6 to 4.7 MB (PNG with transparency), 3.3 to 4.0 s.
- Daily true-colour layers (`P1D`, global): `VIIRS_NOAA21_CorrectedReflectance_TrueColor` (to 2026-11-11), `VIIRS_NOAA20_...` (to 2026-11-11), `MODIS_Terra_...` and `MODIS_Aqua_...`.
  `VIIRS_SNPP_CorrectedReflectance_TrueColor` **stops at 2026-11-02** (stale). The `_Granule` variants are 6 minute pieces, not global.
- **Chosen layer: `VIIRS_NOAA21_CorrectedReflectance_TrueColor`, `TIME` = yesterday (UTC).** Why: it is global in one image, daily, current, and a complete day has
  only 1.0 percent black pixels between 70 N and 70 S (MODIS Terra: 4.8 percent). Compare today's date: at 20:15 UTC the image for `TIME=2026-11-11` had 43.7 percent black
  (swaths not yet done), so request the **previous UTC day** (or fall back to the previous day when the current one is partial). North of about 78 N is black in polar night in November.
  Faint vertical grey streaks between swaths remain (the thin gaps the spec expected).
- GetMap URL template (3.0 to 5.5 s, JPEG 2.0 MB, PNG would be 10.9 MB so use JPEG):
  `https://gibs.earthdata.nasa.gov/wms/epsg4326/best/wms.cgi?SERVICE=WMS&REQUEST=GetMap&VERSION=1.3.0&CRS=EPSG:4326&BBOX=-90,-180,90,180&WIDTH=4096&HEIGHT=2048&STYLES=&LAYERS=VIIRS_NOAA21_CorrectedReflectance_TrueColor&FORMAT=image/jpeg&TIME=<yyyy-MM-dd>`
  Note WMS 1.3.0 with `CRS=EPSG:4326` uses **lat,lon axis order** in `BBOX` (`-90,-180,90,180`). Without `TIME` the server returns the latest available time.
- Refresh: once a day is enough. Cloud alpha comes from brightness (as in the spec fallback); keep the brightness-keyed alpha with a floor so dark ocean stays transparent.
- Sample: `tests/Samples/gibs_viirs_noaa21_truecolor_4096.jpg` (2.0 MB, `TIME=2026-11-10`).

## 10. Static assets

- **NASA Blue Marble Next Generation with Topography and Bathymetry, 21600x10800 JPEG.**
  - The brief's host does not work: `https://eoimages.gsfc.nasa.gov/images/imagerecords/73000/73909/world.topo.bathy.200407.3x21600x10800.jpg` and even `https://eoimages.gsfc.nasa.gov/` gave **no HTTP response (curl timeout, exit 28)**.
  - Working URL, taken from the NASA page `https://visibleearth.nasa.gov/images/73909/december-blue-marble-next-generation-w-topography-and-bathymetry`
    (it redirects to a NASA Science page titled "Blue Marble: Next Generation with Topography and Bathymetry"):
    `https://assets.science.nasa.gov/content/dam/science/esd/eo/images/bmng/bmng-topography-bathymetry/july/world.topo.bathy.200407.3x21600x10800.jpg`
    -> HTTP 200, `image/jpeg`, **27,201,049 bytes (27.2 MB)**. A 5400x2700 version is at the same path with `3x5400x2700.jpg`.
  - The file is the **July** (200407) month, despite the page's URL saying "december". The folder name is `july`.
  - Licence: NASA imagery is generally not copyrighted (NASA Media Usage Guidelines); credit "NASA Earth Observatory (Blue Marble Next Generation, R. Stockli)". Not downloaded in full in this spike.
- **Natural Earth** (public domain, no attribution required, though it is polite to credit):
  - `https://raw.githubusercontent.com/nvkelso/natural-earth-vector/master/geojson/ne_50m_coastline.geojson` -> 200, 1,640,858 bytes.
  - `https://raw.githubusercontent.com/nvkelso/natural-earth-vector/master/geojson/ne_50m_admin_0_boundary_lines_land.geojson` -> 200, 760,189 bytes.
  - Served as `text/plain`. Pin a commit hash or tag in the final download URL if reproducibility matters.
  - Boundary updates (Plan 2b, the "Borders" feed): adopting a new Natural Earth release downloads about 6.2 MB
    (countries 3.08 MB, lines 0.76 MB, admin-1 2.33 MB, at the release's tag), once per release; the daily release
    check is a few KB.
- **Tectonic plate boundaries (Peter Bird's PB2002; Plan 2 Task 18).**
  - `https://raw.githubusercontent.com/fraxen/tectonicplates/master/GeoJSON/PB2002_steps.json` -> about 10.4 MB, 5,824 LineString features (about 34 coordinates each; 11 steps cross +-180).
  - Properties: `PLATEBOUND` (for example `AF-AN`, sometimes with a backslash such as `EU\AF`), `STEPCLASS` (SUB, OCB, CCB convergent; OSR, CRB divergent; OTF, CTF transform), `STEPLENGTH` (km), `SEQNUM`.
  - Summed `STEPLENGTH` by kind: convergent 91,921 km, divergent 94,806 km, transform 74,068 km. The committed asset (merged, simplified) measures within 0.3% of these.
  - Licence: Open Data Commons Attribution 1.0. Credit: Peter Bird (2003), An updated digital model of plate boundaries, G³ 4(3):1027; GIS data by Hugo Ahlenius, Nordpil.
  - `tools/prepare-assets.ps1` merges steps of one `PLATEBOUND` and kind into polylines when a step starts within 0.001 deg of the last point, cuts any jump across the date line, rounds to 3 decimals and simplifies at 0.01 deg: 1,586 polylines, 284 KB (`plate_boundaries.geojson`).

## 11. NOAA GFS air temperature (Temperature layer, Now)

Checked 2026-12-15. A weather model, not thermometer readings: the app says so on the card.

- Archive (public S3 bucket, no key; described at `https://registry.opendata.aws/noaa-gfs-bdp-pds/`):
  `https://noaa-gfs-bdp-pds.s3.amazonaws.com/gfs.YYYYMMDD/HH/atmos/gfs.tHHz.pgrb2.0p25.fFFF`, where `HH` is the run (00, 06,
  12 or 18 UTC) and `FFF` the hours after it. The same name with `.idx` is a text index (about 40 KB) with each record's
  first byte: `number:offset:d=YYYYMMDDHH:TMP:2 m above ground:7 hour fcst:`.
- The app reads the index, then only the `TMP:2 m above ground` record with a `Range` request: about 0.88 MB an hour, about
  22 MB a day with the indexes while the layer is on and live (a whole uncached week of replay: about 150 MB). A server that answers with the whole file is refused.
- Posting: the hour-6 file of the runs checked appeared 3 h 33 min to 3 h 50 min after the run started, so the map for now is a
  forecast usually 4 to 10 hours ahead. The app uses the newest posted run that started at or before the hour, at most 12
  hours before it; a file not posted yet is a 404, and the run before it is tried.
- Which hour: the whole hour nearest the time bar (half past rounds up), and while a replay plays the hours it
  covers in the next 10 seconds (10 at 3600x, at least 3). The feed runs at
  once when the layer is turned on or that hour changes, otherwise once a minute, and asks for nothing that is already saved.
- Kept in `cache\temperature` as `gfs_yyyyMMddHH.grib2` (the record as downloaded) for 7 days and 1 hour: about 150 MB when full.
  Older ones are deleted once an hour, also while the layer is off.
- Nothing is downloaded while the layer is off or the daily download limit is reached. All bytes count toward the limit.
- Format: GRIB2, 1440 x 721 points from 90°N 0°E running east then south, in kelvin, data template 5.3. Anything else is
  refused as a changed format, and a map with any value outside -110 to +75 °C as damaged.
- Sample: `tests/Samples/gfs_t2m.grib2`, the record valid 2026-12-15 19:00 UTC (12 UTC run, hour 7). Offline runs have this hour
  only.

## 12. NASA GISTEMP v4 (Temperature layer, Climate)

Checked 2026-12-15, also by the live test (`TemperatureLiveTests`, `Category=Network`) against the real servers.

- Map file: `https://data.giss.nasa.gov/pub/gistemp/gistemp1200_GHCNv4_ERSSTv5.nc.gz`, land and ocean, 25.9 MB gzipped (the
  live test counted 25,904,760 bytes), 57 MB unpacked. NetCDF classic (`CDF\x01`, which PureHDF cannot read, so the app has its
  own small reader). `tempanomaly` is int16 (time 1763, lat 90, lon 180), scale 0.01 K, fill 32767, latitudes −89 to 89 and
  longitudes −179 to 179 (cell centers), monthly from January 1880 to November 2026.
- Table of global means, used for the card's average and the graph (not worked out from our map):
  `https://data.giss.nasa.gov/gistemp/tabledata_v4/GLB.Ts+dSST.csv`, 13 KB.
- What it is: air temperature over land and sea ice (GHCN v4) and the temperature of the water's surface over open sea (ERSST
  v5), each as its difference from the 1951–1980 average. The two differences behave much alike, which is why NASA joins
  them. Late reports and corrections change earlier months, so NASA may revise recent ones. See
  https://data.giss.nasa.gov/gistemp/faq/.
- A square's yearly value is the mean of its months and needs at least 9 of 12 (otherwise gray). The year in progress is the
  mean of the months so far and needs at least three quarters of them; it is always labeled ("2026 so far (Jan–Nov)").
  Live check: our 2025 map averages +1.199 °C over the globe (cosine-of-latitude weights), NASA's table says +1.190 °C
  (the test allows 0.02 °C).
- Checking: the app asks at most once every 24 hours (counted from the last check that got an answer), the table first, in
  full, then, if the table can be read, the map with its saved ETag. Only a changed map file downloads again; if only the
  table changed, the saved maps stay and the means are updated. Nothing new is asked for while the Climate view is not open
  or the daily limit is reached; a map download that has begun is finished and kept (at most 60 minutes). All bytes count
  toward the limit. The first download is about 26 MB, shown on the card as "Downloading NASA's record: n of about 26 MB".
- A map file that cannot be used (it cannot be read, or has fewer complete years or an older newest month than the saved
  record) is noted with its ETag in `climate_refused.txt`. Later checks send both ETags in one `If-None-Match` list, so that
  file is never downloaded again, also after a restart; the ETag of the 304 answer says which of the two files NASA has.
  Without an ETag the next download is a day later. With nothing saved, the app asks every hour while Climate is open, which
  costs the 13 KB table. Another version of the app ignores the note, as it may be able to read the file.
- Kept in `cache\climate\climate.bin` (about 6 MB): only the yearly maps computed from NASA's file, gzip, written under a
  temporary name and renamed; the time of the last check is in `climate_checked.txt`. The raw file is never kept. A damaged or
  unknown file is deleted and fetched again, never drawn. NASA recalculates the whole record each month, so a new file
  replaces every year.
- Citation (About window, `THIRD-PARTY-NOTICES.txt`): "GISTEMP Team, YYYY: GISS Surface Temperature Analysis (GISTEMP),
  version 4. NASA Goddard Institute for Space Studies. Dataset accessed YYYY-MM-DD at https://data.giss.nasa.gov/gistemp/.",
  with the date the saved maps were last changed (the year is that date's), and Lenssen, N., et al., 2024: A GISTEMPv4
  observational uncertainty ensemble. J. Geophys. Res. Atmos., 129(17), e2023JD040179, doi:10.1029/2023JD040179.
- Samples: `tests/Samples/gistemp_sample.nc.gz` (the same file cut down to the years 1880, 1881, 2025 and 2026 to November) and
  `gistemp_global.csv` (NASA's whole table). Offline runs serve these for both URLs, so the record has four years.

## 13. Volcanoes (Volcanoes layer)

- Weekly Volcanic Activity Report (Smithsonian Institution Global Volcanism Program and USGS): `https://volcano.si.edu/news/WeeklyVolcanoRSS.xml`, read every 3 hours. RSS, ISO-8859-1 (declared in its XML header). Gives, for the week, each volcano with its number, name, country, whether the activity is new or continuing, and the report text. The feed is updated about weekly and can lag the Smithsonian's website by weeks. Terms: free for personal, educational and other non-commercial use with credit; commercial use needs the Smithsonian's written permission.
- USGS elevated volcanoes: `https://volcanoes.usgs.gov/hans-public/api/volcano/getElevatedVolcanoes`, read every 30 minutes. JSON; gives each US volcano above normal with its alert level, aviation color code and the time the notice was sent. An empty list means none above normal. The whole list must be readable: one entry without a volcano number (a string or a number) or a notice time ("yyyy-MM-dd HH:mm:ss" or ISO 8601; UTC unless an offset is given) makes the check fail rather than under-count. Public domain.
- Bundled list: `src/EarthWatch3D.Core/Volcanoes/holocene-volcanoes.csv`, the Global Volcanism Program's Holocene volcanoes (number, name, country, latitude, longitude), used to place and name each volcano. It is rebuilt by hand with `tools/make-volcano-list.py` (the version and release date are passed in; see its header). Smithsonian data under the terms above; not covered by the app's MIT license.
- Saved separately from the event cache (`volcanoes.json`) so an older time on the time bar shows the report in force then (the newest week is never dropped, however old), and the alerts only if a check confirmed them within the hour before; otherwise the card says the alerts were not checked at that time.

## Spec impact

Differences from spec section 5. The spec has **not** been edited; the controller decides.

1. **5.7 GLM variables.** `flash_lat` and `flash_lon` are plain float32 (no `scale_factor`/`add_offset`). Only `flash_energy` and `flash_time_offset_of_first_event` are packed (uint16 via `_Unsigned`, with scale and offset). The reader must read those two as `ushort`.
2. **5.7 GLM time.** Flash times can fall up to about 1.15 s before the file's start time; a file is not a clean 20 s window. Dedup by time and position.
3. **5.7 data volume (spec 12.1).** Measured GOES-19 = 71.6 MB/h and GOES-18 = 30.2 MB/h (G19 ranged 39 to 72 MB/h over five sampled hours): about 2.4 GB/day for both, consistent with the 2 to 3 GB/day estimate. With "only download what is in view" each satellite alone is 0.7 to 1.7 GB/day.
4. **5.7 PureHDF.** Works on the real file with built-in shuffle and deflate, no filter package. No change needed. The package version to pin is 2.2.0.
5. **5.6 clouds.** The preferred option (a geostationary IR composite) is not available as a global layer: GIBS only has separate GOES-East, GOES-West and Himawari layers, with a hole over Europe, Africa and the western Indian Ocean (about 19 percent of the globe by area), and they are colour palettes, not brightness. The fallback is used: `VIIRS_NOAA21_CorrectedReflectance_TrueColor` daily, requested for the **previous UTC day** (the current day is partial). Spec 5.6 should say this, and that the VIIRS SNPP layer is stale.
6. **5.2 GDACS geometry endpoint (the verify item).** It is the event's `properties.url.geometry` link (`/gdacsapi/api/polygons/getgeometry?eventtype=TC&eventid=..&episodeid=..`). Roles are in `properties.Class` (`Point_Centroid`, `Line_Line_<n>`, `Point_Polygon_Point_<n>`, `Poly_Cones`, `Poly_Green|Orange|Red`). `iscurrent` is a string.
7. **5.3 NHC.** `CurrentStorms.json` structure is as hoped, with direct `forecastTrack.kmzFile` and `trackCone.kmzFile` links. But NHC KMZ longitudes are **not wrapped to +-180** (cone reached 192.6, track -181.6), so the KML reader needs longitude normalisation. Name matching with GDACS must tolerate the `-26` year suffix (`Pena` vs `PENA-26`).
8. **5.4 NWS.** History and paging work as assumed (`pagination.next` cursor URLs, 500 per page). But 94 to 98 percent of alerts have no geometry, so the zone path is the main path, and the 24 h startup history is about 1,100 alerts in 4 pages (roughly 5 MB, estimated) and could be more on a stormy day. The `/alerts/active` response has no paging.
9. **5.1 USGS.** Matches the spec. (Note only: `time` and `updated` are epoch milliseconds.)
10. **5.5 EONET.** Matches the spec (point fixes in a `geometry` list, `closed` null while open). Worth noting it is slow (3 to 4 s) and all events here are JTWC-sourced.
11. **MTG (5.7, 12.2).** Verified 2026-11-13 (section 8): 10-minute zipped products, public about 37 s after each period, ~1.9 MB/h. Flashes are 0.6 to 10.7 min old on arrival, so the legend shows the MTG age and MTG is not called live. Flashes with `flash_filter_confidence` above 0.5 are left out.
12. **Blue Marble asset.** The `eoimages.gsfc.nasa.gov` URL in the plan does not respond; use `assets.science.nasa.gov/.../july/world.topo.bathy.200407.3x21600x10800.jpg` (27.2 MB). The image is the July month.
