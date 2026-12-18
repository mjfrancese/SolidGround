# Revit 2027 runtime evidence for SolidGround 0.2.1

Recorded 2026-12-17. This note rechecks the findings listed in
`docs/verification/revit-0.2.0-runtime-evidence.md` ("Findings not fixed in 0.2.0") plus the issues raised
in the 0.2.0 release notes. Every changed behavior also has an offline or local WPF test.

## Build and method

- Host: Revit 2027.4 (Education), Windows 11. A separate Revit 2026 session on the same machine was left
  untouched.
- Build: the 0.2.1 release candidate from this branch, signed with the project certificate and deployed with
  `Deploy-RevitAddIn.ps1 -AllowOtherRevitVersions`. A second deploy carried the step-text fix below.
- Revit was driven through Windows UI Automation and window messages only, using a disposable copy of the
  default Revit 2027 imperial template that was never saved. No inspector add-in was used.
- Data: live USGS 1 m fetches at the public example site and the synthetic example-site parcel fixture as
  the local parcel file. The per-user settings file was backed up first and restored byte for byte afterward.

## Findings

| # | 0.2.0 finding | 0.2.1 change | Live result |
| --- | --- | --- | --- |
| 1 | Enum member names shown as labels | One label table (`DialogDisplayText`) for every choice and the Review summary | Passed. Location type items read "Street address", "Latitude and longitude", "Bounding box", "Point and radius", "Local polygon (GeoJSON or WKT)". Review reads "Live USGS 1 m · 15,000 points · U.S. survey foot". |
| 2 | Record dumps as UI Automation item names | The shared list and combo item style names each item by its visible text | Passed. Parcel item "Parcel SYNTHETIC-PARCELNUMB-001, contains the location", location item "41.591194, -93.603806", Level items "Level 1"/"Level 2", type item "Toposolid 1". |
| 3 | Settings error hidden from screen readers | The fixed name "Settings error status" is gone; the error is an assertive live region that raises its event when the text changes | Passed. An invalid point budget exposed a Text element named "Maximum terrain points must be a positive whole number."; no element is named "Settings error status". |
| 4 | Tax-map disclaimer for a bounding box | The sentence appears only for a parcel from a parcel source; a local polygon gets its own sentence; a box or radius gets none | Passed. Bounding-box Review had no "cadastral" text; the parcel Review showed it. |
| 5 | "does not create a property line" for a polygon | The text now says a box or radius creates no property line and a local polygon creates one | Passed. Text read as changed. |
| 6 | Rejected session key named the environment variable | The key records whether it came from the environment or the session, and the message names that | Passed. With a deliberately invalid synthetic session key: "Verify the OpenTopography session key entered for this session is current…", with the key shown as `[REDACTED]`. The session key was cleared afterward. |
| 7 | Fetch envelope about 0.2 km² for a 1,600 m² parcel | UTM candidates that cannot represent the parcel are left out (see below) | Passed. The estimate fell to 12,100 m² (the 110 m minimum). The logged request box is about 110 m by 110 m. The creation retained 1,600 of 1,600 points with 0 uncovered and 0 missing; 10,499 grid cells were excluded, against 207,980 in 0.2.0. |
| 8 | Settings with a UTF-8 byte-order mark could not be reloaded for Reapply draft | The Settings loader skips a leading UTF-8 byte-order mark | Passed. The file was rewritten with Windows PowerShell 5.1 `Set-Content -Encoding UTF8`, which adds the mark. Save was then refused as a competing change, and Reapply draft plus confirmation saved the draft (13,000 points) without a mark. |
| 9 | Eight "slightly off axis" warnings per creation | No code change: benign, explained below | Reproduced. The parcel run reported 8 warnings, and the bounding-box run reported none. |
| 10 | One run's export overwrote another's in the shared exports folder | Each run's export and placement files are named `<baseName>-<UTC time>`, for example `terrain-20261218T040447Z` | Passed. A parcel run and a later bounding-box run in the same model wrote two separate sets of three files; the first set was unchanged. |

Also fixed: the Create dialog's step text was hidden behind the fixed name "Current stage", the same defect as
finding 3. It is now read as its own text ("Location, step 1 of 3"), checked live after a second deploy.

## Finding 7: why the envelope was large

`ParcelFetchEnvelopePlanner` unions a projected terrain buffer for each supported NAD83 UTM candidate, zones
10N through 19N, because the grid CRS is unknown before the fetch. ProjNet's transverse Mercator loses accuracy
far from a zone's central meridian. At the example site, a parcel corner projected into a zone and back missed by
796 m (zone 10), 79 m (11), 4.4 m (12), 8.4 m (18) and 130 m (19), but at most 0.2 m in zones 13 through 17.
Those wrong inverse samples stretched the request to about 999 m by 204 m.

A candidate is now used only if every parcel vertex returns within 0.5 m (half the 1 m grid pitch). A grid
delivered in a left-out zone could not place this parcel correctly anyway, and the post-grid coverage guard
still rejects any grid that does not cover the terrain extent. A parcel no supported zone can represent is
rejected before any request.

## Finding 9: why the off-axis warnings are benign

The synthetic parcel is a 40 m square drawn exactly along the UTM grid. Its stored latitude and longitude are
rounded, so in the grid CRS (EPSG:26915) its edges sit 0.000006 to 0.0001 degrees off the axes. Revit warns about
any sketch line that is almost, but not exactly, on an axis. That gives one warning per edge: four for the
property-line sketch and four for the toposolid sketch, all in the one creation transaction. The creation
preprocessor already dismisses warnings and reports their count, so nothing is blocked. The geometry is correct:
source-grid reconstruction was 0 cm and the Revit mesh agreed within 0.0004 in.

Straightening the lines would change the legal boundary. `docs/architecture/native-site-drawings.md` records
the standing decision to keep original bearings and report the warnings. In that note's 509-site study, the
88 affected sites were exactly those with an edge less than 0.2 degrees (but more than zero) away from a
multiple of 45 degrees.

## Not run, or left as is

- Keyboard-only and screen-reader passes were not run. The accessibility results above are UI Automation
  state, not a screen reader's speech.
- Back from a bounding-box Review lands on an empty Parcel step; a second Back reaches Location. This predates
  0.2.1 and was left unchanged.
- The parcel list's "Nearby distance: 0.0 ft" for a containing parcel (#36) is unchanged.
