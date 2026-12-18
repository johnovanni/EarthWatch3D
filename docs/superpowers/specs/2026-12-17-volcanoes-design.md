# Volcanoes on the globe: what is erupting now

Status: draft for the owner's review, 2026-12-17.

Built 2026-12-17; this text was updated to match the build.

## 1. What and why

The owner asked whether volcanic activity can be shown on the globe, and chose a layer about **what is erupting now**
(not a reference map of every volcano). It answers, at a glance: which volcanoes are active this week, which of those
started erupting this week, and which US volcanoes have a raised official alert.

The owner is hard of hearing and reads everything on screen; accuracy matters most. So the layer always says how old
its information is, and says plainly when it could not check for newer information.

Goals:
- Show this week's erupting volcanoes worldwide, marking new activity apart from continuing activity.
- Show the official USGS alert level of US volcanoes that are above normal.
- One click gives the week's summary in words, its source, and a link to the full report.

Non-goals: every volcano in the world (a later option, see §12); ash clouds; satellite hot spots; eruption history.

Anti-goals (a failure even if it works): a marker that looks like an earthquake, storm or lightning (see the UX review
of 2026-12-17: colors already repeat across layers, so the shape must do the work); a report shown as current when it is
weeks old without saying so; text changed from what the source said.

## 2. Decisions

| Decision | By | Notes |
| --- | --- | --- |
| The layer is about what is erupting now | Owner, 2026-12-17 | "What's erupting now" |
| Sources: Smithsonian/USGS Weekly Volcanic Activity Report + USGS volcano alerts (HANS) | Owner, 2026-12-17 | Chosen over NASA EONET and GDACS (§13) |
| Markers are triangles, a shape no other layer uses | R. Claude | From the UX review |
| Off by default | R. Claude | Keeps the opening view as calm as it is now |
| Text from the source is shown as sent | R. Claude | Including the source's own "?" for a lost apostrophe (§5) |
| An old report keeps its markers; its age is said in words | R. Claude | Builder check; §3 |
| USGS wording: "notice sent", never "since" | R. Claude | Builder check; the list has no change time |
| US alert-only volcano: triangle outlined in the alert color | R. Claude | Builder check; not the "continuing" look |
| Stale USGS rings removed after 24 hours without a check | R. Claude | Builder check; §9 |
| One marker per volcano, position from the bundled list | R. Claude | Builder check; §4 |

## 3. The button, the markers and the card

**Button**: "Volcanoes" in the layer strip, between EONET storms and Lightning, with a small volcano (triangle) icon.
Its tooltip is the layer's key (as the other layers have): the shapes, the USGS colors, the sources, and the report's
dates. `--layers volcanoes` turns it on for diagnostics.

**Markers** (drawn on the overlay canvas at a constant screen size at any zoom, about the size of the quake discs of M5):
- A volcano in the newest weekly report: a **triangle pointing up**. **Filled white** for "New Eruptive Activity", **white
  outline with a dark interior** for "Continuing Eruptive Activity". A thin dark edge keeps it visible over clouds and
  bright land.
- A US volcano with a raised USGS alert: a **ring around the triangle** in the USGS aviation color code (yellow,
  orange or red), independent of the alert level (the level is in words on the card and in the hover). If it is not in the newest weekly report, its triangle is **outlined in the alert color** (no white), so it
  cannot be mistaken for a white-outlined "continuing" one.
- An old report changes nothing on the markers: they are the newest information there is. Its age is said in words
  instead (the card, every hover and the details panel name the report's dates).
- Labels: the volcano's name next to each **new** one only (about 0–5 a week), so the globe does not fill with text.
  Every marker shows its name on hover.

**Hover**: "Sakurajima (Aira), Japan · Continuing eruptive activity · report for 26 Nov–2 Dec 2026", and for a US
volcano also "USGS: WATCH / ORANGE (notice sent 11 Dec 2026)". The USGS list gives when the notice was sent, not when
the level changed, so the app never says "since".

**Click** (the details panel, as for quakes and storms): name, country, the report's title and dates, the summary in
plain text (paragraphs kept), its "Source:" line, and links to the Smithsonian volcano page and (US) the USGS notice.

**Card**: a small card while the layer is on, at the bottom left (stacked above the Temperature card when both are on):
- "Volcanoes", then "Weekly report for 26 Nov–2 Dec 2026" and (a separate line, so it does not wrap on the 350 px card) "Smithsonian / USGS".
- "US alerts: 1 Watch, 2 Advisory" (or "No US volcano above normal").
- When the newest report is more than 10 days old: "The Smithsonian's feed has no newer report yet; their website may have one."
- When a source could not be checked: "Could not check for a newer report since 14:05 UTC. Still trying."

## 4. Data

### Weekly report (verified 2026-12-17)
- `https://volcano.si.edu/news/WeeklyVolcanoRSS.xml`, RSS 2.0, **ISO-8859-1** (declared in the XML header), about 30 KB.
- One `<item>` per volcano (23 on 2026-12-17):
  - `<title>`: `Name (Country) - Report for 26 November-2 December 2026 - New Eruptive Activity` (or `Continuing
    Eruptive Activity`). Parse name, country, the report's date range and the kind; keep the whole title for display.
  - `<description>`: HTML-encoded paragraphs, the last one `Source: ...`.
  - `<guid>`: `https://volcano.si.edu/reports_weekly.cfm#vn_282080`: the Smithsonian volcano number (vnum).
  - `<pubDate>` (RFC 822) and `<georss:point>` (`lat lon`).
- **One report per fetch** (verified: all 23 items share the date range 26 November–2 December 2026 and one pubDate). A
  saved report is keyed by that date range. Items with another range in the same fetch (not seen) are logged and left out.
- Checked every 3 hours (it changes once a week). The newest report seen on 2026-12-17 covered 26 Nov–2 Dec: it can
  lag by two weeks, which is why the card names the dates.

### USGS alerts (verified 2026-12-17)
- `https://volcanoes.usgs.gov/hans-public/api/volcano/getElevatedVolcanoes`, JSON array (3 on 2026-12-17: Great Sitkin
  WATCH/ORANGE, Kilauea ADVISORY/YELLOW, Ahyi Seamount ADVISORY/YELLOW). Fields used: `volcano_name`, `vnum`,
  `alert_level`, `color_code`, `sent_utc`, `notice_url`. **No coordinates.**
- Each successful check is saved as a snapshot when it differs from the one before; an empty list is a snapshot too
  (it means no US volcano is above normal), so "none above normal" and "nothing saved yet" stay different.
- Checked every 30 minutes. USGS says these endpoints are not fully documented and may change: a changed format is a
  failure the card reports (§9), never a crash.

### Volcano positions
- The USGS list has no positions, so the app ships Smithsonian's Holocene volcano list (1,209 volcanoes on 2026-12-17)
  as a small bundled file with vnum, name, country, latitude and longitude only, read by vnum. Taken from the GVP WFS
  layer `GVP-VOTW:Smithsonian_VOTW_Holocene_Volcanoes` (verified: fields `Volcano_Number`, `Volcano_Name`, `Country`,
  `Latitude`, `Longitude`) by a script in `tools/`. The layer does not carry the database version, so the script takes it
  as an argument (read from the GVP site at the time) and writes it and the download date in the file's header.
- **One marker per vnum.** A volcano in both sources is one triangle with its ring. Its position comes from the bundled
  list; the report's `georss:point` is used only for a vnum not in the list (Great Sitkin: both give 52.076, −176.13).
- A USGS volcano whose vnum is not in the bundled list is logged and not drawn (not guessed).

## 5. Text

- Decode the report as ISO-8859-1. HTML in the description becomes plain text (paragraphs kept, entities decoded).
- The feed's format cannot hold curly quotes, so the Smithsonian sends a literal "?" in their place (seen: "Aira
  Caldera?s Sakurajima volcano"). The app shows the text **as sent**: it does not guess at characters. The details
  panel's link opens the full report, which has them right.
- App wording follows US spelling; source text is never respelled.

## 6. Time and replay

- Live: the newest report and the current USGS alerts.
- Each report and each USGS alert change is saved in the event cache as it arrives (reports for 8 weeks; alert changes
  for 8 days, beyond the 7-day replay). Bump the event cache's SchemaVersion.
- In replay: the newest saved report published at or before the display time, and each US volcano's alert as of the
  display time. The newest report is never pruned. US alerts are shown only where a check confirmed them within the
  hour before; otherwise the card says "US alerts not checked at this time (the app was not running or could not reach
  USGS)." Before the first saved one, the card says "No volcano report saved from before this time" (and the
  same for US alerts) instead of showing today's.

## 7. Status dots and credits

- Two status dots: "Volcano reports" and "USGS volcanoes", like the other sources.
- About gains the credits: "Weekly Volcanic Activity Report, Smithsonian Institution and US Geological Survey",
  "Volcano alerts: US Geological Survey Volcano Hazards Program (public domain)", and for the bundled list the GVP
  citation with its version and download date, e.g. "Global Volcanism Program, 2026. Volcanoes of the World (v. 5.4.1;
  15 Nov 2026). Distributed by Smithsonian Institution, compiled by Venzke, E. https://doi.org/10.5479/si.GVP.VOTW5-2026.5.4".
- **Terms**: the Smithsonian allows personal, educational and other non-commercial use with credit; commercial use needs
  their written permission. EarthWatch3D is free; **selling it later would need that permission** (or dropping the
  Smithsonian parts). The README's data section says so, and says the bundled volcano list is Smithsonian data under
  their terms, not covered by the app's MIT license.

## 8. Data use

About 30 KB every 3 hours and 2 KB every 30 minutes: under 1 MB a day. Counted by the download meter like every feed.

## 9. Failures

- No answer, an error, or a changed format: keep showing the saved data, the dot turns yellow then red, and the card says
  what could not be checked and since when. Never a crash or an empty layer without words.
- A report item that cannot be read (no position, a title in another form) is logged and skipped; the rest are shown.
- A USGS entry that cannot be read (for example an unknown vnum) makes the whole check fail: the alerts go Stale, then
  Unknown after 24 hours, as below.
- An unknown USGS alert level or color is shown as text, with a gray ring.
- USGS alerts are safety information, so stale ones are not kept as if current: while checks fail, the hover and the card
  say "US alerts as of 14:05 UTC; could not check since". After 24 hours without a successful check the rings are
  removed and the card says "US volcano alerts unknown: could not check since …".

## 10. Offline samples and diagnostics

- Add a saved copy of both sources to `tests/Samples` (the 2026-12-17 copies) and serve them in `--offline-samples`.
- Add a snapshot scene with the layer on over the Western Pacific (Japan, Indonesia, Vanuatu, Tonga) and one over Alaska
  (Great Sitkin with its ring).

## 11. Tests and checks

- Reader: the 2026-12-17 sample gives 23 volcanoes with names, countries, kinds, dates, vnums and positions; the "?" is
  kept; HTML becomes paragraphs; one damaged item is skipped and the rest read.
- USGS reader: the sample gives 3 alerts; positions come from the bundled list; an entry that cannot be read (an unknown vnum) fails the whole check (Stale, then Unknown after 24 h).
- Replay: the report and alert shown at a display time are those in force then; before the first, the card's message.
- Card wording for: normal, old report, failed check, no US alerts.
- Pictures drawn by the app for the two scenes, checked by eye: triangles readable over day, night, clouds and the
  Temperature colors; labels for new eruptions only.

## 12. Not included (possible later)

- A "show all volcanoes" switch (the bundled list makes this easy: faint small triangles).
- Ash cloud outlines (Volcanic Ash Advisory Centers) and satellite hot spots (NASA FIRMS, MIROVA).

## 13. Approaches considered

1. **Smithsonian weekly report + USGS alerts (chosen).** The only source that says what happened and whether it is new;
   its own dates make the age plain. Needs a new reader and a bundled position list for USGS.
2. **NASA EONET volcanoes + USGS.** Least work (the app reads EONET already), but each event is only a name, a date and
   a link, and events stay open long after the last report (39 open on 2026-12-17, some from October).
3. **GDACS eruptions.** Lists only eruptions that may affect people (23 back to September); colors rate impact on people,
   not the eruption.

## 14. Left to the builder

- The icon; exact marker sizes and edge widths (checked in pictures).
- Where the reader and store live, following the existing feeds.
- The card's exact spacing, as long as nothing it shows is hidden by another card.

## 15. Effect on the shared libraries

None expected. If GlobeCore or AstroCore needs anything, it must be additive; anything else stops for the owner.
