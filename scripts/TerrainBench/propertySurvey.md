# Checking ground observations inside study properties

Use the [USGS 3DEP consolidated survey checkpoints, version 2](https://doi.org/10.5066/P13NOW9E).
Keep the original ZIP under the ignored local artifacts/ground directory. With the field study inputs present, run the following from the repository root.

```powershell
dotnet restore scripts/TerrainBench/TerrainBench.csproj --locked-mode
dotnet run --project scripts/TerrainBench -c Release --no-restore -- survey
node scripts/TerrainBench/field.mjs
```

The reader is specific to this archive's SHA-256 and FileGDB layout. It checks all 145,299 rows.
The spatial index finds candidates. Strict polygon containment excludes holes and boundaries.
The study uses the NAD83 projection without epoch adjustment. For each match the original
NAD83(2011) UTM coordinates must agree within 0.01 meter on each axis and fall inside the
property. The reported elevation uses the updated NAVD88 attribute. The original height
is retained for comparison. Dates refer to projects and may differ from occupation dates.

Optional local evidence used in the study includes the hash-bound original project QC
table (original044.dbf, from the control shapefiles linked by the archive source catalog),
survey-dates.json keyed by study code with the exact DEM tile URL and begin and end dates
from USGS tile metadata, and marks.json with NOAA NGS datasheet query results by tract.
The QC pair has its own vertical realization. Keep it separate from the consolidated
observations. A monument alone does not establish adjacent ground elevation.

The dashboard reports model or DEM elevation minus survey elevation, in inches.
The comparison uses bilinear interpolation within four supported cell centers. It does
not evaluate an exported triangle at the observation. A missing corner prevents a
score. Closely spaced observations share terrain information. Survey uncertainty,
geoid differences, land cover and elapsed time limit the interpretation. Do not
extrapolate a confidence interval from the matched properties to the portfolio.

## Nationwide survey-first collection

Run from the repository root. Keep all inputs and generated data local. The
survey ZIP and its accompanying Sources CSV go in artifacts/ground. The
state grouping uses [PublicaMundi state outlines](https://raw.githubusercontent.com/PublicaMundi/MappingAPI/master/data/geojson/us-states.json)
saved there as states.json. These approximate outlines only group results.
The local acquisition scripts use proj4 2.19.10 in artifacts/ground for
coordinate projection and geotiff 2.1.3 in artifacts/field for window reads.
Both are JavaScript research tools. Neither ships with the add-in.

```powershell
dotnet run --project scripts/TerrainBench -c Release --no-restore -- candidates
node scripts/TerrainBench/nationalFetch.mjs
node scripts/TerrainBench/nationalDates.mjs
dotnet run --project scripts/TerrainBench -c Release --no-build -- national
node scripts/TerrainBench/nationalReport.mjs
node scripts/TerrainBench/field.mjs
```

The two acquisition scripts contact USGS. The remaining steps are offline.
Retain national/*.json and windows.json to reproduce the exact captured
tiles and failed attempts. The first pass targets five samples per state
and cover group. Thirty groups in deterministic order get one more slot.
The 0.05 degree cell limit spreads observations. This is a stratified
benchmark with no population weights. Project ID modulo five separates
the comparison set. This is a retrospective split, not a blind trial.

Optional national-review.json maps survey project numbers to short
reference-review reasons. The report keeps every result and shows a
second summary excluding all readings from flagged projects. The local
review flags cover possible feet versus meter inconsistencies and a
common vertical offset. No height is adjusted. Project dates and tile
metadata describe collection periods, not observed change at a point.
Archive records may overlap earlier studies. Do not pool sample counts.

## Paired source trials

The local study also uses laz-perf 0.0.7 in artifacts/ground. Its WebAssembly
decoder reads compressed LAS point records outside Revit. No product dependency
changes. From the repository root, run the following for fresh public data.

```powershell
node scripts/TerrainBench/sourceCapture.mjs tiles
node scripts/TerrainBench/sourceCapture.mjs lidar
node scripts/TerrainBench/nationalReport.mjs
```

The last command alone replays local alternates.json and returns/*.json.
The optional reference-audit.json is keyed by survey record with the original
numeric value (raw), source description (basis), and horizontal separation
in meters (distance). A source-field reading without an original table match
is labeled unmatched. The audit never replaces the archive height.

The tile trial probes two USGS naming conventions in the survey project
for the original tile. Unavailable, failed and incompatible lookups do not
constitute proof of no alternative. Survey project matching is a retrospective
test. The lidar trial uses [public USGS EPT data](https://registry.opendata.aws/usgs-lidar/).
Project names and bounding boxes identify potential overlaps. One observation
per project is selected by archive order, stratified by cover and project split.
Horizontal distances approximate ground meters using local Web Mercator scale.
Class 2 returns exclude withheld points. The tests assume meter Z and do not
establish vertical datum equivalence. The grid and lidar can share an acquisition.
Treat each comparison as paired against survey, never as new independent sites.

## Date-aware comparisons and vertical references

Refresh candidates and nationalDates before nationalReport to populate original
survey reference fields and both sets of tile metadata. The archive reader
checks the pinned file layout. The unit belongs to the original survey height.
The updated archive height is already in meters. The dashboard checks the
original unit against its EPSG code and records the original geoid model.
The USGS tile declaration establishes the published grid reference only.
It cannot settle a conflicting individual record.

The historical rule minimizes days from the survey project date to the
collection interval. The latest rule switches only to a strictly later,
nonoverlapping interval. Neither uses measured residuals. They apply only
to the study, where both tiles have already passed the grid checks.
A missing geoid, unresolved project conflict, unconfirmed elevation reference
or incomplete alternative metadata sends the choice to review. Keep the
unfiltered results visible. The supplied survey project date is a proxy
for observation time. A historical comparison cannot validate current grade.

## Present-day inventory replay

From the repository root, run the following after the nationwide capture.
The first command queries The National Map and USGS elevation tiles. The
other commands replay the local inventory offline.

```powershell
node scripts/TerrainBench/presentCapture.mjs
node scripts/TerrainBench/nationalReport.mjs
node scripts/TerrainBench/checkPresent.mjs
```

This is a benchmark choice for existing 65 by 65 windows. The catalog search
covers the observation coordinate. It considers single tiles on the original
grid, without stitching, reprojection or filling missing terrain. The capture
reuses existing source samples and tile metadata by URL. It reads the entire
window for additional tiles. The date shown is the catalog check in UTC.
USGS catalog records without a download link cannot be scored.

A window qualifies when all 4,225 heights are present, the vertical reference
is supported, the grid aligns within 0.001 meter and the collection interval
is valid. Select a unique complete source when its earliest possible date is
later than every other qualifying end date. Overlap among the latest candidates
leaves the choice open. Keep survey reference concerns and read failures visible.
A sole complete tile establishes coverage only. The difference map compares
elevations in grid order. Its signed differences include source processing
and registration effects. Survey errors are evaluated only after selection.

The independent replay checks every decision by pairwise interval comparisons,
recalculates map peaks and percentiles, and resamples switched observations
using grid-wide interpolation weights. The selector has no access to survey
errors. It does not establish current ground truth.

### Has land cover changed since collection?

After the nationwide and present-day captures, run these from the repository root.

```powershell
node scripts/TerrainBench/coverCapture.mjs
node scripts/TerrainBench/nationalReport.mjs
node scripts/TerrainBench/checkPresent.mjs
node --test scripts/TerrainBench/*.test.mjs
```

Only the first command reads the network. It resumes missing annual extracts
in the ignored artifacts/ground/cover folder. The source is [10m Annual Land
Use Land Cover (9-class)](https://registry.opendata.aws/io-lulc/) from
Impact Observatory, Microsoft and Esri, derived from ESA Sentinel-2 imagery,
[CC BY 4.0](https://creativecommons.org/licenses/by/4.0/). Accessed December
2026. The registry description ends in 2024. The public bucket also returned
2025 rasters with the same grid. The dashboard crops and recolors the data.

Use land cover pixel centers inside each terrain window. For windows spanning
a different UTM zone from their source tile, transform the footprint and each
terrain sample center into the imagery zone. This is approximate registration
around the same geographic point, with no survey-grade datum correction.
Compare the first complete calendar year after the terrain collection ends
(2017 at the earliest) with 2025. Exclude missing, snow and cloud labels.
Mark cells newly classified as built or bare. Repeated labels must be
consecutive, and clusters require a shared edge and the same final class.
All signals remain available because requiring wider patches drops small sites.

For the persistence experiment use a common 2017 baseline across all windows.
Count only observations with a usable next-year label. The two-neighbor
and three-neighbor rows require the center and each neighbor to repeat.
The three-year row extends the center only. Earlier trials pool 2018-2023.
The 2024 to 2025 replay is a temporal comparison on the same sites. It is
neither an independent survey nor a blind estimate of future performance.

For the separate terrain check use only full calendar years strictly between
two nonoverlapping elevation acquisitions. Within each land cover footprint
take the median absolute elevation difference in inches using the dashboard's
hundredth-inch difference grid. Compare transitions with cells having the
same usable class at both endpoints in the same window. Pooled summaries
weight cells equally. Window counts give each site one vote. Changes in
classification, processing and alignment can all produce differences.
No screen result modifies terrain heights, source eligibility or survey scores.
