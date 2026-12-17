# Comparison benchmark

This is the append-only, offline comparison yardstick introduced for Issues #45 and #54. It never fetches data: the reference files remain under git-ignored `artifacts/comparison-reference/`, and a score requires an explicit local invocation.

## Method

`score` triangulates the supplied surface and measures every valid reference-grid cell with barycentric interpolation. It reports maximum absolute and RMS vertical residual, measured cells, and every coverage gap. NODATA cells are not values. A triangle is eligible only when its entire area is covered by the union of valid clipped-cell footprints and all of its vertices belong to one connected support component. This blocks NTS Delaunay's convex-hull bridge across a hole, concavity, or disconnected island.

Scores name one exact report unit: metre = exactly 1 m; U.S. survey foot = exactly 1200/3937 m; international foot = exactly 0.3048 m. A SolidGround bundle is reconstructed through its local frame before scoring. An external `x,y,z` CSV must declare `EPSG`, axis order, horizontal unit, and vertical unit. Its CRS must presently match the reference exactly; the scorer rejects a projected mismatch because Core's managed transform contract does not claim arbitrary projected-to-projected support. A declared vertical-datum mismatch is rejected. An omitted external vertical datum is permitted only as a score-as-is result labeled `undeclared and not aligned`.

## 2026-09-30 initial scorecard

Reference acquisition: `2026-09-30T19:58:50.957Z`; public example site only. No location name, credential, or request URL is recorded here. `reference.asc` SHA-256 `F5D71C8D496628144626BF3588C107D55EFEA5E8476404BB82BD36A5103BD3D5`; `reference.prj` SHA-256 `9423E96198C5EB06477BA59B0C6E758B7D19D06030CA7BB5C80FD5D98BE37D17`; `reference.source.json` SHA-256 `90A7A0D018B07FB4CA9D708C34D79326BFE028EA6FF8D53AF8D83755E1195E5D`.

| Surface | Retained points | Max / RMS vertical error (m) | Compared / uncovered reference cells | Result |
| --- | ---: | ---: | ---: | --- |
| SolidGround curvature-aware, requested 15,000 | 12,099 | 0 / 0 | 12,099 / 0 | The reference contains fewer valid cells than the default budget, so all samples were retained. |
| SolidGround curvature-aware, requested 8,000 | 7,615 | 0.013635253906272737 / 0.0013126492280712805 | 12,099 / 0 | Measured. |
| SolidGround curvature-aware, requested 4,000 | 3,770 | 0.05400828826122961 / 0.0074652241614992535 | 12,099 / 0 | Measured. |
| SolidGround uniform, requested 4,000 | 4,000 | 0.26278076171877274 / 0.016075620270515494 | 12,069 / 30 | Measured; 30 hull-edge gaps are reported, not filled. |
| Groundit | — | not measured | — | Its surface was not exported to a declared CSV outside this repository. |

The seven comparison dimensions from the 2026-09-27 research remain: terrain detail, data-gap safety, model safety, ease of use, beyond-terrain layers, coverage, and automated tests. This first entry provides a reproducible numeric terrain-detail yardstick; it does not claim head-to-head tool equivalence from feature research.

## Watch list (started 2026-09-30)

The owner may use GitHub **Watch → Releases** for Groundit, Mantle Place, BlenderGIS, and Heron. Archi Topography has no public repository, so it needs an owner-selected web-page change monitor. Mantle Place is also watched for its first Revit release. No repository automation, workflow trigger, or account action is created by this note.

## 2026-09-27 research baseline (preserved)

The original comparative research remains in [phase-4-comparative-research.md](phase-4-comparative-research.md). It evaluated implementation evidence, not a common exported surface, so it made no head-to-head numerical terrain-detail claim. Its seven-row scorecard is retained here as the historical entry before the 2026-09-30 numeric append.

| Dimension | 2026-09-27 finding | Evidence |
| --- | --- | --- |
| Terrain detail | No common raster plus exported comparator surface existed; accuracy was not measured. | F07, F31 |
| Safe data gaps | SolidGround's null NODATA contract was a differentiator. | F16, F30 |
| Model safety | Transaction/rollback handling compared favorably to the evidenced adapters. | F34 |
| Ease of use | Location/parcel review and settings were the active usability gaps. | F10, F24, F25 |
| Beyond-terrain layers | OSM/context layers remained a licensing and quality question. | F11, F12, F39 |
| Coverage | The USGS 1 m/OpenTopography boundary remained deliberate. | F13, F18 |
| Automated tests | Offline Core tests were established; unattended Revit automation remained open. | F03, F28 |

The 2026-09-30 entry adds a terrain-detail number only. Its seven-row update is: terrain detail measured for SolidGround; data gaps demonstrated by the reported 30 uncovered uniform cells; model safety, ease of use, beyond-terrain layers, and coverage unchanged from the cited baseline; and offline scorer coverage added without Revit automation.

Direct watch targets and mechanism: GitHub **Watch → Releases** for [Groundit](https://github.com/lewismconte/groundit), [Mantle Place](https://github.com/mantleplace/mantleplace-dcc), [BlenderGIS](https://github.com/domlysz/BlenderGIS), and [Heron](https://github.com/blueherongis/Heron); an owner-selected page-change monitor for [Archi Topography](https://goto.archi/topography). Start date: 2026-09-30. Mantle Place is also watched for its first Revit release. This note creates no account action or repository automation.

## 2026-12-15 terrain review

Errors measure reconstruction of the input grid. Source error, sparse ground returns, canopy
and interpolation remain. No independent survey was available. Use for site form only.
Foundation grading needs field measurements.

| Rolling slope maximum cm | Original 3ff073c | First change 7dcb4c6 | Refined |
| --- | ---: | ---: | ---: |
| Terrain 800 | 38.59 | 12.23 | 2.80 |
| Terrain 1,600 | 11.36 | 5.48 | 1.20 |
| Terrain 2,400 | 11.36 | 2.77 | 0.467 |
| Terrain 3,200 | 5.25 | 2.37 | 0.250 |
| Uniform 800 | 6.06 | 2.87 | 2.87 |
| Uniform 1,600 | 2.00 | 1.50 | 1.50 |
| Uniform 4,032 | 0 | 0 | 0 |

Uniform originally missed 20 and five centers respectively at reduced budgets. All seven now
cover 4,032. Refined terrain RMS in budget order was 0.955, 0.317, 0.137 and 0.056 cm.
Uniform's 800-point RMS was lower at 0.854 cm. No universal tolerance follows.

The offline bench compared the 7dcb4c6 sampler and refinement with shared scoring instrumentation.
Each pass ran 194 cases. Each case checked byte-identical repeat exports, bundle integrity,
independent CSV reversal of units and local origin, and triangle fidelity. Integrity alone
does not establish shape. Across plane, rolling slope, ridge, swale, saddle, missing data,
concavity and islands, 24 of 32 terrain maxima improved and eight tied. No RMS rose.
The captured reference passed all three file hashes in ComparisonReferenceOptInTests.
At 4,000 and 8,000 points its maxima are now 1.616 and 1.051 cm with RMS 0.274 and
0.084 cm. At 15,000 all 12,099 valid centers were retained with zero residual.

### Geographic sample

The local inputs use [NPS Land Resources Division tracts](https://services1.arcgis.com/fBc8EJBxQRMcHlei/arcgis/rest/services/NPS_Land_Resources_Division_Boundary_and_Tract_Data_Service/FeatureServer/1)
and [USGS 3DEP](https://elevation.nationalmap.gov/arcgis/rest/services/3DEPElevation/ImageServer).
From 6,037 small federal fee candidates, select the single ring with smallest maximum
angular span per state or district in the contiguous US. Of 42 selected, four lacked
usable locked raster extracts. Each of the 38 remaining states used one locked NAVD88 DEM
bilinearly sampled on a one-meter grid with the projected NAD83 UTM GeoKey, dimensions,
spacing and origin checked. 36 reported LowPS 1 and two about 3.44. This mosaic metadata
cannot certify native resolution. These inputs stay local and outside product acquisition.

At 1,600 points terrain improved 37 maxima and tied one, with no RMS regressions.
Mean tract maximum fell from 14.624 to 7.351 cm. Worst remaining maximum was 26.001 cm.
One tip lacks an eligible triangle even retaining all valid points. Count the gap.
Mean selection time rose from 1.64 to 312 ms during ordinary use. Uniform reduced
gaps from 2,677 to one but increased 12 maxima and 19 RMS values. Its worst error
was 5.51 m. Uniform remains a comparison mode.

### Repeating the review

Run `dotnet restore scripts/TerrainBench --locked-mode` from the repository root, then
`dotnet run --project scripts/TerrainBench -c Release -- current` with an optional local
captured reference directory as the last argument. Use `baseline` once on the earlier
sampler and keep inputs unchanged. The bench runs synthetics and reads local
`artifacts/lab/tract-*.json` files containing state, epsg (269xx), a closed projected
ring of XY pairs, lower-left x and y, dimensions w and h, north-first row-major nullable
meter values z, and source.LowPS. Do not commit downloaded data or generated results.

Open `artifacts/lab/dashboard.html` locally. It reloads adjacent results every 15 seconds.
Optional native.js provides window.native model rows, nativeNote and availability.
Native checks are separate from offline refreshes. Save reviews before switching rows.
Reviews stay local to the browser, case and points digest. Export filtered CSV to keep
a copy. The dashboard and its CSV show residuals in inches. Heights and grid
dimensions use U.S. survey feet. The underlying grid stays in meters. Drafting and
information quality remain open for review.

### Disposable Revit 2027.4 checks

Two signed diagnostic builds based on 7dcb4c6 plus working changes ran in separate
27.4.0.31 processes with a native threshold of 20,000. Each ran six disposable projects
with a zero level and meter coordinates relative to the southwest grid corner. Both used
production point conversion, combined creation and vertex checks. Pass one used explicit
loops. Pass two used the terrain profile factory, cleanup, validation and profile conversion,
with the concave corner omitted in the input raster. Clipped legal geometry was tested
separately offline. Measure the highest vertical intersection with triangulated faces at
each center. Save, Undo, check absence by unique ID, reopen the saved copy, reverify
vertices and repeat measurements.

| Model | Valid centers | Max cm at 1,600 | Max cm retaining all | Unsupported before / after per budget |
| --- | ---: | ---: | ---: | ---: |
| Rolling | 4,032 | 1.5663 | 0.0033 | 0 / 0 |
| Concave | 3,633 | 1.3997 | 0.0023 | 0 / 0 |
| Missing | 3,807 | 1.4501 | 0.0033 | 225 / 0 |

Every valid center was covered. All supplied vertices matched injectively. Undo removed
each element and reopening preserved all samples exactly. Pass one filled missing cells
despite passing vertex checks. Subtracting missing cell footprints from the terrain profile
fixed this while keeping the legal parcel separate. Reading the vertex array once preserved
all checks. Time from first model start to completion dropped from 288 to 16 seconds.
These are uncontrolled observations. The first process stalled during shutdown and was
stopped by recorded PID after completion. The second exited normally. The original deployment
was restored. This verifies geometry services only. Ribbon and sheet review remain separate.

Installed Autodesk Revit 2027 SDK XML consulted before use (27.4.0.31)

- RevitAPI.xml documents SlabShapeEditor.SlabShapeVertices and SlabShapeVertexArray.Size
  and Item. No edits occur between reads. The diagnostic used Application.NewProjectDocument,
  OpenDocumentFile, CurrentUsersDataFolderPath and VersionBuild, Document.SaveAs, Close and
  GetElement, Transaction, FilteredElementCollector, Level.Elevation, ToposolidType,
  Line.CreateBound, CurveLoop.Append, XYZ, UnitUtils and UnitTypeId.Meters.
- RevitAPI.xml documents Element.Geometry, Solid.Faces, Face.Triangulate, Mesh.Triangle
  and MeshTriangle.Vertex. Tessellation approximates the native surface.
- RevitAPIUI.xml documents UIControlledApplication.Idling, ExternalEvent.Create and Raise,
  IExternalEventHandler.Execute, UIApplication.OpenAndActivateDocument, CanPostCommand
  and PostCommand, and PostableCommand.Undo and ExitRevit. No diagnostic entry point ships.

| Pass / assembly | MVID | SHA-256 |
| --- | --- | --- |
| 1 / SolidGround.Core.dll | 1a7ffeb7-97e1-4e98-9eb1-19bd1def5df2 | DB863514D576DEDEACCBF358006144D1A212315B62BC89C7494BD67501608209 |
| 1 / SolidGround.Revit.dll | 08bd00ea-303d-4965-a873-16e08ad616db | 5769EE97884D4711D3447D8C5F3DFEA248408D695F5A64820F6E100E2E17BD4B |
| 2 / SolidGround.Core.dll | c4b7e97e-498a-45d2-8313-f2e670b737c2 | F5E71D111A4E47CDB0D4A9D956E5B9E9039BA1CFEE754B536B9CF65B61ED8511 |
| 2 / SolidGround.Revit.dll | f0b80c41-5e79-4496-87a2-4dce1ee9b249 | 3A2F0A8C6415DF239B1D453EF690970197D4157AFC2371D2A38AFDFEFCD2F9C4 |

## National property review, 2026-12-15

### What the sample can show

The first 25 public tracts went through the terrain pipeline and a disposable Revit 2027 project
before expansion. The repeat produced byte-identical height and area JSON on all 25.
The main sample uses 510 distinct public federal fee tracts from the
[NPS Land Resources Division](https://services1.arcgis.com/fBc8EJBxQRMcHlei/arcgis/rest/services/NPS_Land_Resources_Division_Boundary_and_Tract_Data_Service/FeatureServer/1).
It favors modest single-ring parcels, distributing selection across states and parks and including
a targeted subset with published vertical controls. It spans 49 states and D.C. Separate Alaska
screening found no verified matching one-meter coverage at the selected sites. No coarser substitute
was used to fill that gap. Two windows contained no usable in-parcel samples. Both were declined
before host creation. The study is geographically broad and does not establish a representative
mix of residential, suburban, rural or difficult properties.

A separate live test used four public facility addresses from official NPS directions. The Census
geocoder returned candidates for three. Only one fell in a matching federal fee tract. Two misses
can reflect entrance placement, geocoding or ownership coverage. The local parcel CLI accepted
the matched geometry with all nine holes. For this additional case the projected version of that same
NPS feature went through the benchmark, including real Revit creation at both budgets. This exercises
the stages separately. It does not measure unattended address-to-model success, validate title
boundaries or establish setbacks. No private addresses, government identifiers, rasters, imagery,
models or live diagnostic code belong in source control.

### Measuring the differences

- Use the measured projected NAD83 UTM rings and one-meter grid cells. The first 38 cases reuse
  USGS 3DEP image service windows. Two carry coarser mosaic metadata and are labeled in the review.
  Later windows use original [USGS DEM](https://www.usgs.gov/3d-elevation-program) tiles with
  checked projected coordinate system, units, spacing, pixel origin, extent and missing values.
  Hawaii uses the applicable tile metadata. These are research inputs, separate from the product's
  OpenTopography fetch. No vertical datum conversion was performed.
- Run the shared processing pipeline with zero buffer, southwest origin, floor of minimum height,
  meters, curvature-aware selection and the default coverage fraction. Retain the original legal
  property line and subtract missing cells from the terrain. The processed crop can change block
  alignment relative to a full-window simplification. Compare budgets on identical inputs here.
- Compare offline reconstructed triangles with valid centers. Independently intersect the actual
  committed Revit tessellation in local feet, retaining the highest hit and converting back to
  source elevations. Check all valid centers, count unsupported centers separately and never
  score missing data as a zero difference. The product also evaluates facets in projected
  coordinates. Its independent calculation can differ slightly due to coordinate precision.
  Corners, subcell features, the space between samples, and absolute ground truth remain untested
  by center residuals. Property area deltas check internal conversion only.
- [NOAA NGS](https://www.ngs.noaa.gov/datasheets/ngs_map/) marks fell in 15 tracts. Ten had a
  usable grade offset and four surrounding valid in-tract samples for bilinear interpolation,
  including two historical offsets. Compare published NAVD88 height minus documented height above
  grade with both grids. Unknown offsets or unavailable neighbors produce no score. The largest
  source discrepancy was about 1.50 m. Monument setting, date, terrain change and reference
  realization limit interpretation. This is screening evidence only. Obtain site measurements
  for grading or foundation work.
- The dashboard overlays tract boundaries on USDA NAIP or USGS imagery. It shows mapped roads,
  facilities, Census water and urban overlap, ORNL/FEMA building records, and a single NLCD sample
  where available. Counts and photos assist review. They do not establish completeness, positional
  accuracy of structures, driveway geometry, vegetation boundaries or an approved drawing style.

### Paired results

Of 511 attempts, 509 reached both native budgets. Each budget covered all 3,087,522 valid
centers. Two properties each had one additional hit outside sample support at both budgets.
Eighty-eight properties had Revit warnings, visible separately from the measurements.
The following statistics describe each property's largest absolute grid-center difference.

| Cap | Median | Nearest-rank 95th percentile | Maximum | Offline gaps | Native gaps |
| --- | ---: | ---: | ---: | ---: | ---: |
| 1,600 | 7.517 cm | 30.732 cm | 338.199 cm | 2,710 | 0 |
| 15,000 | 0.045 cm | 2.945 cm | 10.971 cm | 86 | 0 |

The larger cap reduced the maximum on 501 sites and tied on eight. Only 24 sites used
all 15,000 points. The small-tract bias makes the median an especially poor predictor for
large properties. The offline estimator rejects some triangles near boundaries or holes.
Revit can span those centers, so its coverage and its error must be measured separately.
The two facet calculations agreed on coverage for all 519 dual measurements (509 standard
and ten reduced). Their maximum error statistics differed by at most 0.008 mm.
The original installation was restored and all seven deployed files verified after testing.

### Repeating and reviewing the local study

Use `dotnet run --project scripts/TerrainBench -c Release -- field 1 25` and then the desired
range with local ignored `artifacts/field/input/NNN.json` files. Each input has numeric EPSG,
lower-left x/y, w/h, row-major north-first z (null for missing), closed projected ring and optional
holes, plus state, source.LowPS and source metadata. The runner writes diagnostics, source samples,
error maps, profiles and paired bundles under `site`. Review declines explicitly. Never feed
an earlier bundle from a declined case to Revit.

Run `node scripts/TerrainBench/field.mjs` after updating local evidence. Open
`artifacts/field/dashboard.html` in a browser with its adjacent data and images. The page reloads
the local index every 15 seconds. Reviews are browser-local and keyed by case and retained point
digest. Export CSV to preserve decisions. The report reads per-case Revit heights and area from
`results/NNN.json` and `NNNs.json` (standard budget), optional comparison, warning and failure
records, and plan and iso PNGs for the lower budget. For the completed study, `results/bindings.json`
records SHA-256 values for each run's input, points, profile and height result. Regenerate host
evidence for changed cases before updating the corresponding bindings. The dashboard never starts
Revit or requests data from outside services.

### Drawing comparison

The field study shows lengths and elevations in U.S. survey feet, areas in
square feet and differences in inches, including its review CSV. The native
before and after sheets use the same engineer scale at each budget. Select
the off-axis example to compare warnings from creation with those recorded
after reopening and moving the two elements back and forth. Cases without a
saved model show that the edit was not tested.

The dashboard first pairs the original Revit plan with the [native site sheet](native-site-drawings.md)
at either point budget. Drafting feedback is stored separately for each native budget. The
original SVG feedback remains in browser storage under the previous keys. Use the CSV export
with each native budget selected to retain both assessments.

The supplementary drawing is a downloadable SVG review sheet.
The initial 1,600-point comparison keeps the point set fixed. Switching the new sheet to
15,000 also changes the model being sampled. The original plan stays at 1,600. No native
Revit views or project settings are changed. The sheet is a reconstruction from the recorded
one-meter grid of Revit surface heights. It cannot recover the exact native contour geometry
between sample centers. The graphic scale and grid north refer to the projected grid.

The parcel outline includes all interior rings. Colors show height from low to high within
each drawing. High and low tags identify measured grid centers. Hatching shows areas without
sample support. Contours require four measured corners, use linear edge crossings and resolve
ambiguous squares by their center value. Every fifth contour is emphasized. The interval
adapts to relief and says nothing about survey precision. The area and perimeter come from
the mapped tract, including its exclusions. No setbacks or building footprints are inferred.

Run `node --test scripts/TerrainBench/drawing.test.mjs` to check the drawing calculations.
Regenerate the dashboard with the command above. Use the example buttons to check steep,
low-relief, narrow, long, missing-data and multi-ring cases. Export the review CSV to retain
the chosen drawing budget alongside the drafting assessment.

### Revit 2027 evidence

The signed local diagnostic used Revit 27.4.0.31 with a native threshold of 20,000. Each site used
a committed transaction inside an individually rolled-back transaction group in a disposable
project. Verification included bounding box, injective vertex matching, and native property line.
The exported 1:500 plan and shaded isometric view are for the 1,600 cap. A fitted screen image
does not preserve print scale. The host rejected one initial terrain profile where four missing
cells isolated touching slivers. Removing only components without valid sample centers preserved
the legal boundary and all 2,342 valid samples. Retest measured zero gaps and a maximum difference
of 8.40 cm at 1,600. A separate property needed 3,402 structural points. At 1,600 all retained
points were on edges. The pipeline now calls out this condition. The warning was tested offline
after the live run. The structural priority and default 15,000 budget are unchanged.

Installed Autodesk Revit 2027 SDK XML references, in addition to the earlier disposable check:
`RevitAPI.xml` documents Element.Geometry, Options, Solid.Faces, Face.Triangulate,
Mesh.NumTriangles, Mesh.Triangle, MeshTriangle.Vertex, XYZ and UnitUtils.ConvertFromInternalUnits.
The local probe also used TransactionGroup.Start/RollBack, Transaction.GetFailureHandlingOptions
and SetFailureHandlingOptions, FailureHandlingOptions.SetFailuresPreprocessor and SetClearAfterRollback,
PropertyLine.Area, ViewFamilyType.ViewFamily, ViewPlan.Create/GetViewRange/SetViewRange,
PlanViewRange.SetOffset and PlanViewPlane, View3D.CreateIsometric/SetSectionBox/IsSectionBoxActive,
View.Scale/CropBox/CropBoxActive/CropBoxVisible/DisplayStyle, BoundingBoxXYZ.Min/Max,
ImageExportOptions.SetViewsAndSheets, FilePath, ExportRange, ZoomType, PixelSize, FitDirection,
ImageResolution and PNG formats, and Document.ExportImage. See also the RevitAPIUI references above.
No diagnostic entry point is included in the product.

Diagnostic builds shared informational version `0.1.0+975333bea1eba7fb91cacda4d93565e3d79fe9c8`
with local changes. The signed hashes distinguish the actual binaries.

| Pass / assembly | MVID | SHA-256 |
| --- | --- | --- |
| 1 / SolidGround.Core.dll | 2b5d76d0-14e4-4296-a38a-1bcd502cb62c | D7B66397FEB9E92A2A2002F89FA22483F94742138C1D6FEBBD026C091141DA69 |
| 1 / SolidGround.Revit.dll | 3fcb770c-4f77-47af-be93-449160bbd40c | 01DBE42487F298E34C5C3928605B45C2172F5FE39C8EFED43F35D31C4FA8F824 |
| 2 / SolidGround.Core.dll | 2b5d76d0-14e4-4296-a38a-1bcd502cb62c | 5C4FE334BBCB2C9B132BE2A1EFBF06C04139F87D74158264807CC8ACFC280525 |
| 2 / SolidGround.Revit.dll | d123e358-65f6-4830-9cc4-c11dee5b2307 | 3B7473E7A67E8E4CBA9AF3146AF29E7A7675BB99DBFEEFEAB6FF541421BA5956 |
| 3 and 4 / SolidGround.Core.dll | 9cbfc4fa-53b6-4421-91e5-14052faed0ff | 244230D1EF01DB97CBBE2F9BE8FE8D14798745AC05D3BD0DA0B436F5BE099890 |
| 3 and 4 / SolidGround.Revit.dll | e0b87d9f-4ff3-40e7-9b57-70f6ba5dc9ba | 8C45F2A98BAC196670522DF2A2D184968DB7B34583977685DBF54EF87B2A8DEB |

## Greedy alternatives, 2026-12-17

The nationwide survey windows from the local study (515 windows of 65 by 65 one-meter
cells, `scripts/TerrainBench/propertySurvey.md`) were simplified to 800 and 1,600 points
with the curvature-aware method before and after the
[greedy alternatives](terrain-aware-decimation.md#greedy-alternatives-december-2026).
Both runs used the same grids. Introduced error compares the offline triangulation with
every valid cell. Project ID modulo five equal to zero marks the held-out windows; they
were not used to choose seed shares or batch size. Values are in centimeters.

| Budget | Windows | Median max before -> after | 95th pct. max before -> after | Median RMS before -> after |
| ---: | --- | ---: | ---: | ---: |
| 800 | all 515 | 7.15 -> 5.52 | 16.99 -> 12.27 | 1.74 -> 1.48 |
| 800 | held-out 104 | 7.14 -> 5.23 | 16.26 -> 10.58 | 1.69 -> 1.48 |
| 1,600 | all 515 | 3.70 -> 2.87 | 8.83 -> 6.65 | 0.71 -> 0.66 |
| 1,600 | held-out 104 | 3.68 -> 2.66 | 7.40 -> 5.73 | 0.69 -> 0.59 |

No window's maximum error rose and no window lost coverage. RMS rose slightly in
29 windows at 800 and 81 at 1,600 relative to the earlier final selection, because
the acceptance rule compares against the initial curvature selection. Error at the
survey coordinate did not change materially (median 4.6 to 5.0 cm in every run): the
source grid, not simplification, dominates agreement with surveyed ground.

Rejected trials: greedy insertion alone loses on maximum error; whole-rim seeding
wastes budget on straight edges; exact one-at-a-time insertion on an incremental
triangulation was faster but worse (held-out 1,600 median max 3.01 cm, 95th
percentile 7.35 cm) because cocircular grid points triangulate differently from the
scoring builder. Batches of 1% instead of 3% of offers were slightly better at 800
and equal at 1,600, at about 1.5 times the run time.

A synthetic 300 by 300 grid at the 15,000 default took 10.2 s instead of 5.7 s
(200 by 200: 8.2 s instead of 3.8 s) on a 24-core workstation. Grids within the
budget keep every cell and skip this work. Revit can still triangulate differently.

## Either-diagonal scoring, 2026-12-17

Revit does not always choose the offline diagonal at a cocircular quad. An offline
study of 509 field parcels at the 1,600 cap compared the native Revit heights of
each created toposolid with the offline triangulation of the same points (before
this change): median maximum error 7.52 cm in Revit against 5.42 cm offline, while
RMS agreed (median ratio 1.04). Taking the worse diagonal at every exact tie gave a
median of 7.98 cm and placed Revit's worst cell inside an ambiguous quad at 398 of
509 parcels. The
[selection now scores that worse diagonal](terrain-aware-decimation.md#either-diagonal-scoring-december-2026).

The same 515 windows, median and 95th percentile of the either-diagonal maximum,
in centimeters. "Before" is the curvature selection before the greedy alternatives;
"greedy" is the previous section's result.

| Budget | Windows | Before | Greedy | Either-diagonal | Ordinary max, greedy -> now | Median RMS, greedy -> now |
| ---: | --- | ---: | ---: | ---: | ---: | ---: |
| 800 | all 515 | 9.89 / 22.80 | 7.76 / 19.43 | 5.02 / 11.05 | 5.52 -> 4.95 | 1.48 -> 1.44 |
| 800 | held-out 104 | 9.96 / 21.83 | 7.99 / 16.86 | 4.61 / 9.42 | 5.23 -> 4.59 | 1.48 -> 1.33 |
| 1,600 | all 515 | 5.74 / 14.23 | 4.76 / 12.13 | 2.40 / 5.97 | 2.87 -> 2.39 | 0.66 -> 0.67 |
| 1,600 | held-out 104 | 5.39 / 13.22 | 4.34 / 11.00 | 2.30 / 4.85 | 2.66 -> 2.28 | 0.59 -> 0.64 |

The ordinary maximum also fell, because removing ties removes most large errors.
Against the earliest selection no window's either-diagonal maximum rose: the
acceptance rule never accepts a worse one. Against the greedy result it rose in some
windows (129 of 515 at 800), and median RMS rose slightly on the held-out windows at
1,600; the rule trades a little RMS for a surface Revit cannot triangulate badly.
Error at the survey coordinate is unchanged. The synthetic 300 by 300 grid at the
15,000 default took 11.9 s (10.2 s before).

The 509 field parcels were simplified again at the 1,600 cap. Over every valid clipped
cell, the median maximum error fell from 5.42 cm before the greedy alternatives (4.56 cm
with them) to 3.74 cm, and the 95th percentile from 25.60 cm (19.00 cm) to 16.14 cm.
Median RMS went from 1.09 cm to 1.07 cm; uncovered centers were unchanged. The worse
diagonal, the bound on Revit's own choice, fell from a median of 7.98 cm to 3.90 cm
(95th percentile 31.36 cm to 16.41 cm). Median run time per parcel was 925 ms instead
of 477 ms. The [live Revit check](#live-revit-check-2026-12-17) later measured the climb's points in Revit.

## Thin rim and exchange, 2026-12-17

The [thin rim and exchange](terrain-aware-decimation.md#exchange-and-the-withdrawn-thin-rim-december-2026)
were measured on the same windows and parcels. Either-diagonal maximum, median and 95th
percentile, then median RMS, in centimeters:

| Budget | Windows | Either-diagonal scoring | With thin rim and exchange | Median RMS |
| ---: | --- | ---: | ---: | ---: |
| 800 | all 515 | 5.02 / 11.05 | 4.40 / 10.35 | 1.44 -> 1.39 |
| 800 | held-out 104 | 4.61 / 9.42 | 4.02 / 9.34 | 1.33 -> 1.30 |
| 1,600 | all 515 | 2.40 / 5.97 | 2.22 / 5.04 | 0.67 -> 0.65 |
| 1,600 | held-out 104 | 2.30 / 4.85 | 2.13 / 4.68 | 0.64 -> 0.62 |

No window's either-diagonal maximum rose against the earliest selection. On the 509 field
parcels at 1,600 points, the median maximum over every valid clipped cell fell from 3.74 cm
to 3.56 cm, the 95th percentile from 16.14 cm to 15.75 cm, and median RMS from 1.07 cm to
1.04 cm. Uncovered centers were unchanged. The worse-diagonal bound now equals the offline
maximum at the median and 95th percentile (3.56 cm and 15.75 cm, from 7.98 cm and 31.36 cm
before December). Median run time per parcel rose from 925 ms to 1,430 ms. The synthetic
300 by 300 grid at the 15,000 default took 14.7 s. Ranking the batched reconstruction's
cells on a plain triangle raster instead of the full analyzer left every national result
and all but four parcels unchanged, and cut those times to 1,262 ms and 11.8 s.

Exchanging every alternative rather than the best three was slightly better on the 40-parcel
sample but took 20.7 s on the same grid. Thirty exchange rounds gave the same result as twelve.

## Live Revit check, 2026-12-17

The field study's probe add-in built all 509 parcels in Revit 27.4.0.31 at 1,600 and
15,000 points. Each parcel was built in a disposable project and rolled back, and Revit's
own mesh heights were compared with every valid cell. The probe follows the shipped
parcel path: `TerrainCut` divides the outline into stations no longer than the grid
pitch and sets each one's height from the source grid (see
[native site drawings](native-site-drawings.md)), so no outline vertex keeps a height
Revit guessed.

A first run used an older probe that skipped `TerrainCut`. There Revit extrapolated
the outline's heights, and parcels 002 and 004 came out 11.25 m and 6.60 m off. The
shipped add-in never builds a parcel that way, but the same run led to keeping every
grid-edge and missing-data rim cell; see
[the design note](terrain-aware-decimation.md#exchange-and-the-withdrawn-thin-rim-december-2026).
On the shipped path that change also helps, because Revit's edge triangles join the
outline stations, which the offline triangulation did not include until the
[offline scoring change](#offline-scoring-of-the-revit-surface) below.

Revit-measured maximum over every valid cell on the shipped path, in centimeters. All
1,018 builds passed Revit's vertex verification.

| Points | Median | 95th percentile | Median RMS | Uncovered | Parcels over 0.5 m |
| --- | ---: | ---: | ---: | ---: | ---: |
| Before the climb (1,600) | 7.43 | 28.90 | 1.16 | 0 | 5 |
| Climb, rim cells freed (1,600) | 4.98 | 19.23 | 1.09 | 0 | 3 |
| Climb, every rim cell kept (1,600) | 4.66 | 17.06 | 1.06 | 0 | 2 |
| Every rim cell kept (15,000) | 0.00 | 0.02 | 0.00 | 0 | 0 |

The pre-climb row is the field dashboard's run of 503 parcels; the others cover all 509.
Keeping the rim cells lowered the maximum on 216 parcels and raised it by more than
0.1 mm on 118, by at most 5.1 cm (parcel 229). It removed parcel 203's 1.07 m error.
The two parcels still over 0.5 m are 505, over 0.5 m before the climb too, and 511,
whose rim needs more than 1,600 points.

Bounding-box, radius and whole-grid runs did not use `TerrainCut` before 2026-12-17, so
Revit guessed their outline heights from the nearest points; now every run uses it.
Each of the first 100 field rasters was built at 1,600 points as a bounding box and as a
radius run, each reaching 40% of the raster's shorter side from its center, both ways.
All 400 builds passed Revit's vertex verification. With grid heights on the outline the
maximum fell on 10 of the 200 runs (by at most 0.7 cm, raster 039 box) and rose on none.
The median maximum stayed 3.33 cm for boxes and 2.19 cm for radius runs, and the 95th
percentile 14.02 cm and 11.47 cm.

Offline, the fix costs a little of the climb's gain. Field median maximum at 1,600 points
is 3.65 cm (3.55 cm before the fix, 5.42 cm before the climb), the 95th percentile 15.98 cm
(15.75, 25.60), and median RMS 1.06 cm (1.04, 1.09). Median run time is 1,013 ms (477 ms
before the climb). Either-diagonal maximum on the national windows, median and 95th
percentile:

| Budget | Windows | Before the climb | Before the fix | With the fix |
| ---: | --- | ---: | ---: | ---: |
| 800 | all 515 | 9.89 / 22.80 | 4.40 / 10.35 | 5.41 / 11.57 |
| 800 | held-out 104 | 9.96 / 21.83 | 4.02 / 9.34 | 5.17 / 10.64 |
| 1,600 | all 515 | 5.74 / 14.23 | 2.22 / 5.04 | 2.36 / 5.57 |
| 1,600 | held-out 104 | 5.39 / 13.22 | 2.13 / 4.68 | 2.24 / 4.75 |

Against the earliest selection, one window's either-diagonal maximum rose, by 0.15 cm at
800 points; none rose at 1,600.

### Offline scoring of the Revit surface

The offline analyzer now scores the surface Revit builds. `TerrainCutStations` in Core
holds `TerrainCut`'s station rule: each outline segment is divided into equal steps no
longer than the grid pitch, and each station's height comes from
`ElevationGridSampler.SampleCut`. The add-in calls it for the step count and the heights,
so its stations are unchanged. New `TerrainErrorAnalyzer.Analyze` overloads take the
outline and its stations, triangulate them with the retained points, and keep only
triangles inside the outline, as Revit's sketch does. The field study now scores both
budgets this way. It cleans the outline with Revit's tolerances and divides segments in
Revit's internal foot, as the add-in does. `TerrainBench cut <site> <results> <input>
<out.json>` repeats the comparison against a probe run's `.comparison` files.

Agreement with the live check: the absolute difference between the offline and Revit
maximum over every valid cell, per build, in centimeters. Parentheses give the same
figure scored on retained points alone.

| Run | Builds | Median | Max | Over 1 cm | Same measured cells |
| --- | ---: | ---: | ---: | ---: | ---: |
| Field, every rim cell kept (1,600) | 509 | 0.08 | 12.03 | 118 | 509 (458) |
| Field, every rim cell kept (15,000) | 509 | 0.00 | 4.40 | 3 | 509 (459) |
| Field, rim cells freed, b59b47d (1,600) | 509 | 0.00 (0.62) | 12.03 (103.95) | 93 (207) | 509 (458) |
| Bounding box (1,600) | 100 | 0.21 | 13.11 | 29 | 100 |
| Radius (1,600) | 100 | 0.09 | 23.80 | 25 | 100 |

Every build that differs by more than 1 cm is a triangulation tie. Points on one
circumcircle can be triangulated several equally valid ways, and Revit does not always
pick the offline choice. In each such build Revit's maximum lies between the offline
maximum and the highest error any triangle on three points of one cocircular group could
give, and Revit's worst cell lies in such a group. Revit was never lower than offline. The
largest gap is parcel 322: 6.58 cm offline, 18.61 cm in Revit, equal to its tie bound. So
the offline maximum is a lower bound on Revit's and the tie bound an upper bound; at
1,600 points with every rim cell kept their medians are 3.65 and 5.19 cm, Revit's 4.66 cm.
With every rim cell retained the stations almost never move the maximum. They decide
coverage, and they matter once rim cells are freed (b59b47d: up to 1.04 m without them).
A station with no valid pixel gets no height; four parcels have some (441: 221 of 649),
and all four still agree within 0.6 cm. The national window study and the synthetic lab
still score retained points alone.

### Source agreement by ground cover

Bilinear 1 m source heights at the survey coordinates read higher than surveyed
ground under vegetation: median signed difference +4.5 cm on 199 tuning and +5.3 cm
on 52 held-out vegetated windows, against about -0.5 cm on open ground. Gaussian
smoothing (sigma 0.5 to 3 m) did not reduce the error on either split. No height
correction is applied; the sample is not a population estimate.
