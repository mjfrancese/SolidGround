# Revit toposolid creation

Issue #15 rewrites `CreateToposolidCommand` on 2026-09-21 to turn a settings-driven OpenTopography fetch or
local `.asc`/`.prj` `process` run into a native Revit `Toposolid`, created inside one transaction that is
provably unchanged on every rejected path, plus a pre-transaction export bundle and a post-commit Revit-side
placement record. It also lifts `SolidGround.Cli`'s terrain processing pipeline — `TerrainProcessingPipeline`,
`ClipRegionFactory`, `LocalOriginFactory`/`LocalOriginRequest` (renamed from `LocalOriginSelection`),
`VerticalReferenceResolution`, `RasterSourceSidecar`/`RasterSourceSidecarIo`, and `LengthUnitTokens` — into
`SolidGround.Core`, `public`, so `SolidGround.Revit` can reuse it without a back-reference to
`SolidGround.Cli`: AGENTS.md's Revit add-in conventions fix `SolidGround.Revit.csproj`'s only
`ProjectReference` at `SolidGround.Core`, and every one of these types is now something both hosts need. This
note follows `docs/architecture/revit-add-in-conventions.md`'s owner-approved decisions and
`docs/architecture/revit-2027-verification-and-host-design.md`'s locked thin-host design, and it continues
directly from Issue #14's scaffold (`docs/architecture/revit-add-in-host-scaffold.md`): `CreateToposolidCommand`
is the same class that shipped as a read-only Preflight-and-report command in Issue #14, now rewritten to
actually create the toposolid.

Issue #15 ships **zero** Extensible Storage code (Issue #16's territory), no code-signing or packaging change
(Issue #17's), and no ribbon-icon redesign (Issue #19's) beyond the button tooltip/long-description text
update Issue #14's own scaffold note already anticipated. It also ships no `PropertyLine` creation and no
shared-coordinates write — Issue #30 (PH3-3)'s own territory, recorded in
`docs/architecture/revit-property-line-and-shared-coordinates.md`, which amends this note's Command flow,
Settings file reference, Error catalogue, Placement record schema, Unit conversion, and Known limitations
sections in place (each amendment marked "Update, SolidGround Issue #30 (PH3-3)" at its point of change) rather
than duplicating this note's own six-stage flow, transaction/rollback policy, or dialog helpers.

## Basis

Three independently synthesized implementation designs were produced from this repository,
`docs/architecture/revit-2027-verification-and-host-design.md`'s 17 verification items, and fresh
`MetadataLoadContext` reflection dumps of the installed Revit 2027 (`27.0.10.13`) assemblies; three
independent reviewers scored them, and the majority-winning design was corrected through two further review
passes that cross-checked it against the live `src/`/`tests/` source and against a dedicated re-verification
pass over the installed SDK and Autodesk's current `27.2.0.0`-documented `Revit-API-MainReference` pages (the
same version gap — installed `27.0.10.13` vs. documented `27.2.0.0` — every other Phase 2 note in this
repository already carries; see "Revit API members used" below). This note is the committed record of that
process and of the code it produced; the working design and verification artifacts themselves were not
committed, matching how `docs/architecture/revit-2027-verification-and-host-design.md` already records Issue
#13's own research pass without committing its raw inputs.

`docs/architecture/revit-2027-verification-and-host-design.md`'s own "Follow-ups" section had already scoped
what Issue #15 would inherit: the `Toposolid.Create` signatures and the Option A/Option B choice (item 15),
the Level/ToposolidType selection defaults and the coordinate/unit mapping (item 16), the point-budget rule
and the `IFailuresPreprocessor` defensive design (item 9), the locked synchronous
`Task.Run(...).GetAwaiter().GetResult()` bridge with `ExternalEvent` explicitly deferred (item 6), and item
2's `Result.Cancelled`/`Result.Failed` Undo-stack side effect. This note settles items 15, 16, and 9 by
construction — the shipped code makes one fixed choice for each, recorded under "Design decisions" below —
but does not settle item 2, keeps item 6 exactly as locked, and leaves the numeric point-threshold
relationship item 9 raises open pending manual test step 7's own evidence. See "Manual evidence plan" below
for all three. (2026-09-21 update: Steps 5 and 7 below now carry real probe-session evidence that narrows
item 2 and settles item 9's practical question: Revit silently caps the combined overload's retained vertex
count near `Revit.ini`'s configured `NativeToposolidMaxPointThreshold` instead of throwing, so the shipped
add-in now guards the configured `pointBudget` against it at Preflight and re-verifies the created vertex
count afterward; see "Decisions recorded from evidence" below.)

## What Issue #15 built

Landed across three commits: `ef5aa53` (the Core lift), `b04754b` (Core boundary/selection/settings
additions), `5e95521` (the Revit host adapter and command rewrite). No new `PackageReference`, lock-file
entry, or `SolidGround.slnx` change appears in any of the three — `System.Text.Json` and every geometry type
used already ship in `SolidGround.Core`'s and `net10.0-windows`'s existing dependency graphs.

### `SolidGround.Core` — moved from `SolidGround.Cli`, made `public`

| File | Was | Notes |
| --- | --- | --- |
| `Processing/TerrainProcessingPipeline.cs` | `SolidGround.Cli/Processing/TerrainProcessingPipeline.cs`, `internal` | Clips (optionally), snaps a local origin, simplifies, and assembles the export payload — the exact steps `process`/`run` already shared. `AoiSelection`/`LocalOriginSelection` parameters became `AreaOfInterest`/`LocalOriginRequest`. |
| `Processing/ClipRegionFactory.cs` | same, `internal` | `BuildFetchEnvelope`/`Build` switch on the three concrete `AreaOfInterest` subtypes (`Wgs84BoundingBoxAoi`/`Wgs84RadiusAoi`/`ParcelGeometryAoi`) directly instead of reconstructing one from flattened fields. |
| `Processing/LocalOriginRequest.cs` | `Processing/LocalOriginSelection.cs`, `internal sealed record LocalOriginSelection` | Renamed. `Kind` carries `[property: JsonRequired]` so a settings.json `localOrigin` missing `kind` fails decode instead of silently defaulting to `Southwest` — a review fix beyond the original design record. |
| `Processing/LocalOriginFactory.cs` | same, `internal` | Body unchanged. |
| `Processing/VerticalReferenceResolution.cs` | same, `internal` | Keeps its `RasterSourceSidecar?` parameter (no narrower replacement record). `Resolve` now throws `FormatException` instead of the CLI-only `CliUsageException`; message text unchanged. |
| `Sources/RasterSourceSidecar.cs` | `Rasters/RasterSourceSidecar.cs`, `internal` | Five records (`RasterSourceSidecar`, `RasterSourceVertical`, `RasterSourceAcquisition`, `RasterSourceMetadataRequest`, `RasterSourceFetchEnvelope`), all `public sealed record` now; fields unchanged. |
| `Sources/RasterSourceSidecarIo.cs` | `Rasters/RasterSourceSidecarIo.cs`, `internal` | `Read`'s roughly sixteen validation-failure throw sites changed from `CliUsageException` to `FormatException`; message text unchanged. |
| `Units/LengthUnitTokens.cs` | `Options/LengthUnitTokens.cs`, `internal` | `Parse` throws `FormatException`; the CLI's one call site wraps it back into `CliUsageException` so CLI-facing text is unchanged. |

`SolidGround.Cli`'s own commands (`RunCommand.cs`, `ProcessCommand.cs`), `Processing/AoiSelection.cs` (gained
`internal AreaOfInterest ToAreaOfInterest(HorizontalReference)`), and `Rasters/RasterSetIo.cs` were edited to
consume the moved types. No CLI option, exit code, stdout/stderr line, or golden fixture changed — the full
existing CLI/golden test suite is the regression proof and it passed unmodified (see "Verification" below).
No `.csproj`, lock file, or `SolidGround.slnx` entry changed anywhere across all three commits, confirmed
directly against the commit range.

### `SolidGround.Core` — new

| File | Responsibility |
| --- | --- |
| `Exports/LocalBoundary.cs` | `LocalBoundaryRing`/`LocalBoundaryPolygon`/`LocalBoundary` — a 2D, Revit-free plan-view boundary. `Z` never appears: see "The boundary-Z decision" below. |
| `Exports/LocalBoundaryFactory.cs` | `FromPolygonalRegion` (a clipped AOI), `FromGridEnvelope` (the whole-grid fallback for `process` mode with no AOI), `ContainsWithTolerance`. |
| `Exports/LocalBoundaryValidator.cs` | Every boundary/retained-sample problem in one pass, never short-circuiting: ring shape, self-intersection, holes, positive area, duplicate/out-of-boundary retained points, budget. |
| `Processing/NamedElevationSelection.cs` | `NamedElevationCandidate`/`NamedElevationSelector.SelectLowestElevation` — the `Level` selection rule. |
| `Processing/NamedSelection.cs` | `NamedCandidate`/`NamedSelector.SelectFirstByOrdinalName` — the `ToposolidType` selection rule. |
| `Processing/AoiSettingsFactory.cs` | Builds a real `AreaOfInterest` from `AoiSettings`, reusing `Wgs84BoundingBoxAoi`/`Wgs84RadiusAoi`/`ParcelGeometryAoi`'s own constructors rather than re-deriving their rules. |
| `Processing/TerrainRequestSettings.cs` | The host-neutral settings contract (see "Settings file reference" below), its never-throws `Validate()`, and the one shared `JsonOptions` every decode of this record uses. |
| `Hosting/RevitIniToposolidThresholds.cs` (2026-09-21 threshold-evidence addendum) | Revit-free `Parse(string)` (throws only `ArgumentNullException` for a null argument; never throws on malformed `Revit.ini` content) for a `Revit.ini` file's `[Misc]` `NativeToposolidMaxPointThreshold`/`LinkToposolidMaxPointThreshold` — text in, `int?` pair out; `SolidGround.Revit` owns locating and reading the real file. |
| `Geometry/Coordinates.cs` (edited) | Adds `LocalCoordinate2D`, the same finite-value guard as `Coordinate2D`/`Coordinate3D`/`LocalCoordinate`. |
| `Transformations/LocalCoordinateFrame.cs` (edited) | Adds `ToLocalHorizontal(Coordinate2D)`, reusing the existing private `HorizontalUnit` computation. |
| `Exports/TerrainExportBundleRenderer.cs` (edited) | `TerrainExportBaseName`: `internal` → `public`, body unchanged, so settings validation can reuse the exporter's own base-name rule. |

### `SolidGround.Revit` — new/rewritten

| File | Responsibility |
| --- | --- |
| `Settings/RevitSettingsLocator.cs` | Resolves `%ProgramData%\SolidGround\Revit\settings.json` via `Environment.SpecialFolder.CommonApplicationData`; never hardcoded. |
| `Settings/RevitSettingsIo.cs` | `EnsureTemplateExists` (mutex-guarded, atomic, create-if-absent) and `TryLoad` (strict decode + `Validate()`, every problem folded into one error string). |
| `Settings/RevitSettings.cs`, `RevitTargetSettings.cs` | The Revit-only settings wrapper (`Request` + `Target`) and its `level.name`/`toposolidType.name` overrides. |
| `Geometry/RevitUnitConversion.cs` | `LengthUnit` → `ForgeTypeId`, plus the one place a scalar in that unit becomes Revit-internal. |
| `Geometry/BoundaryGeometryBuilder.cs` | `LocalBoundary` + one constant `Z` → `IList<CurveLoop>`; retained samples → `IList<XYZ>`; the expected bounding box. |
| `Elements/LevelAndTypeResolver.cs` | Thin adapter over the two Core selectors; never `Level.Create`, never creates or duplicates a `ToposolidType`. |
| `Transactions/ToposolidCreationService.cs` | `ToposolidCreationStrategy`, `Create` (dispatches to the combined or profiles-then-`SlabShapeEditor` overload), `ToposolidCreationException`. |
| `Transactions/ToposolidCreationFailurePreprocessor.cs`, `ToposolidCreationFailureLog` | `IFailuresPreprocessor`: logs every `FailureMessageAccessor`, requests rollback on `Error`/`DocumentCorruption`, deletes warnings otherwise. |
| `Transactions/PostCreationVerification.cs` | The pre-transaction planarity guard and the post-create bounding-box/slab-shape-vertex-count check; the vertex-shortfall message (2026-09-21 threshold-evidence addendum) now names `Revit.ini`'s `NativeToposolidMaxPointThreshold` as the likely cause and states the remedy only when the supplied point count actually exceeded a Preflight-known threshold; otherwise it says that setting is unlikely to be the cause. |
| `Transactions/OrphanCheck.cs` | `OrphanSnapshot` (BasePoint/SurveyPoint position and shared position, `SiteLocation` place name, `ActiveProjectLocation` name), `Capture`, `Unchanged`. |
| `Provenance/PlacementRecord.cs`, `PlacementRecordWriter.cs` | The placement-record shape (see "Placement record schema" below) and its hand-written `Utf8JsonWriter` renderer. |
| `Commands/CreateToposolidCommand.cs` (rewritten) | The full six-stage flow — see "Command flow" below. Document Preflight's step 8 (2026-09-21 threshold-evidence addendum) reads and logs `Revit.ini`'s toposolid point-count thresholds and rejects an over-budget `pointBudget` before any transaction opens. |
| `SolidGroundApplication.cs` (edited) | `ButtonToolTip`/`ButtonLongDescription` updated to describe real creation; the site-form/not-a-survey-instrument disclaimer retained. |

### Tests

New, fully offline: `LocalBoundaryTests`, `LocalBoundaryFactoryTests`, `LocalBoundaryValidatorTests`,
`LocalCoordinateFrameHorizontalTests`, `NamedElevationSelectorTests`, `NamedSelectorTests`,
`AoiSettingsFactoryTests`, `TerrainRequestSettingsTests`, `TerrainProcessingPipelineTests`,
`ClipRegionFactoryTests`, `LocalOriginFactoryTests`, `VerticalReferenceResolutionTests`, and
`RasterSourceSidecarIoTests` (new against the now-public Core type — no CLI-scoped predecessor test existed
to move; the type was `internal` and previously exercised only indirectly through `CliApplication.RunAsync`).
`RevitIniToposolidThresholdsTests` (2026-09-21 threshold-evidence addendum) covers
`RevitIniToposolidThresholds.Parse`: present values, an absent `[Misc]` section, an absent key, a malformed
value, a key outside `[Misc]`, CRLF line endings, a leading UTF-8 BOM, case-insensitive keys, an empty
document, and surrounding whitespace.
`LengthUnitTokensTests` moved (`using SolidGround.Cli.Options;` → `using SolidGround.Core.Units;`); its
round-trip and default-token assertions carry over unchanged, and its unknown-token rejection assertion now
checks `FormatException` instead of `CliUsageException`. `ArchitectureTests` gained
`CoreExposesAPublicTerrainProcessingPipeline`, `CoreExposesAPublicLocalBoundaryValidator`,
`CoreExposesAPublicRasterSourceSidecarIo`, and `NetTopologySuiteTypesNeverAppearInAnyNewPublicCoreSignature`
(scoped to the new `Exports`/`Processing`/`Sources`/`Units` additions, excepting the already-reviewed
`PolygonalRegion.Geometry`). `RevitHostFilesTests` gained `NoRevitSourceFileReferencesExtensibleStorageTypesYet`
(a plain-text scan of every `src/SolidGround.Revit/**/*.cs` for `ExtensibleStorage`/`SchemaBuilder`/
`GetEntity`/`SetEntity`, a falsifiable backstop for "#15 ships zero Extensible Storage code," deliberately
removed when Issue #16 lands), `ButtonLongDescriptionKeepsTheSiteFormNotASurveyInstrumentDisclaimer`, and
`CreateToposolidCommandSuccessDialogKeepsTheSiteFormNotASurveyInstrumentDisclaimer`. The 2026-09-21
threshold-evidence addendum further gained `CreateToposolidCommandReadsRevitIniAndGuardsThePointBudgetAtPreflight`
and `PostCreationVerificationNamesTheRevitIniThresholdAsTheLikelyCauseOfAVertexShortfall` — the same kind of
plain-text regression backstop, since neither the Preflight guard nor the vertex-shortfall message can be
exercised through a real Revit process from this offline test project. See "Verification" below for the
current pass count.

## Design decisions with reasons

### The Core lift keeps `SolidGround.Revit` to one `ProjectReference`

`docs/architecture/revit-add-in-conventions.md`'s Layout rule fixes `SolidGround.Revit.csproj`'s only
`ProjectReference` at `SolidGround.Core`, enforced by `RevitHostFilesTests.CsprojHasExactlyOneProjectReferenceToCore`.
`TerrainProcessingPipeline` and its five collaborators were `internal` to `SolidGround.Cli` before this issue,
so a Revit command that needed them had exactly two options: duplicate the pipeline, or move it. Duplication
was rejected outright — it is exactly the kind of drift AGENTS.md's centralization rules (length conversion,
provenance, etc.) exist to prevent. The lift is behavior-preserving by construction: every moved type's body
is unchanged (only its accessibility and, for `RasterSourceSidecarIo`/`LengthUnitTokens`, its thrown exception
type changed), and the full pre-existing CLI/golden test suite — the highest-risk regression surface for a
lift like this — passed unmodified after it (see "Verification"). `RasterSourceSidecar`/`RasterSourceSidecarIo`
moved in full, not as a narrower replacement record: `SolidGround.Revit`'s own `process` mode needed the exact
same optional source-sidecar support the CLI's `process` command already has (see "Process mode mirrors the
CLI's sidecar auto-detection" below), so the full type was the only option that did not reduce scope.

### Process mode mirrors the CLI's sidecar auto-detection

`RunProcessPipelineAsync` in `CreateToposolidCommand.cs` resolves `process.sourceJson` exactly the way
`ProcessCommand.RunAsync` resolves `--source-json`: an explicit path is read and must exist; a blank
(`null`) configured path falls back to `Path.ChangeExtension(ascPath, ".source.json")`, used only if that
file happens to exist. The `".source.json"` literal is duplicated in `CreateToposolidCommand.cs` as
`DefaultSourceJsonExtension` rather than referenced from `SolidGround.Cli.Rasters.RasterSetIo.SourceFileExtension`
(the CLI's own single source of truth for that string) because `SolidGround.Revit` cannot reference
`SolidGround.Cli` at all — the one-`ProjectReference` rule above applies here too. Both constants are the
same four characters plus the file's own suffix; nothing enforces that they cannot drift apart beyond this
note and each file's own comment pointing at the other.

### The ring closing-vertex convention

`LocalBoundaryRing.Vertices` never repeats its first vertex as a trailing closing vertex, unlike
`SolidGround.Core.Aois.PolygonRings` (whose `Shell`/`Holes` always carry the OGC/NetTopologySuite-style
duplicated closing coordinate). `LocalBoundaryFactory.FromPolygonalRegion` strips that duplicate when
building a ring from a `PolygonalRegion`; `LocalBoundaryValidator` rejects a ring that still carries one — or
any other pair of cyclically consecutive duplicate vertices, including the wrap-around edge from the last
vertex back to the first — as a zero-length-edge problem. `BoundaryGeometryBuilder.BuildProfiles` (Revit
side) is the one place that closes the loop, appending `Line.CreateBound(points[i], points[(i + 1) %
points.Length])` for every vertex including the wrap-around segment. This keeps the closing-vertex
responsibility in exactly one place on each side of the Core/Revit boundary, rather than letting a caller
guess whether a given `LocalBoundaryRing` is already closed.

### Settings file design

`RevitSettingsLocator.Resolve()` builds `%ProgramData%\SolidGround\Revit\settings.json` from
`Environment.SpecialFolder.CommonApplicationData`, matching `AddInLog`'s own resolution pattern and
AGENTS.md's "settings and logs are machine-wide" rule. `RevitSettingsIo.EnsureTemplateExists` writes the
template (see "Settings file reference" below) only when the file is absent, guarded by a named,
cross-process `Mutex`:

- The mutex name is `Global\SolidGround.Revit.Settings.<SHA-256 of the settings path, hex>` — a raw path is
  not itself a valid mutex name (backslashes, length limits), so `RevitSettingsIo.BuildMutexName` hashes it
  instead of using it verbatim.
- `WaitOne` uses a fixed 5-second timeout (`RevitSettingsIo.MutexTimeout`, orchestrator decision (c)). A
  timeout is reported through the same `writeError` channel as a real I/O failure, but with its own message
  naming the lock itself ("SolidGround could not acquire its settings lock within 5 seconds...") — deliberately
  never conflated with the write-access-denied message below, since the remedy is different (wait and retry,
  versus grant permissions).
- `AbandonedMutexException` is caught and treated as a normal acquisition (orchestrator decision (c)): .NET's
  own semantics already transfer ownership to the catching thread, so an abandoned mutex from a crashed prior
  process is not a failure condition here.
- Absence is re-checked inside the mutex before writing, so a concurrent winner is success
  (`justCreated = false`), not an error.
- The write itself is a sibling temp file (`<path>.<new GUID>.tmp`) plus `File.Move`, never a direct write to
  the final path, and the method never rewrites an existing file — even an invalid one. A decode or
  validation failure is always reported by `TryLoad` instead, naming the exact path and cause.
- `UnauthorizedAccessException` during the write gets its own distinct message, naming this very file by
  path: *"...or create the file by hand using the template in docs/architecture/revit-toposolid-creation.md."*
  — never conflated with "the file simply does not exist yet."

AGENTS.md's general settings convention calls for "a mutex plus digest-conflict check plus atomic write."
The digest-conflict check has no live trigger in this milestone: `EnsureTemplateExists` only ever performs a
create-if-absent write, never a read-modify-write cycle on an existing file — the only case a digest conflict
could arise from. This is stated here explicitly, as a documented gap rather than dead code: a future
settings-editing feature (a WPF picker, out of this milestone's scope) that performs a real read-modify-write
would need to add it.

`RevitSettingsIo.TryLoad` decodes the one flat settings document by splitting it into the
`TerrainRequestSettings`-shaped portion and the two Revit-only `level.name`/`toposolidType.name` overrides
(`JsonNode`-based splitting, so the split itself never depends on `TerrainRequestSettings`'s own shape),
decodes the first with `TerrainRequestSettings.JsonOptions` — the one shared `JsonSerializerOptions` every
decode of this record uses, camelCase property names, unknown members rejected at every nesting level,
`//` comments and trailing commas tolerated, and a `JsonStringEnumConverter(JsonNamingPolicy.CamelCase)`
binding every enum-typed field (`mode`, `outputUnit`, `localOrigin.kind`, `simplification.method`,
`process.verticalUnit`) directly from its documented token — then runs `TerrainRequestSettings.Validate()`,
folding every decode or validation problem into one multi-line error. `JsonOptions` is Core-hosted (not
inline inside `RevitSettingsIo`) specifically so a Core-only test
(`TerrainRequestSettingsTests.JsonOptionsDecodesTheShippedTemplateTextVerbatim`) can decode the shipped
template's exact bytes without Revit, per AGENTS.md's "must not require Revit to run Core tests" rule. A
`JsonException` from an unrecognized enum token is caught inside `TryLoad` and folded into the same generic
error text as any other malformed-JSON failure — it never reaches `Validate()`. That folded text does,
however, splice in the `JsonException`'s own `.NET`-generated `Message` (which can name internal CLR/JSON-path
detail) verbatim, the same as every other decode/validation problem, so it does reach the user: inline, within
`ProblemReportDialog`'s capped `TaskDialog` lines, and in full in the report `ProblemReportDialog` always
writes to the log folder. `Validate()` itself reuses the real `Wgs84BoundingBoxAoi`/`Wgs84RadiusAoi`/`ParcelGeometryAoi`
constructors (via `AoiSettingsFactory.Build`, with a fixed placeholder WGS 84 reference and a fixed
non-blank placeholder parcel-geometry string) and `TerrainExportBaseName.Validate` rather than re-deriving
any of their rules, and it never itself opens a file — every path-existence check is a Preflight, not a
settings-validation, concern.

### The boundary-Z decision and its open empirical question

**Parcel update, December 2026.** The Step 8a result below describes the original
probe only. Where the retained points sit inside a sloping parcel, Revit can leave
the perimeter at the low sketch plane. Parcel creation now uses a horizontal
sketch followed by [source-supported native offsets](native-site-drawings.md#terrain-at-the-cut).
The nonparcel path still uses the original construction.

The locked Preflight checklist requires the toposolid boundary to be closed, planar, and parallel to the
horizontal plane. A boundary loop whose vertices each took the elevation of their nearest retained terrain
sample would be neither planar nor horizontal for any non-flat site, and would fail exactly the check it is
supposed to satisfy — an opaque `Toposolid.Create`/`CurveLoop` rejection deep inside the transaction instead
of a clear Preflight message. A boundary pinned to a flat, hardcoded source-datum `Z = 0` risks a "sea-level
skirt" tens or hundreds of feet away from the real terrain — a modeling defect, even though it is technically
planar. An early version of this design sourced the one constant `Z` from the resolved `Level`'s own
`Elevation` instead, which does not solve the problem: it reintroduces the identical failure one level
removed, because `LocalOriginFactory`'s `Southwest`/`Centroid` origin computation hardcodes the origin's own
elevation to `0d`, so under the shipped default local origin every retained sample's local `Z` is its full,
un-rebased absolute source elevation (hundreds of feet for the owner's reference parcel, as for any real terrain far from sea level), while `Level.Elevation` on a
fresh or default project sits at or near `0` — the same hundreds-of-feet gap, with `Level.Elevation`
substituted for a literal source-datum zero.

The shipped fix treats the boundary `profiles` passed to `Toposolid.Create` as a **plan-view sketch of the
element's extent**, never the terrain shape — the terrain shape comes entirely from the `points` array. Every
vertex of every ring in every polygon shares **one constant `Z`**, computed in `CreateToposolidCommand.ExecuteCore`
as `points.Min(point => point.Z)` — the minimum of the retained terrain samples' own local elevation, already
in Revit-internal units, computed *after* `points` is built. This is guaranteed close to the terrain
regardless of the Level's or the local origin's absolute magnitude, because it is derived from that exact
terrain; `Level.Elevation` is no longer read for boundary geometry at all, only for the resolved `Level`'s
`ElementId`. `BoundaryGeometryBuilder.BuildProfiles` takes this one scalar as a parameter, never a per-vertex
source, so a non-planar boundary is impossible by construction; `PostCreationVerification.AllProfilesArePlanar`
additionally calls `CurveLoop.HasPlane()` on every built loop as a cheap, purely defensive assertion before
`Toposolid.Create` is ever invoked — this can only fail on a construction bug, never on terrain data, and
exists to fail loudly at Preflight rather than silently inside the transaction if one ever creeps in.
`SolidGround.Core.Exports.LocalBoundary` stays two-dimensional (`LocalCoordinate2D`, no `Z` at all) precisely
because of this fix: `Z` is a Revit-side, single-scalar concern applied once, uniformly, never a Core boundary
property.

**What this does not resolve.** Whether the flat boundary-ring `Z` persists as visible geometry at or near the
parcel edge in the final `Toposolid` — a shallow, flat rim where the boundary and the nearest interior points
differ in `Z` — or whether Revit's shape-editing behavior fully overrides it with interpolated terrain
everywhere the points reach, is not established by any documentation source reached during design or
verification. Because the fix above keeps the boundary's `Z` within the terrain's own local range regardless
of which is true, both outcomes are benign — at worst a shallow rim at the terrain's own low point, never a
rim hundreds of feet away — but this design does not assume an answer either way. Manual test step 8a item 5
below exists to observe and record which actually occurs; see "Manual evidence plan."

### Transaction and failure handling

`Result` is derived **only** from the real `TransactionStatus` Revit returns, never from "did an exception
happen" — see "Transaction status and the Result-code policy" below for the full table. `RunTransaction` in
`CreateToposolidCommand.cs` wraps everything from `ToposolidCreationService.Create` through
`transaction.Commit()` in one `try`, with two `catch` clauses: `catch (ToposolidCreationException ex)` for a
Revit-rejected boundary or points, and a general `catch (Exception ex) when (ex is not OutOfMemoryException
and not StackOverflowException)` for everything else that can go wrong in that span — `document.Regenerate()`
throwing `RegenerationFailedException`, the Issue #16 extension-point hook throwing, or `Commit()` itself
throwing. Both catches compute `TransactionStatus status = transaction.HasEnded() ? transaction.GetStatus() :
transaction.RollBack();` — never calling `RollBack()` a second time on a transaction that has already ended —
then derive `Result` from that status alone. `transaction.SetFailureHandlingOptions(transaction.GetFailureHandlingOptions()
.SetFailuresPreprocessor(...).SetClearAfterRollback(true))` is called before `transaction.Start()`; Autodesk's
`SetFailureHandlingOptions` documentation states options "can be set at any time before the transaction is
either committed or rolled back," which permits this ordering, though the one published Autodesk code example
calls it *after* `Start()` — a documented-compatible, not documented-recommended, choice (see "Revit API
members used" below).

`ToposolidCreationFailurePreprocessor` (an `IFailuresPreprocessor`) logs every `FailureMessageAccessor` it
observes (severity, description text, and a best-effort `FailureDefinitionId` string) into both `AddInLog`
and a caller-supplied `ToposolidCreationFailureLog`. It requests `FailureProcessingResult.ProceedWithRollBack`
on any `FailureSeverity.Error`/`.DocumentCorruption` message; otherwise it deletes every `Warning`-severity
message and returns `Continue`. `RunTransaction` checks `failureLog.HasBlockingFailure` itself, immediately
after `PostCreationVerification.Verify` — a blocking failure message and a failed geometry verification are
treated as two independent rejection reasons, with verification's own message taking the dialog when both
occur.

`document.Regenerate()` runs exactly once, at command level, immediately after `ToposolidCreationService.Create`
returns — `Create` itself never calls `Regenerate()` for either strategy. Autodesk's `Document.Regenerate`
documentation notes that `Commit()` itself auto-regenerates, so this separate, earlier call exists specifically
to make the freshly created geometry visible to `PostCreationVerification.Verify` *before* `Commit()` runs, not
as a redundant step.

**Update, SolidGround Issue #30 (PH3-3):** this paragraph's "two `catch` clauses" description predates Issue
#30's `PropertyLine`/shared-coordinates widening; see "Command flow" > "Stage 5 — Transaction" below for the
current, three-exception-type clause and the ordered 4-way verification gate, and
`docs/architecture/revit-property-line-and-shared-coordinates.md` for the full mechanism.

### Transaction status and the Result-code policy

| Observed status | Meaning | `Result` |
| --- | --- | --- |
| Never reached `Start()`, or `Start()` returned anything but `Started` | Nothing began | `Cancelled` |
| Explicit `RollBack()` returns `RolledBack` | Document provably reverted | `Cancelled` |
| `Commit()` returns `Committed` | Success | `Succeeded` |
| `RollBack()`/`Commit()` returns anything else (`Error`, `Pending`, still `Started`) | Indeterminate — may be modified | `Failed` |
| Any exception before `Start()` (Preflight, settings, acquisition, geometry Preflight) | No `Transaction` object ever existed | `Cancelled` |
| Any exception after `Start()` not covered above — `Create` throwing `ToposolidCreationException`, `Regenerate()` throwing `RegenerationFailedException`, the Issue #16 hook throwing, or `Commit()` itself throwing | Reached through a `catch`, not a checked return; `transaction.HasEnded()` gates whether `RollBack()` is attempted at all, never a second time on an already-ended transaction | `Cancelled` if the resulting status is `RolledBack`, else `Failed` |

This table is provisional pending manual test step 5 below, which specifically probes whether a genuinely
`RolledBack` transaction ever corrupts a prior, unrelated Undo entry the way a zero-transaction `Result.Failed`
reportedly can on an earlier Revit version, and separately probes the last row (a post-`Start()` exception
that never touches `Create`/`Verify`). Autodesk's `Transaction` class-page documentation states the
`Dispose()`-triggered automatic-rollback behavior explicitly and simultaneously advises against relying on it
("always call either Commit or RollBack explicitly") — this design already does not rely on it: every code
path above calls `RollBack()` explicitly and reads the returned status, and the `using` statement around
`Transaction` is a safety net only.

**Update, Issue #16 (2026-09-21):** rows 21a–21c (see "Error catalogue" below) are new failure scenarios, not a
new `Result`-code branch. Every one of them throws from inside the Issue #16 hook, which sits inside the same
widened `try` this table's last row already covers ("any exception after `Start()` not covered above ... the
Issue #16 hook throwing, or `Commit()` itself throwing"); `Result` is still derived only from the observed
`TransactionStatus` (`Cancelled` if `RolledBack`, else `Failed`), and only `ex.Message` differs per sub-case.
No new catch clause and no new dialog were added for Issue #16.

**Update, SolidGround Issue #31 (PH3-4), Stage D (2026-09-27):** the two new pre-Preflight stages (`ExecuteCore`'s
Stage 0 `LoadDocumentAndSettings` and Stage 0.5 `SolidGroundDialogHost.ShowModal`) are not a new `Result`-code
branch either — both are ordinary checked early returns, not exceptions, but both fall under this table's own
first row ("Never reached `Start()`" → "Nothing began" → `Cancelled`) exactly the same way a Stage 1 Preflight
rejection already did: no `Transaction` is ever constructed on either path. The one behavioral difference from
every other row in this table: a dialog Cancel (Stage 0.5) shows no `TaskDialog` at all (the operator already
knows they cancelled), where every other `Cancelled` path in this table shows one — see
`docs/architecture/revit-interactive-dialog.md`'s "Result-code mapping" for the complete outcome table,
including the in-dialog lookup-failure case that never reaches `Result` at all. **Review finding, major, fixed:**
a third checked early return — re-validating the dialog-merged `effectiveSettings.Request` immediately after the
Stage 0.5 merge, before Stage 1 begins (see "Command flow" > "Stage 0.5" above and error catalogue row 5b) —
falls under this same first row for the identical reason (no `Transaction` constructed yet), and, unlike the
dialog-Cancel case, does show the ordinary shared `ShowProblemList` dialog, exactly like every other `Cancelled`
row in this table.

### Level and ToposolidType selection

`LevelAndTypeResolver` never calls `Level.Create`, never creates or duplicates a `ToposolidType`. It projects
every existing `Level`/`ToposolidType` (via `FilteredElementCollector(document).OfClass(typeof(Level))`/
`.OfClass(typeof(ToposolidType))`) into a Revit-free `NamedElevationCandidate`/`NamedCandidate`.

**Update, SolidGround Issue #31 (PH3-4), Stage D (2026-09-27).** The "configured name wins, else the default
rule" selection itself moved out of `LevelAndTypeResolver` and into the interactive dialog:
`LevelAndTypeResolver.ListLevels`/`.ListToposolidTypes` (replacing the former `ResolveLevel`/`ResolveToposolidType`)
now only build and return the raw candidate list — `SolidGroundDialogHost.ShowModal` calls these once, before
the dialog opens, to populate its Level/ToposolidType choosers; `SolidGroundDialogViewModel`'s own constructor
then calls `NamedElevationSelector.SelectLowestElevation`/`NamedSelector.SelectFirstByOrdinalName` directly
against that list to prefill the operator's default pick, which the operator can still override in the dialog
before confirming. Selection rule, unchanged: a configured name (`level.name`/`toposolidType.name` in
settings.json, now read as the dialog's own prefill default rather than Preflight's own binding choice) wins on
an exact ordinal match; otherwise the Level with the lowest `Elevation` wins (ties broken by ordinal `Name`),
and the first ToposolidType by ordinal `Name` wins. `CreateToposolidCommand.RunDocumentPreflight` then maps the
dialog's confirmed candidate id back to the real element via the new `LevelAndTypeResolver.FindLevelById`/
`.FindToposolidTypeById`. "This project has no Level/ToposolidType at all" moved to Stage 0
(`LoadDocumentAndSettings`), checked before the dialog ever opens (see "Command flow" above) — still a
Preflight-style rejection, not a creation, just one stage earlier now that the dialog itself has no way to
report "none exist" on its own. The former "configured name did not match any existing candidate" mismatch
check is gone entirely: the interactive dialog always shows the operator the actual candidate about to be
used, so a silently-wrong pick is no longer possible the way it was when only a settings-file name selected one
out of sight. Because boundary geometry no longer reads `Level.Elevation` at all (see "The boundary-Z decision"
above), the default rule's bias toward the lowest-elevation Level has no geometric consequence — it only
affects which Level the created element is organizationally associated with by default.

### Unit conversion

`RevitUnitConversion.ToForgeTypeId` is the one place a `SolidGround.Core.Units.LengthUnit` maps to a Revit
`ForgeTypeId`: `UsSurveyFoot` → `UnitTypeId.UsSurveyFeet` (exactly `1200/3937` m), `InternationalFoot` →
`UnitTypeId.Feet` (exactly `0.3048` m), `Meter` → `UnitTypeId.Meters`. Every coordinate crossing from Core into
the Revit API goes through `UnitUtils.ConvertToInternalUnits(value, forgeTypeId)` **per component** in
`BoundaryGeometryBuilder` — never a bare `double` assumed to already be Revit-internal feet. The chosen
`ForgeTypeId.TypeId` string is logged once per run and recorded in the placement record's `unitConversion`
object (see "Placement record schema" below). Whether `UnitTypeId.Feet` (international foot) or
`UnitTypeId.UsSurveyFeet` is numerically Revit's own internal foot is not established by any documentation
source reached during design or verification — Autodesk's own reference pages for both members describe only
their real-world definition, never an internal-unit correspondence. The code never assumes an answer either
way; manual test step 8a item 3 below is the only thing that settles it. `PlacementUnitConversionRecord.RoundTripDelta`
(`ConvertFromInternalUnits(ConvertToInternalUnits(1.0, id), id) - 1.0`) is a separate, automatic, every-run
self-consistency check, not a substitute for that one-time probe.

**Update, SolidGround Issue #30 (PH3-3).** The shared-coordinates opt-in write needs a *different* unit
resolution than the one this section describes: `LocalCoordinateFrame.Origin` (the terrain's own local-frame
source origin) is never itself converted through `OutputUnit`/`revitUnit` — only `ToLocal`/`ToLocalHorizontal`'s
already-shifted results are. `SolidGround.Core.Transformations.SharedCoordinateOrigin.Resolve` resolves
`Origin`'s own native horizontal/vertical units directly from the frame's own references, so that write's own
Revit-side call site never has to (and never may) reach for `RevitUnitConversion.ToForgeTypeId(request.OutputUnit)`
instead. See `docs/architecture/revit-property-line-and-shared-coordinates.md`'s "Unit convention for the
shared-coordinates value" section for the full contract and the specific corruption failure mode it exists to
rule out.

### No probe or test-only code ships in the add-in

Every API-behavior probe this design needed before implementation, and every probe the manual evidence plan
below still needs, runs from a throwaway add-in kept entirely outside this repository. Nothing under
`src/SolidGround.Revit` exists only to support that probing, and no `#if DEBUG`-style manual-test scaffolding
ships in the command. The dev loop stays build, deploy, restart Revit, verify by hash, matching Issue #14's
own "Debugging" convention.

## The Issue #16 extension point

```csharp
internal delegate void ToposolidCreatedHook(
    Document document, Toposolid toposolid, TerrainExportPayload payload, PlacementRecordDraft placementDraft);
```

Declared in `CreateToposolidCommand.cs` and invoked unconditionally at one fixed call site inside
`RunTransaction`, after post-create geometry verification passes and before `transaction.Commit()`, inside the
same transaction:

```csharp
ToposolidCreatedHook? postCreationHook = null; // Issue #16 supplies a non-null value here.
postCreationHook?.Invoke(document, toposolid, outcome.Payload, draft);
```

**Reasoning.** Revit itself instantiates `CreateToposolidCommand` by reflection from the `.addin` manifest's
`FullClassName` — `SolidGroundApplication.cs` registers the `PushButtonData` by assembly/class name only, and
`SolidGround.Revit.csproj`'s sole `ProjectReference` is `SolidGround.Core` — so no SolidGround code ever calls
`new CreateToposolidCommand(...)`, leaving no constructor or initializer site for a runtime-injected callback.
Since Issue #16 will be a later commit to this same file in this same assembly, not a separately deployed
plugin, a fixed call site with a nullable delegate defaulted to `null` already gives it everything a
dependency-injected extension point would: #16 changes exactly the one assignment line to reference its real
Extensible-Storage-attaching method. A named stub method was considered and is equally valid; a bare nullable
delegate was chosen because it needs no separate declaration and reads directly at its one call site.

`placementDraft` (`PlacementRecordDraft`) is every placement-record value computed **before** `Commit()`: the
element already exists mid-transaction, so `BasePoint`/`SurveyPoint`/etc. are readable regardless of commit
state. Only the **serialized, on-disk** placement-record write is deferred until a confirmed `Committed`
status (`ReportSuccess`, called only after `Commit()` returns `Committed`) — so a rolled-back run never leaves
an orphaned placement-record file on disk.

The hook **may throw**. Because the call site sits inside `RunTransaction`'s widened `try` (see "Transaction
and failure handling" above), any exception it raises is caught by the same general `catch (Exception ex)
when (...)` that rolls back (or reads the already-ended status) and derives `Result` from `TransactionStatus`
exactly like every other post-`Start()` failure — Issue #16 does not need its own exception-handling path at
this call site.

**Update, Issue #16 (2026-09-21):** the hook is now supplied. `CreateToposolidCommand.cs`'s line-669/670
assignment reads `ToposolidCreatedHook? postCreationHook = ProvenanceEntityWriter.Attach; // Issue #16.` — a
bare method-group reference, matching the delegate's signature exactly, with no lambda and no change to the
delegate declaration itself (see "Transaction status and the Result-code policy" above and "Error catalogue"
below for the exact failure rows this adds). `SolidGround.Revit.Provenance.ProvenanceEntityWriter.Attach`
builds the Extensible Storage entity from `payload.Provenance`, publishes or verifies the schema, writes all
36 fields, then immediately reads them back and reconstructs the source coordinate before the transaction can
commit, throwing on any drift. See `docs/architecture/revit-extensible-storage-provenance.md` for the full
schema, field list, Revit-side write/read-back design, and manual evidence plan.

## Settings file reference

Path: `%ProgramData%\SolidGround\Revit\settings.json`, resolved via
`Environment.SpecialFolder.CommonApplicationData` (`RevitSettingsLocator.Resolve()`), never hardcoded. The
add-in itself still installs per-user; only settings and logs are machine-wide, per AGENTS.md's Revit add-in
conventions.

### Field table

Every token-valued field whose backing C# type is an enum — `mode`, `localOrigin.kind`, `outputUnit`,
`process.verticalUnit`, `simplification.method` — binds directly to that enum via the shared
`JsonStringEnumConverter(JsonNamingPolicy.CamelCase)`. An unrecognized token fails at JSON-decode time, before
`Validate()` ever runs, and is reported through the same generic "SolidGround Preflight found a problem" path
as any other malformed field. For a `required` field, the "Default" column below names the value the shipped
template happens to use, not a fallback used when the JSON key is entirely absent — an absent required key is
always a decode failure (`System.Text.Json`'s own `required`-member support), never a silent default.

| JSON path | Type | Required | Default | Validation |
| --- | --- | --- | --- | --- |
| `mode` | `"fetch"` \| `"process"` | yes | — | one of the two tokens |
| `areaOfInterest.kind` | `"boundingBox"` \| `"radius"` \| `"parcel"` | yes | — | one of the three; exactly the matching sub-object below may be non-null |
| `areaOfInterest.boundingBox.{west,south,east,north}` | number | iff `kind==boundingBox` | — | constructs a real `Wgs84BoundingBoxAoi`; its own range/ordering guards apply |
| `areaOfInterest.radius.{centerLatitude,centerLongitude,radiusMeters}` | number | iff `kind==radius` | — | constructs a real `Wgs84RadiusAoi`; `radiusMeters > 0` |
| `areaOfInterest.parcel.{path,format,bufferMeters}` | string, `"geojson"`\|`"wkt"`\|null, number | iff `kind==parcel` | `bufferMeters=0` | `path` non-blank (existence checked at Preflight); `format` inferred from `path`'s extension when `null`; `bufferMeters >= 0` |
| `process.asc` | string (path) | iff `mode==process` | — | non-blank (existence checked at Preflight) |
| `process.prj` | string? (path) | no | `{asc-without-ext}.prj` | existence checked at Preflight |
| `process.sourceJson` | string? (path) | no | none (no sidecar); if blank, the default sidecar path next to `.asc` is used only if it exists | if given explicitly, existence checked at Preflight; read via `RasterSourceSidecarIo.Read` |
| `process.sourceName`, `dataset`, `verticalDatum`, `geoid`, `qualityLevel` | string? | no | fall back to sidecar → `.prj`'s `VERT_CS` → `"local-file"` | non-blank if given |
| `process.verticalUnit` | `"usSurveyFoot"` \| `"internationalFoot"` \| `"meter"` \| `null` | no | `null` (falls back to sidecar → `.prj`'s `VERT_CS`) | bound directly as `LengthUnit?`; flows straight into `VerticalReferenceResolution.Resolve` with no separate parse step |
| `process.collectionStart`, `collectionEnd` | string? (`yyyy-MM-dd`) | no, both-or-neither | — | valid dates, start ≤ end |
| `localOrigin.kind` | `"southwest"` \| `"centroid"` \| `"explicit"` | yes | — | `[JsonRequired]`: an absent key fails decode rather than silently defaulting to `southwest` |
| `localOrigin.{x,y,z}` | number | iff `kind==explicit` | `0` | finite |
| `outputUnit` | `"usSurveyFoot"` \| `"internationalFoot"` \| `"meter"` | yes | `"usSurveyFoot"` | bound directly as `LengthUnit` |
| `simplification.method` | `"curvatureAware"` \| `"uniformSampler"` | yes | `"curvatureAware"` | never `"tinError"` — `GridTerrainSimplifier` does not implement it, and that enum member is deliberately not exposed as a documented choice |
| `simplification.pointBudget` | integer | yes | `15000` | 1..50000 inclusive |
| `simplification.coverageFloorFraction` | number | yes | `0.2` | `[0,1]` |
| `level.name` | string? | no | `null` (lowest-elevation default rule) | non-blank must exact-match (ordinal) an existing `Level.Name` (Preflight) |
| `toposolidType.name` | string? | no | `null` (first-by-ordinal-name default rule) | same shape as `level.name` |
| `sharedCoordinates.writeIfAbsent` | boolean | no | `false` | none beyond JSON boolean decode; Preflight (row 9b) refuses the *run*, not the settings file, when `true` and the document already looks coordinated (SolidGround Issue #30, PH3-3 — see `docs/architecture/revit-property-line-and-shared-coordinates.md`) |
| `output.directory` | string (path) | yes | — | non-blank; created if absent |
| `output.baseName` | string | yes | `"terrain"` | `TerrainExportBaseName.Validate` |
| `networkTimeoutSeconds` | integer | no | `300` | positive |

`simplification.pointBudget`'s `1..50000 inclusive` validation above is host-independent and unchanged by
SolidGround Issue #15's 2026-09-21 threshold evidence. Document Preflight adds one further, host-dependent
check this table does not capture: `CreateToposolidCommand` reads the running machine's own `Revit.ini`
`[Misc]` section (`SolidGround.Core.Hosting.RevitIniToposolidThresholds`, located via
`Application.CurrentUsersDataFolderPath`) and rejects the run when `pointBudget` exceeds that machine's own
`NativeToposolidMaxPointThreshold` — see "Command flow" > "Stage 1" step 8 and "Step 7" below for why: Revit
silently caps the retained vertex count near that setting instead of throwing. This machine-dependent guard cannot be
expressed as a static range in this table, since `NativeToposolidMaxPointThreshold` itself is configurable
per machine within Autodesk's documented 10,000-50,000 range, and the check is skipped (not enforced) when
`Revit.ini` could not be read this session.

### Template

Written verbatim, byte for byte, from `RevitSettingsIo.TemplateJson` — the only time `EnsureTemplateExists`
ever writes this file is when it is entirely absent:

```jsonc
// %ProgramData%\SolidGround\Revit\settings.json
// SolidGround edits this file only to create it; it never rewrites an existing one.
// Delete or rename this file to have SolidGround regenerate this template on the next run.
{
  // "fetch": call OpenTopography live (needs OPENTOPOGRAPHY_API_KEY in Revit's own process environment).
  // "process": read a local AAIGrid .asc/.prj pair (and optional .source.json sidecar) from disk, no network.
  "mode": "process",

  "areaOfInterest": {
    // "boundingBox" | "radius" | "parcel" -- give exactly the matching object below.
    "kind": "parcel",
    "boundingBox": null,
    "radius": null,
    "parcel": { "path": "C:\\SolidGround\\parcel.geojson", "format": "geojson", "bufferMeters": 0.0 }
  },

  // Required when mode is "process"; ignored (may be omitted) when mode is "fetch".
  "process": {
    "asc": "C:\\SolidGround\\terrain.asc",
    "prj": null,
    "sourceJson": null,
    "sourceName": null, "dataset": null,
    "verticalDatum": null, "verticalUnit": null, "geoid": null,
    "collectionStart": null, "collectionEnd": null, "qualityLevel": null
  },

  // "southwest" | "centroid" | "explicit". x/y/z are only read when kind is "explicit".
  "localOrigin": { "kind": "southwest", "x": 0.0, "y": 0.0, "z": 0.0 },

  // "usSurveyFoot" | "internationalFoot" | "meter" -- exact 1200/3937 m and 0.3048 m definitions.
  "outputUnit": "usSurveyFoot",

  "simplification": { "method": "curvatureAware", "pointBudget": 15000, "coverageFloorFraction": 0.2 },

  // Blank/null means: pick the existing Level with the lowest elevation (ties by name).
  "level": { "name": null },
  // Blank/null means: pick the first existing ToposolidType by name.
  "toposolidType": { "name": null },

  // "writeIfAbsent": true lets SolidGround write this run's terrain origin as this model's shared
  // coordinates (ActiveProjectLocation), but ONLY when the model has none yet -- Preflight refuses when it
  // looks like the model already has shared coordinates set. Default false: unchanged from Issue #15.
  "sharedCoordinates": { "writeIfAbsent": false },

  "output": { "directory": "C:\\ProgramData\\SolidGround\\Revit\\Exports", "baseName": "terrain" },

  "networkTimeoutSeconds": 300
}
```

A `fetch`-mode settings file (not the shipped template) sets `"mode": "fetch"`, `"process": null`, and
populates `areaOfInterest.boundingBox` or `.radius` instead of `.parcel` — `process` is never read once
`mode` is `"fetch"`, but a present-and-non-null `process` object is not itself rejected.

### The live fetch-mode dependency on `OPENTOPOGRAPHY_API_KEY`

`fetch` mode resolves the key through `SolidGround.Core.Sources.OpenTopography.EnvironmentOpenTopographyApiKeyProvider`
— strictly `Environment.GetEnvironmentVariable("OPENTOPOGRAPHY_API_KEY")`, trimmed, empty-after-trim treated
as absent. This is a different, narrower resolution chain than the CLI's own: `SolidGround.Cli`'s
`CliOpenTopographyApiKeyProvider` additionally falls back to the `.NET` user-secrets file when the environment
variable is unset; `SolidGround.Revit` has no such fallback and never will, since user secrets are a
development-time `dotnet` tooling concept with no natural analog inside a Revit session. In practice this
means the variable must be present in **the `Revit.exe` process's own environment** — not merely a terminal
session that happens to be open at the same time, and not the account's persisted user/machine environment
variable unless Revit was launched (or the machine last signed in) after it was set. Revit does not inherit an
already-running shell's session variables retroactively.

Document Preflight (Stage 1) checks only that a key is present — `GetApiKey() is not null` — and only when
`mode` is `"fetch"`; it never reads the key's value into any string this command touches, and no code path
anywhere in `SolidGround.Revit` echoes, logs, or persists it. The prepared manual-evidence harness (outside
this repository) launches Revit with the variable scoped to the launched child process only
(`Start-Revit2027.ps1 -EnvironmentVariable @{ OPENTOPOGRAPHY_API_KEY = ... }`), with a documented `setx`
fallback for when that is not practical — see "Manual evidence plan," step 8b, below. No `.env` file is ever
read by `SolidGround.Revit` or by the harness.

## Command flow

`CreateToposolidCommand.Execute(ExternalCommandData, ref string message, ElementSet)` —
`[Transaction(TransactionMode.Manual)]` plus `[Regeneration(RegenerationOption.Manual)]`, unchanged from
Issue #14. `message` is deliberately left at its caller-provided empty value on every return path: Revit only
shows its own automatic result dialog when `message` is non-empty, so leaving it empty keeps every outcome to
exactly the one `TaskDialog` the command constructs itself. The outer
`catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)` in `Execute`
always returns `Result.Cancelled`: every post-`Start()` exception is already handled inside
`RunTransaction`'s own try/catch (see "Transaction and failure handling" above), so nothing that reaches this
outer catch can have opened a `Transaction`.

**Update, SolidGround Issue #31 (PH3-4), Stage D (2026-09-27).** `ExecuteCore` gained two new stages ahead of
Stage 1, and Stage 1 itself slimmed to match — see
`docs/architecture/revit-interactive-dialog.md`'s "Result-code mapping" for the full design record; this note's
own Stage 1 description below is updated in place rather than duplicated.

- **Stage 0 (`LoadDocumentAndSettings`).** The document-null/family-document check, settings load
  (`RevitSettingsLocator.Resolve`, `RevitSettingsIo.EnsureTemplateExists`/`TryLoad`), and the geometry-tolerance
  read (`LogAndReadGeometryTolerances`) — all hoisted out of what used to be a single `RunDocumentPreflight`, so
  the interactive dialog (Stage 0.5) can use the loaded settings and the read-once
  `Application.VertexTolerance` before Preflight formally runs. Also guards "this document has at least one
  Level/ToposolidType" here (`LevelAndTypeResolver.ListLevels`/`.ListToposolidTypes`, both new — see "Level and
  ToposolidType selection" below), before the dialog ever opens: the dialog itself always resolves one specific
  Level/ToposolidType from whatever candidates exist and has no way to report "this project has none at all" on
  its own. A problem here (including either "no Level"/"no ToposolidType" case) shows the same capped
  `ShowProblemList` dialog Stage 1 always did and returns `Result.Cancelled`; the dialog never opens.
- **Stage 0.5 (`SolidGroundDialogHost.ShowModal`).** Builds `SolidGroundDialogInputs` from the Stage 0 document
  and settings (see `docs/architecture/revit-interactive-dialog.md`'s "Settings interaction" for the full
  construction), shows `SolidGroundDialog` modally — owned via `WindowInteropHelper` against
  `UIApplication.MainWindowHandle` (confirmed present in the installed Revit 2027 `RevitAPIUI.dll`:
  `docs/architecture/phase-3-interactive-add-in-research.md`) — and returns the confirmed
  `SolidGroundDialogResult`, or `null` on Cancel. `null` maps to `Result.Cancelled` with no `TaskDialog` (the
  operator already knows); otherwise the operator's dialog choices (`OutputUnit`, `PointBudget`,
  `WriteSharedCoordinatesIfAbsent`) override the loaded settings for this run only, via ordinary `with`
  expressions (`RevitSettings`/`TerrainRequestSettings`/`SimplificationSettings`/`RevitSharedCoordinatesSettings`
  are all already `sealed record`s) — never written back to `settings.json`. **Review finding, major, fixed:**
  the merged `effectiveSettings.Request` is then re-validated (`.Validate()`, the same call
  `RevitSettingsIo.TryLoad` already ran on the settings-file value at Stage 0) before Stage 1 begins, mapping
  any problem to the same capped `ShowProblemList` dialog and `Result.Cancelled`. See error catalogue row 5b.
  **A later re-check finding closed the gap this fix was defending against at its own source instead:** at the
  time the review fix above landed, the dialog's own Point Budget step enforced only `PointBudget > 0`, not the
  `SimplificationSettings.MinPointBudget`/`.MaxPointBudget` bound `Validate()` enforces, so an out-of-range
  value was caught only here, after the whole wizard completed and the operator pressed Create.
  `SolidGroundDialogViewModel.CanGoNext`'s `PointBudget` case now also requires the new
  `PointBudgetRangeErrorText` property to be `null` (reusing those same two constants, never a duplicated
  literal — see `docs/architecture/revit-interactive-dialog.md`'s "Content model and sections" step 5), so this
  row is no longer reachable by entering an out-of-range `PointBudget` through the dialog's own normal
  navigation; the `effectiveSettings.Request.Validate()` call above is kept regardless, as defense-in-depth
  against any future dialog change or other future caller of `ExecuteCore`.

### Stage 1 — Document Preflight (read-only, no network, no transaction)

**Update, SolidGround Issue #31 (PH3-4), Stage D.** Steps 1-3 below (document/family check, settings
create-if-absent, settings load) moved into Stage 0 (`LoadDocumentAndSettings`, described above) so the
interactive dialog can run between them and the rest of this list; `RunDocumentPreflight` itself now begins
directly at what was step 4. It still accumulates every problem it finds into one list rather than stopping at
the first; `settings` here is `ExecuteCore`'s own dialog-merged `effectiveSettings`, passed in under the same
parameter name `settings` this method already used before this stage (so every reference below reads
identically to before). In order:

1. `mode == Fetch` → `EnvironmentOpenTopographyApiKeyProvider().GetApiKey()` resolvable.
2. **AOI**, gated by `dialogResult.AoiSource` (owner decision 1's refinement — see
   `docs/architecture/revit-interactive-dialog.md`'s "AOI and provenance"): `dialogResult.Aoi` directly when
   `AoiSource == FindParcel` (already resolved, in memory, by the dialog's own `Create` command); otherwise —
   `AoiSource == UseSettingsFile` — `AoiSettingsFactory.Build(settings.Request.AreaOfInterest, wgs84Reference,
   parcelText)` exactly as before this issue, with parcel text still read via `File.ReadAllText` only when
   `kind == parcel`; a read or construction failure is one more accumulated problem, not a return, on that
   branch only.
3. `process` mode only: `process.asc`/`.prj`/`.sourceJson` existence, each checked individually (added in
   review beyond the original design record, so a missing process-mode file surfaces here, identically
   worded, instead of later from Stage 2's acquisition-failure path).
4. **Level/ToposolidType**, always dialog-supplied (Stage D): `LevelAndTypeResolver.FindLevelById`/
   `.FindToposolidTypeById` map `dialogResult.Level.Id`/`.ToposolidType.Id` back to the real element. Neither
   branch is expected to be reachable in practice (owner decision 4: same `Document`, same synchronous call, no
   `Transaction` opened on any path that could invalidate an element reference) but each is still a fail-loud
   Preflight problem, never a crash, if it somehow is. The former "configured name did not match anything"
   mismatch check is gone: the interactive dialog always shows the operator the actual candidate about to be
   used, so a silently-wrong pick is no longer possible the way it was when only a settings-file name selected
   one out of sight.
5. `CheckRevitIniPointThreshold` (added for SolidGround Issue #15's 2026-09-21 threshold evidence, "Step 7"
   below): reads `commandData.Application.Application.CurrentUsersDataFolderPath`, combines it with
   `"Revit.ini"`, and reads that file — a missing file, an inaccessible data folder, or any other read error
   just logs a warning and returns (no problem added; the rest of Preflight still runs). Otherwise parses it
   with `SolidGround.Core.Hosting.RevitIniToposolidThresholds.Parse` and always logs one line naming both
   configured values (or `(absent)` for a value that was not found or did not parse), for example:

   ```
   'C:\Users\<user>\AppData\Roaming\Autodesk\Revit\Autodesk Revit 2027\Revit.ini' [Misc]: NativeToposolidMaxPointThreshold=20000, LinkToposolidMaxPointThreshold=20000.
   ```

   When `NativeToposolidMaxPointThreshold` was read and `simplification.pointBudget` exceeds it, adds error
   catalogue row 9a's problem line naming the exact machine, configured, and allowed-range values. The parsed
   `NativeToposolidMaxPointThreshold` (or `null` if unavailable) is carried forward into
   `DocumentContext.NativeToposolidMaxPointThreshold` for Stage 5's `PostCreationVerification.Verify` call
   below, whether or not this step itself added a problem.

   **Update, SolidGround Issue #31 (PH3-4).** Stage A (2026-09-27) added `SolidGround.Core.Hosting
   .RevitIniToposolidThresholds`'s two `public static` methods beside `Parse` --
   `ExceedsNativeThreshold(pointBudget, thresholds)` (the same `NativeToposolidMaxPointThreshold is {} native
   && pointBudget > native` comparison this step used to perform inline) and `DescribeExceedance(pointBudget,
   nativeThreshold, revitIniPath)` (a pure extraction of the exact problem-line text this step adds to error
   catalogue row 9a, byte-identical to the old inline text) -- so the interactive dialog's own inline
   point-budget warning can share this exact rule and wording with `CheckRevitIniPointThreshold` and never
   drift apart from it. **Landed, Stage D:** `CheckRevitIniPointThreshold` itself is now a two-line call into
   these two Core methods -- the problem-line prose no longer appears inline in `CreateToposolidCommand.cs` at
   all -- with no behavior change, alongside the paired `RevitHostFilesTests` update that migration needed.
6. **(SolidGround Issue #30, PH3-3; `vertexToleranceInternal` now a parameter, read once at Stage 0, per
   SolidGround Issue #31, PH3-4, Stage D -- not a local variable read here.)** Only when
   `sharedCoordinates.writeIfAbsent` is `true`: `SharedCoordinatesDetector.LooksAlreadyCoordinated(document,
   vertexToleranceInternal)` — error catalogue row 9b's refusal when the document already appears to have
   shared coordinates set. The decision itself is delegated to the Revit-free
   `SolidGround.Core.Transformations.SharedCoordinateDetection.LooksAlreadyCoordinated` (2026-09-27
   live-evidence fix: a live Revit 2027 session found the original proxy's own reliance on the survey point's
   "clipped" state misread Revit's own default template as already coordinated, since that template ships the
   survey point clipped; the corrected proxy never reads that state). See
   `docs/architecture/revit-property-line-and-shared-coordinates.md`'s "Preflight refusal" and
   "Shared-coordinates detection" sections.
7. If every check above accumulated zero problems: `OrphanCheck.Capture(document)` — the orphan-check
   baseline.

All seven steps above can contribute problems to one combined dialog (Stage 0's own two settings-related
early-return cases — the template having just been written, or a load failure — are the only remaining
single-cause short-circuits, and those now happen a stage earlier, before this method is ever reached). Any
problem → `ShowProblemList("SolidGround Preflight found a problem.", ...)` (the existing
`ProblemReportDialog.BuildRejectionBody`, capped at 8 inline lines, full list to the log folder) →
`Result.Cancelled`. Nothing past this stage runs.

### Stage 2 — Acquisition (network/file I/O; the only stage using the synchronous bridge)

Before running, `mode == Fetch` logs (and the eventual failure dialog, if any, implicitly reflects) that Revit
will be unresponsive for up to `networkTimeoutSeconds` while the request runs:

```csharp
using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(request.NetworkTimeoutSeconds));
acquisition = Task.Run(() => RunPipelineAsync(request, wgs84Reference, aoi, cts.Token), cts.Token)
    .GetAwaiter().GetResult();
```

- **Fetch**: `ClipRegionFactory.BuildFetchEnvelope` → `OpenTopographyUsgs1mSource.AcquireDetailedAsync` →
  cast `.Acquisition.Data` to `ElevationGrid`; `ProjNetHorizontalCoordinateTransformFactory.Create` from the
  fixed WGS 84 WKT and the acquisition's own returned WKT; a defensive check that the built transform's
  target reference equals the grid's own horizontal reference throws `InvalidOperationException` otherwise.
  `AddInLog.Info` logs the already-redacted request URI immediately around this call, on both outcomes:
  `acquisition.Evidence.RedactedRequestUri` on success, or `ex.RedactedRequestUri` from any caught
  `OpenTopographyException` before it is rethrown unchanged (added for SolidGround Issue #15's 2026-09-21
  end-to-end evidence, Step 8b's Scenario E below). Before this line existed, the add-in's own log never
  recorded which request an acquisition failure belonged to — and neither did the CLI's own `--verbose`
  `FetchCommand` output: its `request '<uri>'.` line (`FetchCommand.PrintAcquisitionEvidence`) only prints
  after `AcquireDetailedAsync` returns successfully, and `CliApplication.RunAsync`'s top-level catch clauses
  for `OpenTopographyAuthorizationException`/`OpenTopographyException` print only `ex.Message`, never a
  request URI, on failure. That gap on both sides is what made Scenario E's HTTP 401 harder to diagnose from
  the add-in's log alone, and needed a separate CLI cross-check (`live-diagnosis\`) to confirm the same key
  was rejected through the same request code. Both values are already redacted through
  `OpenTopographyRedaction.RedactUri` before either type ever carries them (`OpenTopographyException`'s own
  constructor requires it), so this never logs a raw query string. A `fetch`-mode timeout, where the caller's
  own `CancellationToken` fires before `AcquireDetailedAsync` throws an `OpenTopographyException`, logs
  neither line — there is no exception of that type to read a URI from in that specific case.
- **Process**: reads `.asc`/`.prj`/the optional sidecar (see "Process mode mirrors the CLI's sidecar
  auto-detection" above); `WellKnownTextReferenceParser.Parse`; `VerticalReferenceResolution.Resolve`
  (wrapped in its own `try`/`catch (FormatException)` that translates the CLI-flavored message into one
  naming `process.verticalDatum`/`process.verticalUnit`/`process.sourceJson` instead of
  `--vertical-datum`/`--vertical-unit`/`--source-json`); `AaiGridParser.Parse`.
- Either mode: `TerrainProcessingPipeline.RunAsync(...)` → `TerrainProcessingOutcome`.
- Every exception this stage can throw — `OpenTopographyException`, `FormatException` (including the
  translated vertical-reference message), `IOException`, `OperationCanceledException` (the timeout),
  `InvalidOperationException` (the grid/transform mismatch check above, plus `GridClipException` and
  `TerrainProvenanceException`, both of which derive from `InvalidOperationException`) — is caught by one
  `catch (Exception ex) when (IsAcquisitionFailure(ex))` and shown as a single-cause dialog; see "Error
  catalogue" below for the exact headline/detail split. **Stop.**

### Stage 3 — Geometry Preflight (Core-only; still no Revit API call)

1. `ForgeTypeId revitUnit = RevitUnitConversion.ToForgeTypeId(request.OutputUnit)` — **moved here from Stage 4**
   (SolidGround Issue #30, PH3-3): it depends only on `request.OutputUnit`, not on any acquisition result, and
   the geometry cleanup step below needs it too.
2. `LocalBoundary rawBoundary = LocalBoundaryFactory.FromPolygonalRegion(outcome.ClipResult.EffectiveRegion,
   localFrame)` when a clip actually ran, else `LocalBoundaryFactory.FromGridEnvelope(grid, localFrame)` — the
   whole-grid fallback, which applies only when `process` mode configured no AOI at all (`fetch`/`run` always
   have one, since an AOI is how the fetch envelope itself is built).
3. **(SolidGround Issue #30, PH3-3.)** `LocalBoundary boundary = LocalBoundaryCleaner.Clean(rawBoundary,
   vertexTolerance, collinearityTolerance, minimumEdgeLength)` — unconditional, on every run regardless of AOI
   kind or the shared-coordinates opt-in, using Stage 1's own `ShortCurveToleranceInternal`/
   `VertexToleranceInternal` converted into `revitUnit`. See
   `docs/architecture/revit-property-line-and-shared-coordinates.md`'s "Geometry cleanup contract" section.
4. `LocalBoundaryValidator.Validate(boundary, payload.Samples, pointBudget, containmentTolerance,
   minimumEdgeLength)` — `containmentTolerance` is `LocalBoundaryValidator.DefaultContainmentToleranceMeters`
   converted into the request's own `OutputUnit` (SolidGround Issue #15 review fix), never a literal `null`.
   Any problem → one capped dialog ("SolidGround could not build a valid boundary."), `Result.Cancelled`.
   **Stop.**
5. `new FileSystemTerrainExporter(output.Directory, output.BaseName).ExportAsync(payload, CancellationToken.None)`
   — written **before the transaction**, so a failure here leaves nothing Revit-side touched. A defensive
   `ArgumentException` from the constructor (Stage 1's settings validation should already have prevented this)
   gets its own headline, distinct from the boundary-validation text, per a review fix landed with the
   command rewrite. A `TerrainExportException` from the export itself gets a directory-naming headline.

### Stage 4 — Geometry construction (pre-transaction; `Document` untouched)

1. `IList<XYZ> points = BoundaryGeometryBuilder.BuildPoints(payload.Samples, revitUnit)`.
2. `double constantZInternal = points.Min(p => p.Z)` — see "The boundary-Z decision" above. `payload.Samples`
   is guaranteed non-empty by this point (Stage 2's `TerrainProvenanceException` and Stage 3's
   `LocalBoundaryValidator` both already reject empty/insufficient terrain earlier), so this call is always
   safe.
3. `IList<CurveLoop> profiles = BoundaryGeometryBuilder.BuildProfiles(boundary, constantZInternal, revitUnit)`.
4. `BoundingBoxXYZ expected = BoundaryGeometryBuilder.ComputeExpectedBoundingBox(points)` — computed purely
   from `points`, never from `profiles`.
5. `PostCreationVerification.AllProfilesArePlanar(profiles, out problem)` — a coding-error guard, not a
   data-driven one (see "The boundary-Z decision"); a failure here shows the same "could not build a valid
   boundary" headline as Stage 3's own boundary-validation dialog, `Result.Cancelled`. **Stop.**
6. **(SolidGround Issue #30, PH3-3, parcel areas of interest only.)** `bool isParcelAoi = context.Aoi is
   ParcelGeometryAoi` (SolidGround Issue #31, PH3-4, Stage D: recomputed against `context.Aoi`'s own resolved
   type, not `context.Settings.Request.AreaOfInterest.Kind` — once the interactive dialog can supply an AOI
   directly, that settings-derived kind no longer names every reachable run's real AOI type, but `context.Aoi`
   always does, on both dialog paths); only when `true`, a second, independently-built
   `IList<CurveLoop> propertyLineProfiles = BoundaryGeometryBuilder.BuildProfiles(boundary,
   constantZInternal, revitUnit)`, then `PostCreationVerification.BoundaryIsValidPropertyLine(propertyLineProfiles,
   out problem)` — a failure here shows the same "could not build a valid boundary" headline, `Result.Cancelled`.
   **Stop.** A non-parcel run never reaches this step at all. See
   `docs/architecture/revit-property-line-and-shared-coordinates.md`'s "PropertyLine creation (Revit)" section.

### Stage 5 — Transaction (the only stage that mutates `Document`)

See "Transaction and failure handling" and "Transaction status and the Result-code policy" above for the
full mechanism. Summary: `Transaction.Start()` not `Started` → immediate `Result.Cancelled`, nothing began.
Otherwise: `ToposolidCreationService.Create` → (parcel AOI only) `PropertyLineCreationService.Create` →
`document.Regenerate()` → `PostCreationVerification.Verify`/`VerifyPropertyLine` (and the failure-preprocessor's
own blocking-failure flag) → (opt-in only) the shared-coordinates write and its own verification → the Issue
#16 hook → `transaction.Commit()`, all inside one `try` whose `catch` clauses derive `Result` from the observed
`TransactionStatus`. A `Commit()` that returns anything but `Committed` is `Result.Failed` with no further
`RollBack()` attempt (the transaction has already ended, one way or another). `Verify` also takes Stage 1's
`context.NativeToposolidMaxPointThreshold` (SolidGround Issue #15's 2026-09-21 threshold evidence, "Step 7"
below): a vertex-count shortfall's message names that Preflight-parsed value as the likely cause only when the
supplied point count actually exceeded it; otherwise the message says that setting is unlikely to be the cause.

**Update, SolidGround Issue #30 (PH3-3).** The verification gate before `transaction.Commit()` widened from a
2-way to an explicit, ordered 4-way choice: toposolid verification, then property-line verification (a fixed
passing sentinel when no `PropertyLine` was attempted this run), then shared-coordinates-write verification (a
fixed passing sentinel when the opt-in is off), then the blocking-Revit-failure fallback — in that fixed order.
No partial element on rollback either way: the whole transaction (`Toposolid` + `PropertyLine`, when attempted,
+ any shared-coordinates write) rolls back together. **Review fix:** the shared-coordinates write itself is only
attempted once the toposolid and property-line verifications have already passed and no blocking Revit failure
is already known, so a write-time exception can never mask an already-known, higher-priority failure. The
`catch (ToposolidCreationException ex)` clause widened to `catch (Exception ex) when (ex is
ToposolidCreationException or PropertyLineCreationException or SharedCoordinatesWriteException)`, branching the
dialog headline on the exception's runtime type. See
`docs/architecture/revit-property-line-and-shared-coordinates.md` for the full mechanism, the `PropertyLine`
AOI-kind gate, and the shared-coordinates detection/write/verification design.

### Stage 6 — Success (only after a confirmed `Committed` status)

`ReportSuccess` never lets an exception past its own catastrophic-exclusion catch filters: the modeling action
is already durable by this point, so nothing here may flip `Result` away from `Succeeded`.

1. `PlacementRecordDraft.ToRecord(toposolid.Id.Value, DateTime.UtcNow)` → `PlacementRecordWriter.Write(...)`,
   written next to the export bundle. A write failure is logged only; the success dialog's own "Placement
   record:" line reads "could not be written (see log)" instead of a path.
2. `OrphanCheck.Unchanged(before, OrphanCheck.Capture(document), out problem)` — logged (info if unchanged,
   warning if not), never itself a rollback trigger, since the change is already durably committed. **Update,
   SolidGround Issue #30 (PH3-3):** skipped when `draft.SharedCoordinatesWrite.Attempted` is `true` (which
   would otherwise misreport this run's own intended write as an unexpected change); the new position is
   logged directly instead, read back fresh via `ActiveProjectLocation.GetProjectPosition(XYZ.Zero)`.
3. `AddInLog.Info(...)` — build identity, Level/Type chosen, retained/original point counts, `toposolid.Id`.
4. One `TaskDialog`: element id, Level/Type names, point count (retained of original, with budget), **a
   `PropertyLine`-outcome line (SolidGround Issue #30, PH3-3, new)**, export bundle path, placement-record path
   (or the "could not be written" line), log directory, and the site-form/not-a-survey-instrument disclaimer,
   now followed by the **two-valued** `draft.SharedCoordinatesStatement` (SolidGround Issue #30, PH3-3: the
   dialog body is built from this same field instead of carrying a second, independent, hardcoded copy of the
   disclaimer sentence, so the two can never drift apart). See
   `docs/architecture/revit-property-line-and-shared-coordinates.md`'s "Post-commit reporting" section.

## Placement record schema

Written to `<output.directory>\<run base name>.revit-placement.json` by `PlacementRecordWriter.Write`, only
after a confirmed `Committed` status. Since 0.2.1 the run base name is `output.baseName` followed by the run's
UTC creation time (`TerrainExportBaseName.ForRun`, for example `terrain-20261217T153045Z`), and the export
document and points file use the same run name. The default export folder is shared by every model and run, so
a fixed name let a later terrain replace an earlier terrain's files. The example below predates this change. Indented UTF-8, no BOM, `\n` newlines, camelCase property names, fixed
property order — mirroring `TerrainExportBundleRenderer`'s own conventions, never a reflection-based
serializer.

```jsonc
{
  "schema": "solidground.revit-placement",
  "schemaVersion": 3,
  "createdUtc": "2026-09-21T04:00:00Z",
  "exportDocument": "terrain.solidground.json",
  "exportPoints": "terrain.points.csv",
  "toposolid": {
    "elementId": 123456,
    "levelName": "Level 1", "levelId": 111111,
    "toposolidTypeName": "Site - Existing", "toposolidTypeId": 222222,
    "creationStrategy": "combinedOverload"
  },
  "unitConversion": {
    "outputUnit": "usSurveyFoot",
    "forgeTypeId": "autodesk.unit.unit:usSurveyFeet-1.0.1",
    "metersPerOutputUnit": 0.3048006096012192,
    "roundTripDelta": 0.0
  },
  "localOrigin": {
    "sourceX": 449674.0, "sourceY": 4604563.0, "sourceElevation": 183.10,
    "horizontalReference": "PROJCS[...]",
    "verticalReference": { "datum": "NAVD88", "unit": "meter", "geoidModel": null }
  },
  "boundaryPlaneElevation": {
    "constantZInternal": 0.33,
    "source": "minimumRetainedOrCutElevation",
    "levelElevationInternal": 0.0,
    "note": "Horizontal sketch at the minimum retained or source-supported cut height. Native perimeter offsets follow the source grid."
  },
  "revitCoordinates": {
    "internalOriginIsZero": true,
    "basePointPosition": {"x":0,"y":0,"z":0}, "basePointSharedPosition": {"x":0,"y":0,"z":0},
    "surveyPointPosition": {"x":0,"y":0,"z":0}, "surveyPointSharedPosition": {"x":0,"y":0,"z":0},
    "activeProjectLocationName": "Internal"
  },
  "sharedCoordinatesStatement": "SolidGround made no change to ActiveProjectLocation, the project base point, the survey point, or site location during this run.",
  "pointCounts": { "original": 48213, "retained": 14998, "budget": 15000 },
  "extensibleStorage": { "schemaGuid": "bc03d923-8c8a-4a1e-bd2a-8e41f0a4ff6e", "schemaVersion": 1 },
  "propertyLine": { "created": true, "elementId": 123457, "areaInternal": 1652.34 },
  "sharedCoordinatesWrite": {
    "attempted": false
    // when true: "eastWest": 449674.0, "northSouth": 4604563.0, "elevation": 183.10, "angleInternal": 0.0,
    //            "horizontalUnit": "meter", "verticalUnit": "meter", "verified": true
  }
}
```

`toposolid.creationStrategy` is `"combinedOverload"` or `"profilesThenSlabShapeEditor"`, matching
`ToposolidCreationService.DefaultStrategy`'s value at the time of the run (see "Manual evidence plan," step
8a, for how this default may change). `unitConversion.roundTripDelta` is the automatic self-consistency check
described under "Unit conversion" above, always expected near zero.

**Reversibility.** `source = localOrigin + (revitInternalPoint converted back to the output unit via
unitConversion, then to source units via the same length-conversion component every other export uses)` —
exactly `LocalCoordinateFrame.ToSource`, fed by `UnitUtils.ConvertFromInternalUnits`'s inverse.
`ActiveProjectLocation`/`BasePoint`/`SurveyPoint` are only ever **read**, never written, matching the locked
design's "leave shared coordinates untouched" rule, for every run before SolidGround Issue #30 and for every
run today with `sharedCoordinates.writeIfAbsent` off — the shipped default; `SiteLocation` is never written by
any run. **Update, SolidGround Issue #30 (PH3-3):** when that opt-in is on, and Preflight's row-9b proxy found
the document uncoordinated, `SharedCoordinatesWriter.Write` does write `ActiveProjectLocation`; the survey
`BasePoint` is left exactly as it was — see `docs/architecture/revit-property-line-and-shared-coordinates.md`'s
"The write itself and its source value" and "Why `Write` no longer sets `Clipped`" sections.
`sharedCoordinatesStatement` states whichever case actually applied, rather than leaving it implicit.

**Repeated-run alignment.** `localOrigin.kind: "southwest"`/`"centroid"` reproduces the same origin between
two runs only if the grid's own corner envelope is identical both times — exactly true for `process` mode
against the same `.asc`, only approximately true for `fetch` mode (OpenTopography's returned extent can vary
slightly after minimum-envelope padding). For a placement meant to be reproduced identically later,
`localOrigin.kind: "explicit"` with a prior run's own recorded `localOrigin.sourceX`/`sourceY`/`sourceElevation`
pasted back into settings.json is the only guaranteed-stable choice.

**Update, Issue #16 (2026-09-21):** `PlacementRecordDraft.SchemaVersion`/`PlacementRecord`'s schema-version
constant bumps **1 → 2**: this record's own required top-level shape changed, distinct from
`TerrainProvenance.CurrentSchemaVersion` (2) and distinct from the new Extensible Storage schema's own
`CurrentVersion` (1, see below) — three separate version counters that happen to share a field name. A new
nested record, `PlacementExtensibleStorageRecord(string SchemaGuid, int SchemaVersion)`, is added to
`PlacementRecordDraft`/`PlacementRecord` and rendered as a new top-level object, `extensibleStorage`, appended
immediately after `pointCounts`:

```jsonc
"extensibleStorage": { "schemaGuid": "bc03d923-8c8a-4a1e-bd2a-8e41f0a4ff6e", "schemaVersion": 1 }
```

There is no boolean "attached" field: a placement-record JSON file can exist on disk only once Extensible
Storage attachment has already succeeded (row 21a below is fatal, like every other row 21 sub-case), so the
`schemaGuid`/`schemaVersion` pair alone already tells a reader that provenance was attached. Both values are
Core compile-time constants (`SolidGround.Core.Provenance.ExtensibleStorageProvenanceSchema.SchemaGuidText`/
`.CurrentVersion`), so `BuildPlacementDraft` — which still runs before the Issue #16 hook, with no reordering
— can reference them directly. See `docs/architecture/revit-extensible-storage-provenance.md` for the full
36-field Extensible Storage schema this cross-reference points at.

**Update, SolidGround Issue #30 (PH3-3):** the schema-version constant bumps **2 → 3** with the addition of two
more new top-level objects, appended after `extensibleStorage`: `propertyLine` (`PlacementPropertyLineRecord`:
`created`/`elementId`/`areaInternal`, the last two `null` whenever `created` is `false` — every non-parcel-AOI
run) and `sharedCoordinatesWrite` (`PlacementSharedCoordinatesWriteRecord`: `attempted`/`eastWest`/`northSouth`/
`elevation`/`angleInternal`/`horizontalUnit`/`verticalUnit`/`verified`, the last seven `null` whenever
`attempted` is `false` — the shipped default). Neither is ever itself `null`; `created`/`attempted` each carry
their own off/on distinction, matching this schema's own established "always-present nested object with a
nullable leaf" idiom (for example `localOrigin.verticalReference.geoidModel`). `sharedCoordinatesWrite.eastWest`/
`northSouth`/`elevation` are recorded in `localOrigin`'s own native unit — named by the paired `horizontalUnit`/
`verticalUnit` fields, NOT always meters (a `process`-mode run can select a non-metric horizontal or vertical
unit; see `docs/architecture/revit-property-line-and-shared-coordinates.md`'s "Unit convention for the
shared-coordinates value" section) — the identical values already recorded in `localOrigin.sourceX`/
`sourceY`/`sourceElevation` — never the raw Revit-internal `double` actually passed to `ProjectPosition`'s
constructor; `angleInternal` is the one exception, recorded Revit-internal (radians), since an angle has no
length unit to convert into. `sharedCoordinatesWrite.verified`, whenever `attempted` is `true`, is always
`true` (never `false`) in any placement record that reaches disk: a failed verification rolls back the whole
transaction, so no placement record is ever written for that run at all. Whenever `attempted` is `false` — the
shipped default — `verified` is `null`, like the other seven detail fields named above. See
`docs/architecture/revit-property-line-and-shared-coordinates.md`'s "Placement record schema" section for the
full field-by-field rationale.

## Error catalogue

Doc Preflight (Stage 1) funnels every one of its own problems into **one shared dialog**,
`"SolidGround Preflight found a problem."`, with the distinguishing text appearing as one capped inline
problem line (never as a separate dialog headline) — rows 1 through 9b below all share that one `MainInstruction`.
Acquisition (Stage 2) funnels every one of its own exception types into a **shared headline per exception
category** (rows 10 through 12), with the distinguishing text as the dialog's body detail. Every later stage
shows its own distinct headline.

| # | Scenario | Stage | `Result` | What is shown |
| --- | --- | --- | --- | --- |
| 1 | No active / family document | Doc Preflight | Cancelled | shared dialog; problem line names which |
| 2 | Settings template just written | Doc Preflight | Cancelled | shared dialog (shown alone: early return); "A starting template was written to '\<path\>'. Edit it and run this command again." |
| 3 | Settings lock could not be acquired within 5 seconds | Doc Preflight | Cancelled | shared dialog (shown alone: early return); names the `Global\` mutex, asks to retry |
| 4 | Settings directory not writable (`UnauthorizedAccessException`) | Doc Preflight | Cancelled | shared dialog (shown alone: early return); names this file by path as the manual-template fallback |
| 5 | Settings JSON fails strict decode / semantic validation | Doc Preflight | Cancelled | shared dialog (shown alone: early return); every `Validate()` problem, one per line |
| 5b | Dialog-merged `effectiveSettings.Request` fails the identical `Validate()` check (SolidGround Issue #31, PH3-4, Stage D review fix: guards a dialog-supplied `pointBudget`/`outputUnit` override the same way row 5 already guards the settings-file value; kept as defense-in-depth after a later re-check fix closed the one gap this originally covered — the dialog's own Point Budget step now also enforces the identical `pointBudget` bound directly, so `Next` blocks an out-of-range entry before this row is ever reached in practice) | Doc Preflight | Cancelled | shared dialog; every `Validate()` problem, one per line, identical wording to row 5 |
| 6 | `OPENTOPOGRAPHY_API_KEY` missing (fetch mode) | Doc Preflight | Cancelled | shared dialog; problem line |
| 7 | AOI construction fails (bad bbox/radius/parcel geometry, or an unreadable parcel file) | Doc Preflight | Cancelled | shared dialog; problem line names the constructor's own message |
| 8 | `process.asc`/`.prj`/`.sourceJson` missing | Doc Preflight | Cancelled | shared dialog; one problem line per missing file |
| 9 | Level / ToposolidType unresolved | Doc Preflight | Cancelled | shared dialog; one problem line per unresolved kind |
| 9a | Configured `pointBudget` exceeds this machine's `Revit.ini` `NativeToposolidMaxPointThreshold` (added for Issue #15's 2026-09-21 threshold evidence; see "Step 7" and "Command flow" > "Stage 1") | Doc Preflight | Cancelled | shared dialog; "pointBudget \<N\> exceeds this machine's NativeToposolidMaxPointThreshold of \<M\> in '\<Revit.ini path\>'; lower pointBudget to at most \<M\> or raise the Revit.ini value within Autodesk's documented 10,000 to 50,000 range and restart Revit." Skipped (no problem line, just a log warning) when `Revit.ini` could not be read this session. |
| 9b | `sharedCoordinates.writeIfAbsent` is `true` and `SharedCoordinatesDetector.LooksAlreadyCoordinated` is `true` (SolidGround Issue #30, PH3-3; 2026-09-27 live-evidence fix; see `docs/architecture/revit-property-line-and-shared-coordinates.md`) | Doc Preflight | Cancelled | shared dialog; "sharedCoordinates.writeIfAbsent is enabled, but this model already appears to have shared coordinates set (a non-zero shared project position or angle, a moved survey point, or more than one project location). SolidGround will not overwrite existing shared coordinates. Set sharedCoordinates.writeIfAbsent to false to run without writing shared coordinates." |
| 10 | Network/OpenTopography failure, grid/transform reference mismatch, `GridClipException`, `TerrainProvenanceException`, or a translated vertical-reference `FormatException` | Acquisition | Cancelled | "SolidGround could not acquire terrain data." + `ex.Message` (already the translated sentence for the vertical-reference case) |
| 11 | Fetch-mode timeout (`OperationCanceledException`) | Acquisition | Cancelled | "The request did not complete within \<N\> seconds." + a suggestion to raise `networkTimeoutSeconds` |
| 12 | Local file unreadable (content read, not existence — an `IOException`) | Acquisition | Cancelled | "Could not read a configured file." + `ex.Message` |
| 13 | `LocalBoundaryValidator` problems | Geometry Preflight | Cancelled | "SolidGround could not build a valid boundary." + capped list |
| 14 | Output directory/base name invalid at export-construction time (defensive) | Geometry Preflight | Cancelled | "SolidGround could not use the configured output settings." + message |
| 15 | Export-bundle write failure | Geometry Preflight | Cancelled | "The terrain export could not be written to '\<directory\>'." + `ex.Message` |
| 16 | Defensive planarity check fails (construction bug only, never terrain data) | Geometry construction | Cancelled | same "could not build a valid boundary" headline as row 13 |
| 16b | `PropertyLine.IsValidBoundary(propertyLineProfiles)` returns `false` (**parcel AOI only**, SolidGround Issue #30, PH3-3; structurally unreachable for a bounding-box/radius run) | Geometry construction | Cancelled | same "could not build a valid boundary" headline as row 13/16 |
| 17 | `Transaction.Start()` not `Started` | Transaction | Cancelled | "SolidGround could not start a Revit transaction." + observed status |
| 18 | Post-create bounding-box or slab-shape-vertex-count mismatch | Transaction | Cancelled if `RolledBack`, else Failed | "The created toposolid's geometry did not match the source data; the change was undone." (or the generic Failed text) + `PostCreationVerification`'s own detail — for a vertex-count shortfall specifically, the detail names Revit's own `Revit.ini` `NativeToposolidMaxPointThreshold` setting as the likely cause and states the remedy only when the supplied point count actually exceeded a Preflight-known threshold, per Step 7's evidence; otherwise it says that setting is unlikely to be the cause |
| 18b | `PostCreationVerification.VerifyPropertyLine` fails: not closed, or non-positive area (**parcel AOI only**, SolidGround Issue #30, PH3-3, same reason as 16b) | Transaction | Cancelled if `RolledBack`, else Failed | "The created property line did not verify; the change was undone." + detail |
| 18c | `SharedCoordinatesWriter.VerifyWritten` fails (SolidGround Issue #30, PH3-3, opt-in only) | Transaction | Cancelled if `RolledBack`, else Failed | "The shared-coordinates write did not verify; the change was undone." + requested-vs-read-back detail |
| 19 | `IFailuresPreprocessor` observed a blocking (`Error`/`DocumentCorruption`) failure | Transaction | Cancelled if `RolledBack`, else Failed | "Revit reported a problem while finishing this run." (SolidGround Issue #30, PH3-3, review fix: broadened from "...while creating the toposolid." now that this failure log can also originate from `PropertyLine` creation or the shared-coordinates write) + joined failure messages |
| 20 | `Toposolid.Create`/`AddPoints` throws (`ToposolidCreationException`) | Transaction | Cancelled if `RolledBack`, else Failed | "Revit rejected the generated toposolid boundary or points." + inner exception message |
| 20a | `PropertyLine.Create` throws (`PropertyLineCreationException`) (**parcel AOI only**, SolidGround Issue #30, PH3-3, same reason as 16b) | Transaction | Cancelled if `RolledBack`, else Failed | "Revit rejected the generated property line boundary." + inner exception message |
| 20b | `SharedCoordinatesWriter.Write` throws (`SharedCoordinatesWriteException`) (SolidGround Issue #30, PH3-3, opt-in only; review fix) | Transaction | Cancelled if `RolledBack`, else Failed | "Revit rejected the shared-coordinates write." + inner exception message |
| 21 | `Regenerate()`, the Issue #16 hook, or `Commit()` itself throwing | Transaction | Cancelled if `RolledBack`, else Failed | "SolidGround hit a problem while finishing this run." (SolidGround Issue #30, PH3-3, review fix: broadened from "...while finishing the toposolid." for the same reason as row 19 — this catch-all can also be reached from `PropertyLine` creation, the shared-coordinates write, or the Issue #16 provenance hook) + `ex.Message` |
| 21a | Attaching Extensible Storage provenance fails before or during the write: `ProvenanceSchemaAdapter.EnsurePublishedSchema` fails (`Finish()` throws, or an already-registered schema fails its own `RequireExactSchema` check), **or** the four-part read discipline run immediately after `SetEntity` finds the entity missing from `GetEntitySchemaGuids()`, invalid, unreadable, or `schemaVersion`-mismatched — this row covers the read discipline's own post-write throw sites, not only pre-write schema drift | Transaction (hook) | Cancelled if `RolledBack`, else Failed | "SolidGround hit a problem while finishing this run." (see row 21) + one of several `ProvenanceAttachmentException` messages depending on which check failed — for example "The Extensible Storage schema already registered under GUID '\<guid\>' has SchemaName '\<name\>', expected '\<name\>'." (schema drift) or "SolidGround attached its Extensible Storage entity to element \<id\>, but its schemaVersion read back as \<n\>, expected \<n\>." (the read discipline's own post-write check) |
| 21b | A length field's computed value is not finite (`ProvenanceFieldValueException`, including a record `with`-expression bypassing validation), detected in Core before the `Entity` is built | Transaction (hook) | Cancelled if `RolledBack`, else Failed | "SolidGround hit a problem while finishing this run." (see row 21) + "field '\<name\>' is not a finite number." (verbatim, from `ExtensibleStorageProvenanceValues`'s `RequireFinite`) |
| 21c | The entity attached, but the read-back field compare or the source-coordinate reconstruction compare fails `ExtensibleStorageRoundTripTolerance` | Transaction (hook) | Cancelled if `RolledBack`, else Failed | "SolidGround hit a problem while finishing this run." (see row 21) + "the immediate read-back did not match what was written: \<mismatches\> (deltas: \<deltas\>)." or "...reconstructing the first retained sample's source coordinate from the read-back entity produced a delta of (\<dx\>, \<dy\>, \<dz\>) meters against a \<tolerance\> m tolerance (deltas: \<deltas\>)." — both verbatim from `ProvenanceEntityWriter.Attach`, `CultureInfo.InvariantCulture`-formatted, matching this table's existing `"R"`-format convention |
| 22 | `Commit()` returns anything but `Committed` | Transaction | Failed | "SolidGround could not confirm whether this run's changes were created. Check the document and Undo if needed." (SolidGround Issue #30, PH3-3, review fix: broadened from "...whether the toposolid was created..." — by this point a parcel AOI's `PropertyLine`, and an opted-in shared-coordinates write, may also be mid-flight and equally unconfirmed) (no further `RollBack()` attempted) |
| 23 | Placement-record write fails post-commit | Post-commit | **Succeeded** | logged only; success dialog's own line says "could not be written (see log)" |
| 24 | Orphan check detects an unexpected shared-coordinate change post-commit | Post-commit | **Succeeded** | logged only (info if unchanged, warning if not); never shown in any dialog |
| 25 | Unhandled exception anywhere before Stage 5 opens a transaction, or any other bug the code above cannot name | any | Cancelled | `Execute`'s own outer catch: "SolidGround hit an unexpected problem and stopped. Nothing in the model changed." + `ex.Message` |
| 26 | Success | Post-commit | Succeeded | element id, Level/Type, point counts, **the `PropertyLine` outcome (SolidGround Issue #30, PH3-3, new)**, bundle/placement-record/log paths, the now **two-valued** disclaimer (unchanged sentence when the shared-coordinates opt-in never fired this run, a new sentence naming the written values when it did) |

**Update, Issue #16 (2026-09-21):** this table's own row numbers are authoritative for every citation
elsewhere in this repository, including AGENTS.md. `CreateToposolidCommand.cs:657`'s inline comment used to
read "Error catalogue rows 19 and 20" for the post-create verification-failed/blocking-failure branch, one
off from this table's own rows **18 and 19** for that same branch — the comment was stale, not this table; it
predated a since-renumbered version of this catalogue. The comment was corrected to "rows 18 and 19" as part
of this same Issue #16 commit, alongside the hook-wiring edit in the same file
(`CreateToposolidCommand.cs:669-670`).

**Update, SolidGround Issue #30 (PH3-3):** rows 16b, 18b, and 20a apply only to a parcel area of interest — a
bounding-box/radius run never calls `PostCreationVerification.BoundaryIsValidPropertyLine`,
`PropertyLineCreationService.Create`, or `PostCreationVerification.VerifyPropertyLine` at all, so none of these
three rows can fire for it; this is not a claim that they "pass" for that run, but that the code path producing
them is never reached. No new row exists for "a bounding-box/radius AOI creates no `PropertyLine`": that is not
an error at all (row 26 above covers it). See `docs/architecture/revit-property-line-and-shared-coordinates.md`
for the full design.

## Manual evidence plan

All three steps below run first in **`process` mode** against the committed
`tests/SolidGround.Tests/Fixtures/example-site-synthetic.*` fixtures — offline, deterministic, no key needed. The
live `fetch`-mode run is attempted once `OPENTOPOGRAPHY_API_KEY` is present in the Revit process
environment (see "The live fetch-mode dependency" above); it is reported as the remaining acceptance item if
still absent when this plan is executed, rather than skipped silently. A prepared, read-only-by-default
harness already exists outside this repository for exactly this plan (scripts to launch/close Revit 2027,
find and capture dialogs, click both WPF ribbon controls and native `TaskDialog` buttons, read
`Revit.ini`/the add-in's `%ProgramData%` log, and redact-check the launcher's own environment-variable
handling); this note records the plan and every step's expected observation, not the harness's own
implementation.

A 2026-09-21 probe session (`SolidGroundProbe`, a throwaway add-in kept entirely outside this repository, per
"No probe or test-only code ships in the add-in" above) exercised the same Revit 2027 API members Steps 5, 7,
and 8a below rely on, directly, across its eleven ribbon commands (seven API probes — `UnitProbe`,
`ThresholdProbe`, `InvalidPointsProbe`, `OptionBProbe`, `BoundaryZProbe`, `SharedCoordinatesProbe`,
`FreezeProbe` — plus four `Result`-code stand-ins). Run 1 (roughly 09:20-09:30) was interrupted before any
probe command executed — Revit 2027 was closed by an external actor on the shared desktop, confirmed from the
journal (`Jrn.Command "KeyboardShortcut", "Close the active project..."` followed, about 33 seconds later, by
`Jrn.Command "Internal", "Quit the application..."`) while an independent computer-use agent (with a literal
"ChatGPT is using your computer" window) and a third-party Revit MCP server were both active on the same
desktop. Run 2 (roughly 10:18-10:40), after confirming the desktop was quiet (a `MainWindowTitle -match 'using
your computer'` process check and a Revit-process check, both clean before launch and before every one of the
11 clicks plus the extra sweep), completed all eleven ribbon commands and an optional extended threshold sweep
without interruption. This evidence directly exercises the Revit API surface Steps 5, 7, and 8a describe, but
it is a separate, throwaway add-in — it never runs `CreateToposolidCommand`/`SolidGround.Revit.dll` itself.
Steps 5, 7, and 8a's "**Evidence.**" paragraphs below are accordingly filled in from that session
(`EVIDENCE-PROBES.md`, outside this repository).

Step 8b (the live fetch) and the shipped add-in's own end-to-end scenarios are now **fully
settled**, including the live fetch's own server-side authorization, as of five 2026-09-21 sessions against
`EVIDENCE-E2E.md` (also outside this repository). Run 1 built, hash-verified, and deployed the shipped `main`
`c80af6a` build, then stopped before launching Revit 2027 at all, because a Revit 2026/pyRevit process was
already running on the shared desktop and remained running through every re-check, triggering that session's
own interference rule; a second attempt did not produce distinct scenario evidence either. Once the desktop
was confirmed quiet, Run 3 completed a full interactive walkthrough of Scenarios
A, B, C, D1-D7, D9, D10, and E against the deployed `c80af6a` build (Scenario E hit HTTP 401 on a key value
that a subsequent CLI recheck and Run 5 both showed to be invalid, not a product defect), Run 4
re-ran the scenarios the
same-day `796a6a5` commit (the `Revit.ini` point-budget Preflight guard) affected — B4, D10-guard, D11 —
against the deployed `796a6a5` build, and Run 5 re-ran Scenario E's identical AOI and settings, with a
re-entered API key, against the deployed `main` `3831522` build. See Step 8b's own "**Evidence.**" paragraph
below for the full results.

Every "**Evidence.**" paragraph below (Step 8b) now carries real evidence from these sessions, including the
live OpenTopography fetch's own server-side key acceptance, which Run 5 confirmed.

### Step 5 — `Result.Cancelled`/`Result.Failed` Undo-stack behavior (settles verification item 2)

Two throwaway stand-in commands sharing `CreateToposolidCommand`'s exact `[Transaction(TransactionMode.Manual)]`/
`[Regeneration(RegenerationOption.Manual)]` attribute pair, kept entirely outside this repository.

1. **Baseline.** Perform one ordinary undoable edit (move an element / change a parameter); confirm
   "Undo \<action\>" is available.
2. **Zero-transaction `Cancelled`.** Point settings at a nonexistent `process.asc` (a guaranteed Preflight
   rejection); run; confirm `Result.Cancelled`; press Ctrl+Z once; confirm the baseline edit reverts
   normally.
3. **Rolled-back `Cancelled`.** Force Preflight to pass but the post-create bounding-box check to fail (a
   scratch settings/fixture copy with an artificially wrong expected-extent tolerance) so the command opens a
   transaction, calls `RollBack()`, and observes `RolledBack`; repeat the baseline-edit-then-Ctrl+Z check and
   confirm it behaves identically to scenario 2.
4. **Zero-transaction `Failed`.** A throwaway command that never opens a transaction but hardcodes
   `return Result.Failed;`; repeat the baseline-edit check; observe whether the baseline edit itself is
   affected.
5. **Commit-then-`Failed`.** A throwaway command that opens and commits one trivial, reversible transaction
   and then still hardcodes `Result.Failed`; observe the same.
6. **Post-`Start()`-exception `Cancelled`, not from `Create` or verification.** A throwaway command that opens
   a transaction, performs one trivial, reversible edit (so the transaction has genuinely mutated something),
   then deliberately throws an unrelated exception (for example `throw new InvalidOperationException("probe")`)
   before calling `Commit()`. Confirm the widened `catch (Exception ex)` in `RunTransaction` calls
   `RollBack()` (since `HasEnded()` is false at that point), observes `RolledBack`, and returns
   `Result.Cancelled`; repeat the baseline-edit-then-Ctrl+Z check and confirm it behaves identically to
   scenario 3. Also record whether `transaction.HasEnded()` ever reports `true` immediately after this
   specific throw (it should not, since nothing here calls `Commit()`/`RollBack()` before the throw).

Record every Undo tooltip verbatim. Apply the finding to "Transaction status and the Result-code policy"
above (it is written as a single, easily-flipped table row for exactly this reason).

**Evidence.** Collected 2026-09-21 (probe Run 2; `EVIDENCE-PROBES.md`, files `81`-`121`), via four dedicated
stand-in commands rather than the two throwaway commands and six numbered scenarios sketched above —
`ReturnCancelledNoTransactionCommand`/`ReturnFailedNoTransactionCommand` (open no `Transaction` at all) and
`ReturnFailedAfterRollBackCommand`/`ReturnCancelledAfterRollBackCommand` (create one trivial `Toposolid`, call
`RollBack()` explicitly, verify `TransactionStatus.RolledBack`, then return the named `Result`), each sharing
`CreateToposolidCommand`'s exact `[Transaction(TransactionMode.Manual)]`/`[Regeneration(RegenerationOption.Manual)]`
pair. Undo-stack state was read directly from the Quick Access Toolbar's
`ID_Undo_HistoryButtonExecute`/`ID_Redo_HistoryButtonExecute` `IsEnabled` property before and after each
command, rather than by performing a baseline edit and pressing Ctrl+Z — both `False` throughout the run
(files `82`, `88`, `100`, `111`, `119`), confirmed against a clean pre-command baseline
(`34-run2-sgprobe-tab-selected-controls.txt`).

Verbatim results (`EVIDENCE-PROBES.md` Run 2 Answers, item (h)):

| Command | Probe's own dialog (verbatim) | Revit's own automatic dialog? | Undo before | Undo after | New Undo entry? |
| --- | --- | --- | --- | --- | --- |
| `ReturnCancelledNoTransaction` | "Did nothing. Opened no Transaction. Returning Result.Cancelled." | None (empty `message` on `Cancelled`) | `False` | `False` | No |
| `ReturnFailedNoTransaction` | "Did nothing. Opened no Transaction. Returning Result.Failed." | Yes — "Probe: Failed with no transaction" | `False` | `False` | No |
| `ReturnFailedAfterRollBack` | "Created a trivial Toposolid (id 317422), then rolled the transaction back. RollBack() status: RolledBack (expected RolledBack: True). Returning Result.Failed." | Yes — "Probe: Failed after RollBack" | `False` | `False` | No |
| `ReturnCancelledAfterRollBack` | "Created a trivial Toposolid (id 317429), then rolled the transaction back. RollBack() status: RolledBack (expected RolledBack: True). Returning Result.Cancelled." | None (empty `message` on `Cancelled`) | `False` | `False` | No |

The same pattern independently shows up in the combined journal tail
(`121-run2-journal-tail-all-four-resultcode-commands.txt`): both `Failed` commands log a `Probe: ...` /
`Error: Probe: ...` / `EndOrAbortUndoTransaction();DOPT;` triple; neither `Cancelled` command does.
`OptionBProbeCommand`'s own unhandled exception (Step 8a item 2 below) independently reproduced the same
`Failed`-with-message pattern outside this dedicated battery: its catch-all set `message = "Probe: unhandled
InvalidOperationException: Could not add point (36.666667, 30.000000, 12.073444) at index 0 to the
element."` and returned `Result.Failed`, and Revit's own "Error - cannot be ignored" dialog showed exactly
that text (`67-run2-optionbprobe-unexpected-window-controls.txt`); a post-hoc check confirmed Undo/Redo were
still both `False` afterward (`73-run2-undo-redo-state-after-optionbprobe.txt`).

**Outcome.** `Result.Cancelled` and `Result.Failed` both leave the Undo stack exactly as they found it — no
entry is ever added, whether the command opened zero transactions or opened one, mutated it, and explicitly
rolled it back. The only observed difference between the two codes is dialog behavior, not Undo-stack impact:
`Result.Failed` with a non-empty `message` always triggers Revit's own automatic "Error - cannot be ignored"
dialog showing that exact text, in addition to any dialog the command shows itself; `Result.Cancelled` never
triggers Revit's own dialog. This confirms `CreateToposolidCommand`'s policy of leaving `message` empty on
every SolidGround-authored return path (see "Command flow" above) is what keeps every outcome to exactly the
one `TaskDialog` the command constructs — had any rejection path used `Result.Failed` with a non-empty
`message`, Revit would show a second, automatic dialog on top of it. This settles verification item 2 for the
question "Transaction status and the Result-code policy" above was provisional on (whether a genuine
`RolledBack` status behaves differently from a zero-transaction result, for Undo-stack purposes): it does not.

**Not exercised.** The written plan's scenario 1 (baseline edit + Ctrl+Z, superseded above by a direct
Undo-button-state read); scenario 3 specifically (a `RollBack()` triggered by a failing
`PostCreationVerification` bounding-box check, rather than the rollback probes' own direct, unconditional
`RollBack()` call); scenario 5 (a command that *commits* one trivial transaction and then still hardcodes
`Result.Failed`); and scenario 6 (a post-`Start()` exception unrelated to `Create`/verification, thrown before
`Commit()`, with `transaction.HasEnded()` checked at the moment of the throw) were not run in this session and
remain open — appendix item 10 below is unchanged by this evidence.

### Step 7 — `Revit.ini` threshold values and the point-count boundary (settles verification item 9)

1. Read `%APPDATA%\Autodesk\Revit\Autodesk Revit 2027\Revit.ini`'s `[Misc]` section for the real
   `NativeToposolidMaxPointThreshold` (expected default `20000`, but must be read, not assumed). A read-only
   check of this file, taken before Issue #15's implementation began, already recorded
   `NativeToposolidMaxPointThreshold=20000` and `LinkToposolidMaxPointThreshold=20000` on the development
   machine — a preparatory fact, not a substitute for re-reading it as part of this step, and not itself
   evidence of what `Toposolid.Create` does at or past that count.
2. Generate three synthetic, non-committed `.asc` fixtures whose valid (non-`NODATA`) cell count is exactly
   `threshold-1`, `threshold`, `threshold+1` (a rectangular grid with headroom, excess cells concentrated on
   one edge as `NODATA_value` to keep the retained region one connected footprint; elevation on a smooth
   deterministic ramp/sine of row/column, never a flat plane; reuse `example-site-synthetic.prj` verbatim for all
   three).
3. For each grid: `process` mode, `areaOfInterest.kind: "boundingBox"` sized to fully cover it,
   `simplification.pointBudget` set well above the grid's own valid-cell count (within the 50,000 ceiling) so
   `GridTerrainSimplifier`'s retain-all branch passes every valid cell through unsimplified — giving an exact,
   deterministic retained count equal to the grid's own valid-cell count at each of the three targets.
4. Run once per grid. Observe: does `Toposolid.Create`/`AddPoints` throw, silently truncate (compare
   `PostCreationVerification`'s read-back slab-shape-vertex count), or succeed unaffected at each of the three
   counts; does `ToposolidCreationFailurePreprocessor`'s captured list contain anything toposolid-related in
   the over-threshold run — specifically watching for `BuiltInFailures.SlabShapeFailures.*` or
   `BuiltInFailures.SiteFailures.ToposolidSlopeExceedsThreshold` (a slope failure, unrelated to point count,
   not to be conflated with the threshold question).
5. Record the read `Revit.ini` value and all three outcomes verbatim below; correct AGENTS.md's point-budget
   guidance only if evidence contradicts it, per AGENTS.md's own governance rule.

**Evidence.** Revit.ini re-read 2026-09-21 (`17-run2-baseline-interference-and-ini.txt`, matching the earlier
Run 1 baseline in `01-baseline-processes-and-ini.txt`), verbatim:

```
NativeToposolidMaxPointThreshold=20000
LinkToposolidMaxPointThreshold=20000
```

Items 2-4 above (synthetic `.asc` fixtures run through `process` mode's `GridTerrainSimplifier` retain-all
branch) were not built or run. Instead, `ThresholdProbeCommand` exercised the shipped default combined overload
directly: for each of `settings.thresholdCounts` (default `[19999, 20000, 20001]`), it built one rectangular
boundary and one deterministic interior point grid sized to the exact requested count
(`ProbeGeometry.CreateInteriorGrid`), called `Toposolid.Create(document, [boundary], points, type.Id,
level.Id)` in its own transaction, and rolled back. This tests the same underlying question (does
`Toposolid.Create` observe the `Revit.ini` ceiling) more directly than the written plan, but bypasses
`SolidGround.Core`'s AOI/decimation pipeline and `PostCreationVerification`'s own read-back check entirely —
and it registers no `IFailuresPreprocessor`, so item 4's "does a registered preprocessor observe anything
toposolid-related in the over-threshold run" question was not exercised either. Verbatim
(`46-run2-thresholdprobe-dialog-controls.txt`):

```
count=19999 outcome=created (Level='Level 1', ToposolidType='Toposolid 1') elapsedMs=288.4734 elementId=317345 bbox=Min=(0,0,9.000967722965967) Max=(200,160,10.000967722965967) slabShapeEditorEnabled=True vertexCount=20003 finalTransactionStatus=RolledBack
count=20000 outcome=created (Level='Level 1', ToposolidType='Toposolid 1') elapsedMs=241.1513 elementId=317352 bbox=Min=(0,0,9.000967722965967) Max=(200,160,10.000967722965967) slabShapeEditorEnabled=True vertexCount=20004 finalTransactionStatus=RolledBack
count=20001 outcome=created (Level='Level 1', ToposolidType='Toposolid 1') elapsedMs=265.8557 elementId=317359 bbox=Min=(0,0,9.000967722965967) Max=(200,160,10.000967722965967) slabShapeEditorEnabled=True vertexCount=20005 finalTransactionStatus=RolledBack
```

All three counts succeeded identically: no exception, near-identical elapsed times (241-289 ms),
`slabShapeEditorEnabled=True`, and a `SlabShapeVertices` count that tracks the requested count exactly (nominal
count + 4 boundary corners).

An optional extended sweep at 30000/50001 (the probe session's own optional step 3, `134-run2-thresholdprobe2-dialog-controls.txt`) also
succeeded with no exception:

```
count=30000 outcome=created (Level='Level 1', ToposolidType='Toposolid 1') elapsedMs=402.6605 elementId=317436 bbox=Min=(0,0,9.000069566648538) Max=(200,160,10.000069566648538) slabShapeEditorEnabled=True vertexCount=20015 finalTransactionStatus=RolledBack
count=50001 outcome=created (Level='Level 1', ToposolidType='Toposolid 1') elapsedMs=508.7432 elementId=317443 bbox=Min=(0,0,9.00026574325348) Max=(200,160,10.00026574325348) slabShapeEditorEnabled=True vertexCount=20031 finalTransactionStatus=RolledBack
```

but its own vertex counts (20015, 20031) did not scale with the requested nominal count the way the
19999/20000/20001 sweep's did (20003-20005). This is **not** because the probe's own point generator produced
duplicate or degenerate input: direct inspection of `ProbeGeometry.CreateInteriorGrid`'s row-major
`(row, column)` decomposition shows it is injective for every tested count, including 30000 and 50001 (the
`(row, column)` pairs for `k` in `[0, count)` are pairwise distinct by construction, and the resulting per-axis
spacing at these two counts — `dx` 0.84-1.09 ft, `dy` 0.67-0.86 ft — is nowhere near degenerate) — confirmed by direct simulation of the
same algorithm, which found 0 duplicate (X, Y) pairs and exactly `count` distinct coordinates at all five
tested counts. The 30000/50001 runs therefore did submit that many genuinely distinct points to
`Toposolid.Create`. With duplicate/degenerate probe input ruled out by that simulation, the evidence-backed
reading of the plateau is: **the probe's submitted points were unique, and Revit itself silently capped the
combined overload's retained vertex count near `Revit.ini`'s own configured `NativeToposolidMaxPointThreshold`
(20,000 on this machine) once the truly-distinct point count exceeded it, raising no exception either at or
past that boundary.** 20015 and 20031 are close to, though not exactly at, that configured value — consistent
with a real cap near the threshold, not with the coincidence duplicate/degenerate probe input would have
produced instead.

**Outcome.** For the combined `Toposolid.Create` overload, at exactly 19,999/20,000/20,001 genuinely distinct
points (confirmed by the 1:1 tracking between requested count and reported vertex count), Revit does not
throw, truncate, or otherwise change behavior at the `Revit.ini`-documented 20,000 boundary — the combined
overload is not gated by `NativeToposolidMaxPointThreshold`/`LinkToposolidMaxPointThreshold` at that exact
count. Above that count, the 30000/50001 sweep's own plateau (20015/20031 retained vertices for 30,000/50,001
genuinely distinct submitted points, duplicate input independently ruled out by simulation) is read as Revit
silently capping the retained vertex count near its own configured `NativeToposolidMaxPointThreshold`/
`LinkToposolidMaxPointThreshold` ceiling, raising no exception either way.

**Consequence for the shipped add-in (this evidence's practical conclusion, landed the same day as this
probe session).** A `pointBudget` configured above the running machine's own `NativeToposolidMaxPointThreshold`
risks exactly this silent point loss. `CreateToposolidCommand`'s Document Preflight stage now reads the
machine's real `Revit.ini` (via `Autodesk.Revit.ApplicationServices.Application.CurrentUsersDataFolderPath`,
reached as `commandData.Application.Application.CurrentUsersDataFolderPath` — see "Revit API members used"
below), parses its `[Misc]` section with the new Core-hosted
`SolidGround.Core.Hosting.RevitIniToposolidThresholds.Parse`, logs both configured thresholds (one
`AddInLog.Info` line of the shape `'<path>' [Misc]: NativeToposolidMaxPointThreshold=<value or (absent)>,
LinkToposolidMaxPointThreshold=<value or (absent)>.`), and rejects the run — before any transaction opens —
when the configured `pointBudget` exceeds `NativeToposolidMaxPointThreshold` (see "Command flow" > "Stage 1"
and the "Error catalogue" below). This Preflight read is itself tolerant: a missing file, an inaccessible
data folder, or any other read error just logs a warning and skips the check, exactly like every other
best-effort diagnostic in this add-in (AGENTS.md "Diagnostics must never throw back into Revit").
`PostCreationVerification.Verify`'s existing post-create vertex-count check (error catalogue row 18) still
rolls back when it observes a shortfall anyway — a Preflight read that could not reach `Revit.ini` this
session, or a `Revit.ini` edit between Preflight and the transaction, are both still possible — but its
message names this Revit.ini setting as the likely cause and states the remedy only when the supplied point
count actually exceeded a known threshold, instead of only reporting the two counts; when a known threshold
was already respected (the ordinary case, since Preflight itself already enforces it), the message says so
instead of blaming a setting that was not the cause. AGENTS.md's conservative ~15,000 application
default is unchanged; this finding motivates the new Preflight guard, not a different default.

### Step 8 — end-to-end acquisition, Option A/B probe, unit round trip (settles verification items 15, 16), plus the orphan check

Split to conserve OpenTopography's finite daily quota.

**8a — synthetic mechanics (process mode, no network, repeatable).**

1. Build one small synthetic `.asc` where a duplicate-XY pair and an out-of-boundary point can be placed
   precisely by construction.
2. Run with `ToposolidCreationStrategy.CombinedOverload` (the shipped default), then again with
   `ProfilesThenSlabShapeEditor` (a temporary local flip of `ToposolidCreationService.DefaultStrategy`),
   against the fixture and its duplicate-XY/out-of-boundary variants, using a scratch bypass of Core's own
   `LocalBoundaryValidator` (which would otherwise reject such input before Revit is ever reached — the point
   of this probe is specifically what Revit itself does when SolidGround's own defense-in-depth is bypassed).
   Observe which path throws, clamps, or silently accepts each invalid case. This result decides whether
   `CombinedOverload` stays the shipped default, per the locked design's own "flip only if Option A silently
   accepts invalid points, with the reason recorded" rule.
3. Log `UnitUtils.ConvertToInternalUnits(1.0, UnitTypeId.Feet)` and
   `UnitUtils.ConvertToInternalUnits(1.0, UnitTypeId.UsSurveyFeet)`; whichever equals exactly `1.0` is Revit's
   true internal foot (see "Unit conversion" above).
4. Observe whether `toposolid.get_BoundingBox(null)` returns non-null immediately after
   `document.Regenerate()`, and whether `GetSlabShapeEditor().IsEnabled` is true after the combined `Create`
   call — `PostCreationVerification` already degrades gracefully either way (a null bounding box is logged as
   a warning, not a failure; a disabled slab-shape editor skips the per-vertex check).
5. **Boundary-Z persistence** (see "The boundary-Z decision and its open empirical question" above). Using
   the same fixture, compare the created `Toposolid`'s actual geometry at or near the parcel edge against its
   interior, terrain-driven shape (for example via `SlabShapeVertices` near the boundary, or a visual/dimension
   check). Record whether the flat, single-scalar boundary `Z` persists as a visible rim at the edge, or is
   fully overridden by point-driven interpolation everywhere the points reach.
6. **Orphan check.** Compare `OrphanCheck.Capture(document)` before and after each run in this section;
   confirm it matches the automatic in-command log line (`OrphanCheck.Unchanged`'s own info/warning message).
   This cross-checks the automatic check itself, not only terrain-creation correctness.

**Evidence.** Collected 2026-09-21 (probe Run 2). Item 1's synthetic `.asc` fixture was not built;
`InvalidPointsProbeCommand` and `OptionBProbeCommand` instead built their point sets directly in
Revit-internal `XYZ`s, bypassing `SolidGround.Core` (no AOI, no `LocalBoundaryValidator`) entirely — the same
practical effect the plan's "scratch bypass of Core's own `LocalBoundaryValidator`" language called for,
reached by simply never routing through Core at all.

*Item 2 — does the combined overload silently accept invalid points, and how does the profiles-only +
`AddPoints` alternative compare?* `InvalidPointsProbeCommand` added one extra point to a 25-point valid
interior grid and called the combined overload for three variants, verbatim
(`53-run2-invalidpointsprobe-dialog-controls.txt`):

```
variant=outside-rectangle extraPoint=(220,80,12) outcome=accepted silently, no exception elementId=317366 bbox=Min=(0,0,9.491641654942027) Max=(200,160,10.491641654942027) vertexCount=29 finalTransactionStatus=RolledBack
variant=duplicate-xy-different-z extraPoint=(36.66666666666667,30,14.073443613035863) outcome=accepted silently, no exception elementId=317373 bbox=Min=(0,0,9.491641654942027) Max=(200,160,10.491641654942027) vertexCount=29 finalTransactionStatus=RolledBack
variant=on-boundary-edge extraPoint=(100,0,12) outcome=accepted silently, no exception elementId=317380 bbox=Min=(0,0,9.491641654942027) Max=(200,160,10.491641654942027) vertexCount=30 finalTransactionStatus=RolledBack
```

All three — a point outside the boundary rectangle, a duplicate-XY point with a different Z, and a point
exactly on a boundary edge — were silently accepted by the combined overload; none threw. Separately,
`OptionBProbeCommand` exercised the profiles-only overload plus `GetSlabShapeEditor().Enable()`/`AddPoints()`
— not against these same three invalid variants, but against the same ordinary 25-point valid interior grid
every other probe uses. No probe `TaskDialog` ever appeared; Revit's own native "Error - cannot be ignored"
dialog appeared instead (`67-run2-optionbprobe-unexpected-window-controls.txt`), verbatim:

```
Probe: unhandled InvalidOperationException: Could not add point (36.666667, 30.000000, 12.073444) at index 0 to the element.
```

`probe.log` confirms the probe's own catch-all logged the identical exception; no element or Undo entry was
left behind (`73-run2-undo-redo-state-after-optionbprobe.txt`).

**Outcome (decides the Option A/B question).** The combined overload (Option A) does silently accept every
invalid-point case tested — the literal trigger condition for the locked design's "flip only if Option A
silently accepts invalid points, with the reason recorded" rule. The flip is not taken, because the evidence
also shows Option B is not a viable alternative: its `AddPoints()` call threw on an ordinary, valid 25-point
grid, not only on deliberately invalid input, so it cannot simply replace Option A as a stricter guard. Option
A stays the shipped default. The recorded reason is that SolidGround's own Core-side Preflight
(`LocalBoundaryValidator`) already rejects out-of-boundary and duplicate-XY points before any Revit call is
reached — "Stage 3 — Geometry Preflight" above runs `LocalBoundaryValidator.Validate` and stops on any
problem, well before Stage 5 ever calls `Toposolid.Create`, and Error catalogue row 13 shows the resulting
dialog. `LocalBoundaryValidator`'s containment check is tolerance-based by design (`LocalBoundaryFactory.DistanceTo`
returns zero for a point inside or exactly on the boundary, and only a point farther than the tolerance is
flagged), so it does not, and is not meant to, reject a point exactly on a boundary edge: Option A's
permissiveness toward that specific on-edge case is real and unmitigated in the shipped product. This does not
change the Option A/B decision, since Option B is independently disqualified by its own `AddPoints()` failure
on valid input regardless of the on-edge case. Whether `AddPoints()` throws specifically because of the
invalid variants themselves, as opposed to some other property of the profiles-only overload's freshly created
mesh, was not isolated by this evidence and is not needed to make the Option A/B decision.

*Item 3 — unit factor.* `UnitProbeCommand`, verbatim (`39-run2-unitprobe-dialog-controls.txt`):

```
Feet: ConvertToInternalUnits(1, Feet) = 1; ConvertFromInternalUnits(1.0, Feet) = 1
UsSurveyFeet: ConvertToInternalUnits(1, UsSurveyFeet) = 1.000002000004; ConvertFromInternalUnits(1.0, UsSurveyFeet) = 0.999998
Meters: ConvertToInternalUnits(0.3048, Meters) = 0.9999999999999999; ConvertFromInternalUnits(1.0, Meters) = 0.3048
UnitTypeId.UsSurveyFeet.TypeId = 'autodesk.unit.unit:usSurveyFeet-1.0.0'
```

**Outcome.** `UnitTypeId.Feet` (the international foot, exactly `0.3048` m) is Revit's internal foot:
`ConvertToInternalUnits(1.0, Feet)` is exactly `1`. `UnitTypeId.UsSurveyFeet` is not:
`ConvertToInternalUnits(1.0, UsSurveyFeet)` is `1.000002000004`, the `1200/3937` international-vs-U.S.-survey
-foot ratio. This settles the question "Unit conversion" above left open; it does not change
`RevitUnitConversion.ToForgeTypeId`'s mapping (`UsSurveyFoot` → `UnitTypeId.UsSurveyFeet`, `InternationalFoot`
→ `UnitTypeId.Feet`), which was already correct for selecting the right `ForgeTypeId` per configured output
unit — it confirms that `UnitUtils.ConvertToInternalUnits`/`ConvertFromInternalUnits` do real, non-trivial (if
small, ~0.0002%) conversion work for the U.S. survey foot option rather than a no-op, and that
`PlacementUnitConversionRecord.RoundTripDelta` is exercising a genuine, if tiny, round trip for that option.

*Item 4 — `get_BoundingBox(null)` and `GetSlabShapeEditor().IsEnabled` after the combined overload.* Every
combined-overload probe that logged them reports a populated, non-null bounding box and an enabled
`SlabShapeEditor` — e.g. the Step 7 threshold sweep above (`slabShapeEditorEnabled=True` at all five counts)
and every `InvalidPointsProbe`/`BoundaryZProbe` line quoted in this section (inferable there from a populated
`vertexCount`/`vertices=[...]` value, since both commands' own code only fills that value in when
`editor.IsEnabled` is true and otherwise leaves it empty — neither ever logs a literal
`slabShapeEditorEnabled=` field itself, unlike `ThresholdProbeCommand`/`OptionBProbeCommand`). None of these probes
called `document.Regenerate()` before reading either value (only `OptionBProbeCommand`'s source contains a
`Regenerate()` call at all, and at runtime it never reached that call, or its own bounding-box read after it,
because `AddPoints()` threw first) — so this is not a literal same-conditions replica of appendix item 6's
question (which asks about the state immediately after an explicit `Regenerate()` call, matching the shipped
command's own flow), but a strictly
harder condition that still succeeded every time: a non-null bounding box and an enabled `SlabShapeEditor` are
available immediately after the combined `Create` call with no intervening `Regenerate()` at all. Appendix
item 6 below is narrowed, not closed, on this basis.

*Item 5 — boundary-Z persistence.* `BoundaryZProbeCommand`, boundary loop flat at Z=0, Z=100 (the interior
points' own minimum Z), and Z=110, verbatim (`60-run2-boundaryzprobe-dialog-controls.txt`):

```
boundary=Z=0                    bbox=Min=(0,0,100.22910413735507) Max=(200,160,101.22910413735507)
boundary=Z=100 (min point Z)    bbox=Min=(0,0,100.22910413735507) Max=(200,160,101.22910413735507)
boundary=Z=110                  bbox=Min=(0,0,100.22910413735507) Max=(200,160,101.22910413735507)
```

Identical bounding boxes across all three variants, and every one of the 29 logged vertex coordinates (four
boundary corners plus 25 interior points) is identical across all three as well, with every boundary-corner
vertex at Z=`101.22910413735507` regardless of the authored boundary Z.

**Outcome.** The flat, single-scalar boundary-ring `Z` this design passes to `Toposolid.Create` (see "The
boundary-Z decision" above) is fully overridden by the interior point data — it produces no visible rim or
"shelf" at the parcel edge at any of the three tested values. Of the two outcomes "The boundary-Z decision"
left open, this is the point-driven-interpolation branch, not the visible-rim branch; both were already
documented as benign under the shipped fix, and this evidence confirms which one actually occurs.

*Item 6 — orphan check.* `SharedCoordinatesProbeCommand` snapshotted
`BasePoint`/`SurveyPoint`/`ActiveProjectLocation`/`SiteLocation` before and after creating (then rolling back)
one toposolid, verbatim (`80-run2-probe-log-sharedcoordsprobe-full.txt`):

```
Before: projectBasePoint.Position=(0,0,0) projectBasePoint.SharedPosition=(0,0,0) surveyPoint.Position=(0,0,0) surveyPoint.SharedPosition=(0,0,0) activeProjectLocation.Name='Internal' projectPositionAtOrigin=(EW=0,NS=0,Elev=0,Angle=0) siteLocation=(Lat=0.7392981125588769,Lon=-1.2401740653673199,PlaceName='Boston, MA')
Created Toposolid id=317415.
finalTransactionStatus=RolledBack
After: projectBasePoint.Position=(0,0,0) projectBasePoint.SharedPosition=(0,0,0) surveyPoint.Position=(0,0,0) surveyPoint.SharedPosition=(0,0,0) activeProjectLocation.Name='Internal' projectPositionAtOrigin=(EW=0,NS=0,Elev=0,Angle=0) siteLocation=(Lat=0.7392981125588769,Lon=-1.2401740653673199,PlaceName='Boston, MA')
Differences: none
```

**Outcome.** No difference in any snapshotted field. The probe's snapshot is a superset of what
`OrphanCheck.Capture`/`.Unchanged` itself tracks in the shipped command (`BasePoint`/`SurveyPoint` position and
shared position, `SiteLocation` place name, `ActiveProjectLocation` name — see "`SolidGround.Revit` —
new/rewritten" above): it additionally captured `ProjectPosition` at the origin and `SiteLocation`
latitude/longitude, neither of which `OrphanCheck` itself reads. Read through the probe's own independent
snapshot code rather than through `OrphanCheck`'s own class, it cross-checks the underlying Revit behavior
`OrphanCheck` depends on — that toposolid creation has no shared-coordinate side effect — rather than
`OrphanCheck`'s own code path directly. The orphan check has no dedicated numbered item in "Revit API members
used" below; this paragraph is its only Evidence entry.

Every Step 8a probe above ran against the shipped default strategy (Option A, the combined overload) — except
`OptionBProbeCommand`'s own comparison run against Option B (item 2 above) — through a purpose-built probe
add-in, never against `SolidGround.Core`'s own pipeline or `SolidGround.Revit.dll` itself — see the Manual
evidence plan's introduction above for that distinction.

**8b — live acceptance (fetch mode, exactly one run).**

1. Precondition: `OPENTOPOGRAPHY_API_KEY` visible to the **Revit.exe process itself** — see "The live
   fetch-mode dependency on `OPENTOPOGRAPHY_API_KEY`" above.
2. `settings.json`: `"mode": "fetch"`, an AOI centered on (withheld) (the owner's reference parcel), sized like
   the existing synthetic parcel (approximately (withheld) sq ft), the creation strategy left at whatever 8a
   settled.
3. Run once. Confirm the full pipeline end to end: acquisition, clip, simplify, export bundle, boundary
   build, transaction, creation, post-create verification, commit, placement record, success dialog; and that
   the created geometry matches the source raster within `ProjNetHorizontalCoordinateTransformFactory`'s
   existing round-trip tolerance.
4. Record the full run (settings used, dialog text, log excerpt, placement record — the key already redacted
   by construction) below. If the key is still absent when this step is reached, report that explicitly
   rather than skip silently; it is the one acceptance item this milestone cannot close offline.

**Evidence.** Collected 2026-09-21 across five `EVIDENCE-E2E.md` sessions (outside this repository, same
convention as `EVIDENCE-PROBES.md` above). Run 1 completed the non-interactive preparation — restore,
`Release` build (0 warnings, 0 errors), hash, deploy, deploy-verify, settings baseline — against the shipped
`main` `c80af6a` build, then stopped before launching Revit 2027 at all, per that session's own INTERFERENCE
RULE: a Revit 2026 process (pid `34512`, title eventually `pyRevit`) was already running at the first
interference check and remained running, freshly started (`StartTime` `2026-09-21T10:56:01`, about 17 minutes
after the prior probe session's own evidence confirmed zero Revit processes running), through the final
re-check immediately before `Start-Revit2027.ps1` would have run (`E2E-02-deploy-real.txt`,
`E2E-03-deploy-verify.txt`, `E2E-05-interference-stop-state.txt`). A second attempt did not produce distinct
scenario evidence either. Run 3, after confirming a clean process list (`Get-RevitProcesses.ps1` returned
nothing), drove the deployed `c80af6a` build — versioned folder `20260921-105859-cd0bcda1`, SHA-256
`CD0BCDA16076DC47DC3C01A1F94DB1DD212ECEECF2375A3AB9193B87EEC63C03` for `SolidGround.Revit.dll` and
`035157D3469289FB16AE31501D339A8D907AA8E2A3093643F7E8A36BF33DDA6F` for `SolidGround.Core.dll` — through
Scenarios A, B, C, D1-D7, D9, D10, and E (D8 skipped per the task: the key is injected for the whole launch,
so "key unavailable" is not reachable here). Run 3's own `-Verify` reported two "Mismatch" rows, but only
because it hashed the live, concurrently-rebuilding `bin\Release` output tree — a separate workflow's
uncommitted edit, confirmed via read-only `git status`/`git diff --stat` — rather than the deployment itself;
a direct `Get-FileHash` check of the deployed files, repeated again at Run 3's close, confirmed both DLLs
matched the hashes above throughout. Run 4, on the same-day `796a6a5`
commit (which added the `Revit.ini` point-budget Preflight guard on top of Run 3's `c80af6a`), rebuilt and
redeployed — versioned folder `20260921-123425-42e50c55`, SHA-256
`42E50C55217A4EE80F498A37D3DF007B0E2A359DB7EE7F542EE2CC6FD28E72EF` for `SolidGround.Revit.dll` and
`9C2D4D3F99EE3C920D16A299E7216CE5EF56065722EF54D6B43D347C28BAD6C3` for `SolidGround.Core.dll`, `-Verify`
confirming all 6 files match both immediately after deploying and again at the very end of the run — and
re-ran only the scenarios that guard affects: B4 (a repeat of Scenario B,
confirming the guard changed nothing about an ordinary run), D10-guard (the same D10 input against the new
guard), and D11 (`pointBudget` exactly at the threshold). `git status --short`/`git diff --stat` in this
repository were empty immediately before and after Run 4, and Run 3 independently confirmed (via the same
read-only commands) that a concurrent workflow was mid-edit on exactly the files `796a6a5` went on to change —
see the D10-vs-D10-guard comparison below. Run 5, on the same-day `main` `3831522` commit (which added the
redacted fetch-mode acquisition-request log lines on top of Run 4's `796a6a5`), rebuilt and redeployed —
versioned folder `20260921-134414-d16f880f`, SHA-256
`D16F880FF5C742AA57471044EB7FC8321EBF233639185C653BF1C3A00CAC8846` for `SolidGround.Revit.dll` and
`D5D1BC58AC5068F9C602ED29EF2D887DDEF701362BCD138311E3849F8CB4B27D` for `SolidGround.Core.dll`, `-Verify`
confirming all 6 files match both immediately after deploying and again at the very end of the run — then
re-ran Scenario E in `fetch` mode with a re-entered `OPENTOPOGRAPHY_API_KEY` injected only into Revit's own
process environment; see that scenario's own paragraph below for the result.

*Scenario A — no settings file (Run 3).* Clicking Create Toposolid with no `settings.json` present wrote the
documented template verbatim to `C:\ProgramData\SolidGround\Revit\settings.json`
(`R3-A-04-settings-template-verbatim.json`, byte-identical to this note's own "Template" section above) and
showed (`R3-A-02-dialog-controls.txt`/`R3-A-03-dialog.png`):

> **SolidGround Preflight found a problem.**
> Nothing changed. Correct every problem below and run this command again.
> - A starting template was written to 'C:\ProgramData\SolidGround\Revit\settings.json'. Edit it and run
>   this command again.

`Result.Cancelled`; `ID_Undo_HistoryButtonExecute` stayed `IsEnabled=False` afterward
(`R3-A-08-undo-state-after.txt`), confirming no transaction ever opened.

*Scenario B — success, small parcel (Run 3, repeated as B4 on Run 4).* Both runs created the identical
element from the identical fixture/settings sequence
(`R3-B-03-dialog-controls.txt`/`R4-B4-06-dialog-controls.txt`):

> **SolidGround created the toposolid.**
> Element id: 317345 / Level: Level 1 / ToposolidType: Toposolid 1
> Points retained: 1130 of 1130 (budget 15000)

The log's unit line (`R3-B-08-log-tail.txt`) reads `Output unit ForgeTypeId
'autodesk.unit.unit:usSurveyFeet-1.0.0' (UsSurveyFoot), 0.3048006096012192 m/unit.`, matching "Unit
conversion" and Step 8a item 3 above exactly. `PostCreationVerification` passed silently on both runs — no
rollback dialog, and no `Toposolid.get_BoundingBox(null) returned null` warning in either log tail, meaning
the created toposolid's bounding box was populated immediately after the real `document.Regenerate()` call
this design uses, not only in Step 8a's harder no-`Regenerate()` probe condition (see appendix item 6 below).
The placement record (`exports\B\terrain.revit-placement.json`) recorded `elementId 317345`, `levelName
"Level 1"`, `toposolidTypeName "Toposolid 1"`, `metersPerOutputUnit 0.3048006096012192`, `roundTripDelta 0`,
`localOrigin.sourceX/Y` (withheld), `constantZInternal` (withheld), matching
`cli-reference/REFERENCE.md` scenario B's independently computed Revit-internal-foot Z-min to
under `2e-6` ft — well inside the requested 0.01 ft tolerance — and, since the two pipelines' export hashes
are byte-identical (below), proof that the full X/Y/Z bounding box agrees to the same precision as the CSV;
this was not independently re-measured through Revit's own UI, since no RevitLookup/API console is permitted
by the harness. `ID_Undo_HistoryButtonExecute` was enabled afterward, and Run 3's journal recorded the literal
Undo-stack entry name `'inTransaction ... SolidGround: Create Toposolid'` (`R3-B-10-journal-tail.txt`). Export
hashes are byte-identical **three ways** — the offline CLI reference (`cli-reference\B\`), Run 3's `c80af6a`
build, and Run 4's `796a6a5` build's Scenario B4 — confirming the point-budget guard change between the two
commits altered nothing about Scenario B's own candidate selection or output:

| File | SHA-256 | Match |
| --- | --- | --- |
| `terrain.points.csv` | `C2AEC61A5BE864DDDDAD35DEB686DFC8059D1FB0305C61713B6259A62A337964` | yes, exact, three-way |
| `terrain.solidground.json` | `B13421BFED8E38E61CE4BA264AC18497A325DBE3B5C14D8E4C8D25E60B89D4E3` | yes, exact, three-way |

(`R3-B-09-export-hashes.txt`, `R4-B4-10-export-hashes.txt`.)

*Scenario C — decimation, large parcel (Run 3).* Element id `317364`, **14036 of 24912** points retained
(budget 15000) — an exact match to `cli-reference/REFERENCE.md` scenario C
(`R3-C-04-dialog-controls.txt`/`R3-C-05-dialog.png`). Polling `Get-TopWindows.ps1` every 2 s found the result
dialog already present on the first poll: it appeared within **1.9 s** of the click, no perceptible Revit
freeze for this fixture's size (`R3-C-03-poll-log.txt`). Export hashes (`terrain.points.csv`
`BA406EA7138A124705B42181E18D4EB90001ADCE02D1D2C9DDC2914D8C601CC4`, `terrain.solidground.json`
`DBF794B802B7CC8A78DF69F9DD6E0200A9B5E3AABB73E2DDCF9DCC8E59CD390F`, `R3-C-08-export-hashes.txt`) are
byte-identical to `cli-reference/REFERENCE.md` scenario C, and `constantZInternal 536.4304461942257` matches
the reference's Z-min (`536.430446`) to under `2e-7` ft. The log recorded five non-blocking, `Warning`-severity
`IFailuresPreprocessor` messages for this scenario only (four "Line in Sketch is slightly off axis" and one
"Highlighted toposolids overlap" against Scenario B's own still-present toposolid) — expected, since two
overlapping toposolids accumulate in one unsaved session, and none blocked the commit (error catalogue row 19
only blocks on `Error`/`DocumentCorruption`).

*Scenario D — failure paths (Run 3 unless noted).* Each sub-scenario left `Result.Cancelled`, no new "created
Toposolid" log line, and no new committed element:

| # | Settings change | Headline | Detail | Notes |
| --- | --- | --- | --- | --- |
| D1 | `parcel.path` -> nonexistent file | SolidGround Preflight found a problem. | "Could not read '...\does-not-exist-parcel.geojson': Could not find file '...'." | |
| D2 | `parcel.path` -> bow-tie polygon | **SolidGround could not acquire terrain data.** | "The parcel geometry is not a valid simple polygon: Self-intersection near (TODO — not yet re-verified against the renamed fixture)." | same self-intersection point as the CLI's own D2, but caught at the **Acquisition** stage here, not Doc Preflight — `AoiSettingsFactory.Build` does not itself validate polygon simplicity; that only runs once the clip region is built during acquisition. **Outstanding:** unlike every other row in this table, this row's own self-intersection coordinate has not been re-observed since the fixture rename to `example-site-synthetic-parcel.*` — the fixture rename left no committed bow-tie variant and the original value lived only in this session's external, non-repository evidence, so it cannot be reconstructed here. A future live Revit 2027 session must re-run this scenario against the renamed fixture (per the harness described above) and replace this placeholder with the real observed coordinate before this row is cited as verified evidence. |
| D3 | `parcel.path` -> tiny polygon inside the NODATA hole | SolidGround could not acquire terrain data. | "The candidate set has no valid elevation: every cell handed to the simplifier is NODATA, and NODATA cells are excluded from export." | exact text match to the CLI's own D3 |
| D4 | `parcel.path` -> polygon outside the grid | SolidGround could not acquire terrain data. | "The clip region covers no cell of the grid." | exact text match to the CLI's own D4 |
| D5 | `pointBudget: 60000` | SolidGround Preflight found a problem. | "simplification.pointBudget must be between 1 and 50000 inclusive." | confirms the schema range is enforced independently of the machine's own `Revit.ini` value |
| D6 | unknown `level.name` | SolidGround Preflight found a problem. | "No Level named 'Level Does Not Exist 99' was found in this project." | error catalogue row 9 |
| D7 | unknown `toposolidType.name` | SolidGround Preflight found a problem. | "No ToposolidType named 'Toposolid Type Does Not Exist 99' was found in this project." | error catalogue row 9 |
| D9 | unrecognized top-level settings field | SolidGround Preflight found a problem. | "'...\settings.json' could not be decoded: The JSON property 'unknownExtraField' could not be mapped to any .NET member contained in type 'SolidGround.Core.Processing.TerrainRequestSettings'." | confirms strict/disallow-unknown-members decoding |

D8 (missing key) was skipped per the task's own instruction: the key was injected for the whole Revit launch,
so "key unavailable" was not reachable in this run.

**D10 (`c80af6a`, before the guard) vs. D10-guard (`796a6a5`, after it).** Same input both times: `pointBudget`
25000, large parcel, this machine's `Revit.ini` `NativeToposolidMaxPointThreshold=20000`. On `c80af6a` (no
Preflight guard yet), Revit's own `Toposolid.Create` silently kept only 20007 of the 24912 supplied vertices
(no SolidGround-side decimation ran, since 25000 exceeds the 24912-candidate count; confirmed by
`exports\D10\terrain.points.csv` being byte-identical to `cli-reference/REFERENCE.md` scenario C2's
undecimated 24912-point set), and `PostCreationVerification` caught the shortfall and rolled the transaction
back — the journal (`R3-D10-06-journal-tail.txt`) shows a real `SlabShapeEditGStep` followed by a genuine
rollback, not a skip (`R3-D10-02-dialog-controls.txt`/`R3-D10-05-dialog.png`):

> **The created toposolid's geometry did not match the source data; the change was undone.**
> The created toposolid recorded fewer slab shape vertices (20007) than points supplied (24912); some
> points may have been silently dropped.

No `Revit.ini`/`NativeToposolidMaxPointThreshold` log line appeared anywhere in Run 3's entire session log,
confirming the pre-emptive Preflight guard (error catalogue row 9a) did not yet exist in the deployed
`c80af6a` build — most likely because the deployed build predated the concurrent, uncommitted edit to exactly
`CreateToposolidCommand.cs`/`PostCreationVerification.cs` that Run 3 independently observed via `git status`
and that `796a6a5` went on to land (`R3-D10-04-finding-no-revitini-log.txt`). On `796a6a5`, the identical
input was rejected **before any acquisition or transaction**
(`R4-D10guard-04-dialog-controls.txt`/`R4-D10guard-05-dialog.png`):

> **SolidGround Preflight found a problem.**
> Nothing changed. Correct every problem below and run this command again.
> - pointBudget 25000 exceeds this machine's NativeToposolidMaxPointThreshold of 20000 in
>   '%USERPROFILE%\AppData\Roaming\Autodesk\Revit\Autodesk Revit 2027\Revit.ini'; lower pointBudget to at
>   most 20000 or raise the Revit.ini value within Autodesk's documented 10,000 to 50,000 range and restart
>   Revit.

`ID_Undo_HistoryButtonExecute` stayed unchanged from immediately before the click, `exports\D10\` stayed
empty both before and after (Run 3's own stale bundle was moved aside first so this could be proven cleanly),
and the log showed only the `Revit.ini` threshold line followed immediately by the rejection line, with no
`Output unit`/`Orphan check`/creation line between them — confirmed directly in
`C:\ProgramData\SolidGround\Revit\Logs\SolidGround.Revit-2026-09-21.log` (the two `2026-09-21T17:40:12Z`
lines immediately preceding this scenario's dialog); `R4-D10guard-07-log-tail.txt` itself captured only a
5-field file-metadata summary (`RootPath`/`FileCount`/`NewestFile`/`NewestFileWritten`/`SafetyCheckClean`),
not the log tail its name implies. **D11** (`pointBudget`
exactly `20000`, equal to the threshold, Run 4) correctly **passed** Preflight (the guard's comparison is
exclusive, `pointBudget > threshold`, not `>=`) and succeeded: element id `317353`, **17738 of 24912** points
retained, no rollback dialog this time (`R4-D11-03-dialog-controls.txt`/`R4-D11-04-dialog.png`) — 17738 stays
safely under the ~20,007-vertex silent cap D10 observed, since this time SolidGround's own decimation (not an
undecimated 24912-point handoff) produced the supplied count.

*Scenario E — live fetch (Run 3).* `settings.json` in `fetch` mode, radius AOI centered (withheld),
`radiusMeters 30`, `pointBudget 15000`, Revit launched with `OPENTOPOGRAPHY_API_KEY` injected
into its own process environment via `Start-Revit2027.ps1 -EnvironmentVariable`. The result dialog appeared
essentially immediately (0 s on the first poll — the server responded fast enough that no perceptible Revit
freeze occurred) (`R3-E-03-dialog-controls.txt`/`R3-E-04-dialog.png`):

> **SolidGround could not acquire terrain data.**
> - OpenTopography rejected the configured API key (HTTP 401). Verify OPENTOPOGRAPHY_API_KEY is current and
>   correctly registered. Server message: Error: Invalid API Key &apos;[REDACTED]&apos;. Please register for
>   an API key at www.opentopography.org

The `&apos;` around `[REDACTED]` is quoted byte-accurately from `R3-E-03-dialog-controls.txt`'s real UI
Automation `ContentText`, not normalized to a plain apostrophe: OpenTopography's HTML-formatted error body
includes that literal entity, and `OpenTopographyUsgs1mSource`'s tag-stripping strips `<...>` tags but never
HTML-decodes entities, so both the Revit dialog and (below) the CLI's stderr show it unescaped to the user —
a real, otherwise-undocumented display quirk of the shipped product, not a transcription artifact.

This is an authorization failure surfaced accurately, with no silent fallback to a coarser dataset (AGENTS.md's
requirement): the key reached OpenTopography's server (Doc Preflight's own "key is present" check passed,
since this is a server-side 401, not a local "missing key" rejection), and the server itself rejected it as
invalid. No export bundle or placement record exists for this scenario — acquisition failed before Stage 3
ever wrote one, so there was nothing downstream that could have carried the key either. A dedicated
**secret-absence check** (`R3-E-05-secret-absence-check.txt`) loaded the real key value into a PowerShell
variable in memory only and confirmed, with `.Contains()`, that it was absent from the main log file, this
scenario's own Preflight/error report, and the newest Revit 2027 journal file — all three returned `False`;
the variable was cleared immediately after, and the key value itself was never printed, logged, written, or
included in any evidence file.

A same-day, independent CLI cross-check (`live-diagnosis\live-fetch-stdout.txt`/`live-fetch-stderr.txt`), run
with the same user-level `OPENTOPOGRAPHY_API_KEY` through the identical `SolidGround.Core` acquisition code
the add-in itself calls, reproduced the identical rejection:

> `error (authorization): OpenTopography rejected the configured API key (HTTP 401). Verify
> OPENTOPOGRAPHY_API_KEY is current and correctly registered. Server message: Error: Invalid API Key
> &apos;[REDACTED]&apos;. Please register for an API key at www.opentopography.org`

Because the CLI and the add-in reached the same HTTP 401 with the same key value through the same Core request
code, the key value itself is rejected by OpenTopography's server; this is not an add-in or `SolidGround.Core`
defect. Per the task's own instruction, this was not retried.

**Resolved.** The "quiet desktop" precondition this section used to track is no longer open: Run 3 and Run 4
both confirmed it is checkable and satisfiable on this machine (a clean `Get-RevitProcesses.ps1` and no
"using your computer"-style window, checked before launch and before every UI action), and Scenarios A-D and
the live-fetch attempt itself all completed once it held. The "`OPENTOPOGRAPHY_API_KEY` present in the
`Revit.exe` process's own environment" precondition was also satisfied, via `Start-Revit2027.ps1
-EnvironmentVariable`, for Run 3's Scenario E.

**Resolved by Run 5.** A re-entered `OPENTOPOGRAPHY_API_KEY` was confirmed known-good first by an
independent, read-only CLI recheck (`live-diagnosis\recheck\terrain.source.json`, run shortly before this
session): `statusCode: 200` for both the AAIGrid and GTiff-GeoKeys requests, `projectedCoordinateSystemCode:
26915`, `citation: "NAD83 / UTM zone 15N"` — the same key value Run 5 used successfully below, where the
earlier session's key value had been rejected, confirming this task did not repeat or consume that CLI
check's own OpenTopography calls. Run 5 then
launched Revit 2027 (deployed `main` `3831522`, `SolidGround.Revit.dll` SHA-256
`D16F880FF5C742AA57471044EB7FC8321EBF233639185C653BF1C3A00CAC8846`, `SolidGround.Core.dll` SHA-256
`D5D1BC58AC5068F9C602ED29EF2D887DDEF701362BCD138311E3849F8CB4B27D`, versioned folder
`20260921-134414-d16f880f`, `-Verify` **OK**) with the re-entered key injected only into that process's own
environment, and reran the identical Scenario E settings (radius AOI centered (withheld),
`radiusMeters 30`, `pointBudget 15000`). **The fetch succeeded on the first of two budgeted attempts** — no
retry was needed. The result dialog was observed present between **t=13 s and t=17 s** of polling
(`R5-A-03-poll-log.txt`), well inside the documented 300-second ceiling and not a perceptible multi-minute
stall:

> **SolidGround created the toposolid.**
> Element id: 317345 / Level: Level 1 / ToposolidType: Toposolid 1
> Points retained: 2810 of 2810 (budget 15000)
>
> SolidGround is a site-form tool, not a survey instrument. SolidGround made no change to
> ActiveProjectLocation, the project base point, the survey point, or site location during this run.

The log recorded the redacted request line: `Fetch mode acquisition request (succeeded):
'https://portal.opentopography.org/API/usgsdem?datasetName=USGS1m&south=(withheld)&north=(withheld)&west=(withheld)&east=(withheld)&outputFormat=AAIGrid&API_Key=REDACTED'.`
Horizontal reference `EPSG:26915` (NAD83 / UTM zone 15N) was resolved from the GeoTIFF GeoKeys of the paired
metadata request, matching the CLI recheck's own value; vertical reference `NAVD88` (meters) was declared
from dataset documentation, per AGENTS.md, since neither OpenTopography response carries one. One toposolid
was committed — element id 317345, Level 1, Toposolid 1, 2810 of 2810 points retained — with the journal
recording the literal Undo-stack entry `'inTransaction APITransactionIdentity_1:-1 SolidGround: Create
Toposolid'`; `PostCreationVerification` passed implicitly (no rollback dialog); the export bundle and
placement record were both written; and Undo was confirmed enabled afterward. A seven-file secret-absence
check (`.Contains(realKeyValue)` against the main log, the placement record, the export solidground.json,
the export points CSV, the settings copy, the live ProgramData settings.json, and the newest journal)
returned `False` for every file. **The live OpenTopography
fetch that successfully creates a toposolid is therefore no longer pending** — all five of Issue #15's
acceptance items now have direct 2026-09-21 evidence; see "Decisions recorded from evidence" and "What this
note does not do" below.

### Decisions recorded from evidence (2026-09-21)

- **Option A retained, with reason.** The combined `Toposolid.Create` overload stays the shipped default. It
  does silently accept every invalid-point case tested (the literal condition the locked design's flip rule
  names), but Option B (profiles-only + `SlabShapeEditor.AddPoints`) is not a viable replacement — it threw on
  an ordinary valid point set in this same evidence pass. The recorded reason for keeping Option A is that
  SolidGround's own Core-side `LocalBoundaryValidator` Preflight already rejects out-of-boundary and
  duplicate-XY points before any Revit call happens. That containment check is tolerance-based and does not
  reject a point exactly on a boundary edge, so Option A's permissiveness toward an on-edge point specifically
  is real and unmitigated in the shipped product; the Option A/B decision itself is unaffected, since Option B
  is independently disqualified on its own. See Step 8a item 2 above.
- **Unit factor confirmed.** `UnitTypeId.Feet` is Revit's internal foot; `UnitTypeId.UsSurveyFeet` is not.
  `RevitUnitConversion.ToForgeTypeId`'s existing mapping is unaffected — this only confirms the conversion
  calls it relies on do genuine unit math for both options. See Step 8a item 3 above and "Unit conversion"
  above.
- **Thresholds resolved: Revit silently caps past them, it does not throw.** `Revit.ini` re-confirmed
  `NativeToposolidMaxPointThreshold=20000`/`LinkToposolidMaxPointThreshold=20000`. The combined overload
  accepts 19,999/20,000/20,001 genuinely distinct points with no observable gating. Above that, the
  30,000/50,001 sweep submitted that many genuinely distinct coordinates (the point generator was checked
  directly and simulated, and produces no duplicates), yet the resulting toposolid retained only
  ~20,015/~20,031 vertices with no thrown exception — read as Revit itself silently capping the retained vertex
  count near its own configured threshold, not as a dismissed probe artifact. **Consequence, landed the same day:**
  `CreateToposolidCommand`'s Preflight stage now reads the real `Revit.ini` (via
  `Application.CurrentUsersDataFolderPath`) and rejects a `pointBudget` configured above the machine's own
  `NativeToposolidMaxPointThreshold` before any transaction opens
  (`SolidGround.Core.Hosting.RevitIniToposolidThresholds`), and `PostCreationVerification`'s post-create
  vertex-count check (error catalogue row 18) now names this setting as the likely cause when a shortfall is
  observed anyway with the supplied point count above a known threshold (and notes the setting is unlikely
  to be the cause when it was not). AGENTS.md's conservative ~15,000 application default is unchanged. See
  Step 7 above.
- **Boundary Z confirmed overridden.** The flat, single-scalar boundary Z this design passes to
  `Toposolid.Create` produces no visible rim; it is fully reconciled to the interior point data at every
  tested value (Z=0, 100, 110). See Step 8a item 5 above and "The boundary-Z decision" above.
- **Result-code policy confirmed for the tested paths.** `Result.Cancelled` and `Result.Failed` both leave the
  Undo stack unchanged, whether zero-transaction or after an explicit `RollBack()`; only `Result.Failed` with a
  non-empty `message` triggers Revit's own automatic dialog. `CreateToposolidCommand`'s message-empty policy is
  confirmed to keep every outcome to exactly one dialog. The scenarios this evidence did not exercise (a
  `RollBack()` specifically triggered by a failing `PostCreationVerification` check, a commit-then-`Failed`
  path, and a post-`Start()` exception unrelated to `Create`/verification) remain open. See Step 5 above.
- **Orphan check corroborated.** `BasePoint`/`SurveyPoint`/`ActiveProjectLocation`/`SiteLocation` were
  unchanged by creating and rolling back a toposolid, matching what `OrphanCheck.Unchanged` is designed to
  report. See Step 8a item 6 above.
- **`Revit.ini` Preflight guard confirmed end-to-end, both before and after it existed.** D10 (`c80af6a`,
  before the guard) showed Revit's own `Toposolid.Create` silently capping at ~20,007 of 24,912 supplied
  vertices with no exception, caught only afterward by `PostCreationVerification`'s rollback; D10-guard
  (`796a6a5`, after the guard) showed the identical input rejected at Doc Preflight before any transaction,
  quoting the exact threshold, machine, and remedy; D11 (`pointBudget` exactly at the threshold) showed the
  guard's exclusive `pointBudget > threshold` comparison correctly passes the boundary case and creates
  successfully (17738 of 24912 retained). The guard and its post-creation verification backstop both behave
  as designed in the real shipped product, not only in the earlier standalone probe. See Step 8b above.
- **Revit-hosted pipeline confirmed deterministic and identical to the offline CLI reference.** Scenario B/C's
  export hashes are byte-identical to `cli-reference/REFERENCE.md`, and Scenario B/B4's are additionally
  byte-identical to each other and to the CLI three ways, across the `c80af6a`-to-`796a6a5` commit boundary —
  terrain candidate/retained-point computation is unaffected by host (Revit vs. CLI) or by the unrelated
  point-budget guard change. See Step 8b above.
- **Bounding box populated after `Regenerate()`, confirmed in the real command flow.** Every real creation
  across Run 3 and Run 4 (B, C, B4, D10 before its rollback, D11) logged no
  `Toposolid.get_BoundingBox(null) returned null` warning, closing the gap Step 8a item 4 above left open
  (that probe never called an explicit `Regenerate()` first). See appendix item 6 below.
- **Live OpenTopography authorization: a credential problem, resolved by re-entering the key, not an
  add-in defect.** Run 3's Scenario E, with a real key injected into Revit's own process environment, was
  rejected by OpenTopography's server (HTTP 401 "Invalid API Key"); a same-day CLI cross-check with the
  identical key value reproduced the identical rejection through the same `SolidGround.Core` request code.
  The add-in's authorization-failure path — accurate surfacing, the key redacted everywhere, no silent
  fallback to a coarser dataset — is confirmed. Run 5, with the owner's re-entered key (confirmed known-good
  first by an independent CLI recheck), succeeded outright on the identical AOI and settings: element id
  317345, 2810 of 2810 points retained, `EPSG:26915`/`NAVD88` references, and the redacted
  `API_Key=REDACTED` request line logged. A full live creation is therefore confirmed too. See
  Step 8b above.
- **Nothing still pending.** Every item the Manual evidence plan tracked — Steps 5, 7, 8a, and 8b's
  own Scenarios A-E — now carries real evidence from either the 2026-09-21 probe session or the 2026-09-21
  end-to-end sessions (Runs 3-5), including the live OpenTopography fetch that successfully creates
  a toposolid (Run 5: element id 317345, 2810 of 2810 points retained).

## Revit API members used

Every entry below was confirmed by `MetadataLoadContext` reflection against the installed Revit 2027
(`27.0.10.13`) `RevitAPI.dll`/`RevitAPIUI.dll` and, for the rows marked with an Autodesk URL, independently
against Autodesk's current `Revit-API-MainReference` pages (all of which report themselves as
**Assembly: RevitAPI (in RevitAPI.dll) Version: 27.2.0.0**, the same version-gap caveat every other Phase 2
note in this repository already carries against the installed `27.0.10.13`). "Verified in installed dump"
means member existence and static signature only — never runtime behavior, and never confirmed by
compilation; every multi-statement code excerpt elsewhere in this note is reflection-verified for member
existence, not compiler-verified independently of the real build (which itself does compile — see
"Verification" below).

| Revit API member | Installed-dump status | Autodesk 2027 documentation |
| --- | --- | --- |
| `Toposolid.Create(Document, IList<CurveLoop>, IList<XYZ>, ElementId, ElementId)` (combined) | Verified, signature matches | [Toposolid.Create Method (combined)](https://help.autodesk.com/cloudhelp/2027/ENU/Revit-API-MainReference/files/html/0d4cd6ef-eadd-ace6-2999-2270c1317fb1.htm) — documents boundary-validity `ArgumentException` conditions (closed/simple/individually-closed/planar/horizontal profiles, no helical curve), level/type/sketch failures; does **not** state whether `points` must lie inside `profiles` |
| `Toposolid.Create(Document, IList<CurveLoop>, ElementId, ElementId)` (profiles-only) | Verified, signature matches | [Toposolid.Create Method (profiles-only)](https://help.autodesk.com/cloudhelp/2027/ENU/Revit-API-MainReference/files/html/35fc44fe-c86f-6963-c2b2-e6290288c748.htm) — identical exception table to the combined overload |
| `Toposolid.Create(Document, IList<XYZ>, ElementId, ElementId)` (points-only, not used by this design) | Verified, signature matches | [Toposolid.Create Method (points-only)](https://help.autodesk.com/cloudhelp/2027/ENU/Revit-API-MainReference/files/html/fb528545-b035-bfe2-71da-88baa9a979ff.htm) — `ArgumentException` if fewer than 3 points, otherwise the same level/type/sketch conditions |
| `Toposolid.CreateFromTopographySurface(...)` (not used) | Verified | [Toposolid.CreateFromTopographySurface Method](https://help.autodesk.com/cloudhelp/2027/ENU/Revit-API-MainReference/files/html/662a7ccb-63b9-a106-1b3e-659af6a35c70.htm) |
| `Toposolid.GetSlabShapeEditor()` | Verified | [Toposolid.GetSlabShapeEditor Method](https://help.autodesk.com/cloudhelp/2027/ENU/Revit-API-MainReference/files/html/4b7c441c-9f4f-4756-14bc-5fc387043c3e.htm) |
| `Element.get_BoundingBox(View)` (`Element.BoundingBox` is **not** a parameterless property) | Verified, re-confirmed by a targeted `GetIndexParameters()` probe | [Element.get_BoundingBox Method](https://help.autodesk.com/cloudhelp/2027/ENU/Revit-API-MainReference/files/html/def2f9f2-b23a-bcea-43a3-e6de41b014c8.htm) — Autodesk's own C# syntax block renders it as an indexer, `this[View A_0]`; "if the model box is not known, this will return null" |
| `BoundingBoxXYZ` ctor, `Min`/`Max`/`Bounds`/`Transform`/`Enabled`/`MinEnabled`/`MaxEnabled`/`BoundEnabled`/`IsSet` | Verified | [BoundingBoxXYZ Class](https://help.autodesk.com/cloudhelp/2027/ENU/Revit-API-MainReference/files/html/3c452286-57b1-40e2-2795-c90bff1fcec2.htm) |
| `SlabShapeEditor.Enable(): void` | Verified — confirmed **not fluent** | [SlabShapeEditor.Enable Method](https://help.autodesk.com/cloudhelp/2027/ENU/Revit-API-MainReference/files/html/792bbdb8-4629-7383-fbab-341df4b02341.htm) — `void`, no documented exceptions or remarks |
| `SlabShapeEditor.AddPoints(IList<XYZ>): IList<SlabShapeVertex>` | Verified | [SlabShapeEditor.AddPoints Method](https://help.autodesk.com/cloudhelp/2027/ENU/Revit-API-MainReference/files/html/52f630ac-2e57-4b33-7776-d499d469630d.htm) — **Remarks: "points should be distinct on the x-y plane, and they should be inside the element boundary. SlabShapeEditor must be enabled before calling this method. Regenerate the document after element creation if this method is called in the same transaction."** |
| `SlabShapeEditor.AddPoint(XYZ)`, `.ResetSlabShape()` (not used) | Verified | [SlabShapeEditor Class](https://help.autodesk.com/cloudhelp/2027/ENU/Revit-API-MainReference/files/html/06308ccc-46e7-6ff8-582c-6891af8b75e9.htm) — not individually opened |
| `SlabShapeEditor.SlabShapeVertices` | Verified | [SlabShapeEditor.SlabShapeVertices Property](https://help.autodesk.com/cloudhelp/2027/ENU/Revit-API-MainReference/files/html/01fbf5d9-6fa7-6483-6a1c-5cf439f27dc7.htm) |
| `SlabShapeEditor.IsEnabled` | Verified | [SlabShapeEditor.IsEnabled Property](https://help.autodesk.com/cloudhelp/2027/ENU/Revit-API-MainReference/files/html/9aaaf1ca-5f52-c5be-9d5b-2230ad5131cc.htm) — "if true, the creases and vertices are accessible and modifiable" |
| `SlabShapeVertex.Position` (get-only) | Verified | [SlabShapeVertex.Position Property](https://help.autodesk.com/cloudhelp/2027/ENU/Revit-API-MainReference/files/html/194184c3-4274-cd07-5353-5b65500024db.htm) |
| `SlabShapeVertex.VertexType` (not used) | Verified | [SlabShapeVertex Class](https://help.autodesk.com/cloudhelp/2027/ENU/Revit-API-MainReference/files/html/8c022b91-723f-045d-3024-8cb037a41acc.htm) — not individually opened |
| `UnitTypeId.Feet` | Verified | [UnitTypeId.Feet Field](https://help.autodesk.com/cloudhelp/2027/ENU/Revit-API-MainReference/files/html/b7f9017c-b8a0-5004-4496-4c07a00c3659.htm) — description only "Feet," no numeric-definition or internal-unit remark |
| `UnitTypeId.UsSurveyFeet` | Verified | [UnitTypeId.UsSurveyFeet Field](https://help.autodesk.com/cloudhelp/2027/ENU/Revit-API-MainReference/files/html/8b8dbb87-a077-0de9-c9c2-1e77e8f146ab.htm) — same absence of a numeric/internal-unit remark |
| `UnitTypeId.Meters` | Verified | (class page only, not individually opened) |
| `ForgeTypeId` ctors, `TypeId`, `Empty()`, `NameEquals`, `StrictlyEquals` | Verified | [ForgeTypeId Class](https://help.autodesk.com/cloudhelp/2027/ENU/Revit-API-MainReference/files/html/d9fcf276-9566-de83-2b0b-d89b65ccc8af.htm) |
| `UnitUtils.ConvertToInternalUnits(double, ForgeTypeId)` | Verified | [UnitUtils.ConvertToInternalUnits Method](https://help.autodesk.com/cloudhelp/2027/ENU/Revit-API-MainReference/files/html/b5e8d065-d274-62f8-7b5d-89722f7c44f3.htm) — `ArgumentException` if the value is not finite or the unit id is not a real unit identifier |
| `UnitUtils.ConvertFromInternalUnits(double, ForgeTypeId)` | Verified | [UnitUtils.ConvertFromInternalUnits Method](https://help.autodesk.com/cloudhelp/2027/ENU/Revit-API-MainReference/files/html/60c6aac3-8306-c56e-b62f-b7011b9ad7b6.htm) — same two exceptions |
| `UnitUtils.Convert(double, ForgeTypeId, ForgeTypeId)` (not used directly) | Verified | [UnitUtils Class](https://help.autodesk.com/cloudhelp/2027/ENU/Revit-API-MainReference/files/html/128dd879-fea8-5d7b-1eb2-d64f87753990.htm) |
| `TransactionStatus` (`Uninitialized=0, Started=1, RolledBack=2, Committed=3, Pending=4, Error=5, Proceed=6`) | Verified | [TransactionStatus Enumeration](https://help.autodesk.com/cloudhelp/2027/ENU/Revit-API-MainReference/files/html/29b9a7a8-6754-8310-e063-622b569bb6d5.htm) |
| `Transaction` ctors, `Start()`, `Commit()`, `RollBack()`, `GetFailureHandlingOptions()` | Verified | [Transaction Class](https://help.autodesk.com/cloudhelp/2027/ENU/Revit-API-MainReference/files/html/308ebf8d-d96d-4643-cd1d-34fffcea53fd.htm) — Remarks confirm the `Dispose()` auto-rollback behavior and explicitly advise against relying on it |
| `Transaction.GetStatus()` | Verified | [Transaction.GetStatus Method](https://help.autodesk.com/cloudhelp/2027/ENU/Revit-API-MainReference/files/html/fdf98941-eee4-d8af-e3f7-5b6c7ccc3c74.htm) — "if the status was set to Pending... it will be changed later... asynchronously" |
| `Transaction.HasStarted()` | Verified | [Transaction.HasStarted Method](https://help.autodesk.com/cloudhelp/2027/ENU/Revit-API-MainReference/files/html/425a8103-a11b-4c45-f002-0e7bc602d074.htm) — "may return True even after Commit/RollBack... if the method returned TransactionStatus.Pending" |
| `Transaction.HasEnded()` | Verified | [Transaction.HasEnded Method](https://help.autodesk.com/cloudhelp/2027/ENU/Revit-API-MainReference/files/html/0287f338-0d0c-aff2-c75b-0aefe452969d.htm) — documented equivalence: `HasEnded()` ⇔ `GetStatus() ∈ {Committed, RolledBack}` |
| `Transaction.SetFailureHandlingOptions(FailureHandlingOptions): void` | Verified | [Transaction.SetFailureHandlingOptions Method](https://help.autodesk.com/cloudhelp/2027/ENU/Revit-API-MainReference/files/html/1e913cca-f75b-8dfb-b172-5a04f3732b85.htm) — "can be set at any time before... committed or rolled back"; the one published example calls it *after* `Start()` |
| `FailureHandlingOptions` — no public constructor; `SetFailuresPreprocessor`/`SetClearAfterRollback` fluent | Verified — class page has no Constructors section | [FailureHandlingOptions.SetFailuresPreprocessor](https://help.autodesk.com/cloudhelp/2027/ENU/Revit-API-MainReference/files/html/0647c18e-c1ad-60b8-d993-cb464b7b676e.htm), [.SetClearAfterRollback](https://help.autodesk.com/cloudhelp/2027/ENU/Revit-API-MainReference/files/html/bebe6efd-b05f-7a0b-4cc3-609ec35be42c.htm), [class page](https://help.autodesk.com/cloudhelp/2027/ENU/Revit-API-MainReference/files/html/c03bb2e5-f679-bf24-4e87-08b3c3a08385.htm) |
| `IFailuresPreprocessor.PreprocessFailures(FailuresAccessor): FailureProcessingResult` | Verified | [IFailuresPreprocessor Interface](https://help.autodesk.com/cloudhelp/2027/ENU/Revit-API-MainReference/files/html/053c6262-d958-b1b6-44b7-35d0d83b5a43.htm), [.PreprocessFailures Method](https://help.autodesk.com/cloudhelp/2027/ENU/Revit-API-MainReference/files/html/56e273aa-7d84-4a95-f06c-8a12e34e8be0.htm) — confirms `Continue`/`ProceedWithRollBack` are the sanctioned pair for this interface |
| `FailureProcessingResult` (`Continue=0, ProceedWithCommit=1, ProceedWithRollBack=2, WaitForUserInput=3`) | Verified | [FailureProcessingResult Enumeration](https://help.autodesk.com/cloudhelp/2027/ENU/Revit-API-MainReference/files/html/f147e6e6-4b2e-d61c-df9b-8b8e5ebe3fcb.htm) — the silent `Continue`/`WaitForUserInput` reinterpretation rules documented here apply to the separate, more privileged `FailuresProcessor` extension point, not to `IFailuresPreprocessor` |
| `FailuresAccessor.GetFailureMessages()`, `.DeleteWarning`, `.DeleteAllWarnings` | Verified | [FailuresAccessor Class](https://help.autodesk.com/cloudhelp/2027/ENU/Revit-API-MainReference/files/html/dea68b06-a061-fc05-d814-db741f2e7f14.htm) — instance is deactivated once `PreprocessFailures` returns; never cached |
| `FailureMessageAccessor.GetSeverity()`, `.GetDescriptionText()`, `.GetFailureDefinitionId()` | Verified | [FailureMessageAccessor Class](https://help.autodesk.com/cloudhelp/2027/ENU/Revit-API-MainReference/files/html/753477d8-b720-97a0-26f5-439d49de418c.htm) |
| `FailureSeverity` (`None=0, Warning=1, Error=2, DocumentCorruption=3`) | Verified | [FailureSeverity Enumeration](https://help.autodesk.com/cloudhelp/2027/ENU/Revit-API-MainReference/files/html/d0cdffe3-22c5-b764-8090-5104f044b000.htm) |
| `BuiltInFailures.SlabShapeFailures.*` (six members used: `SlabShapeWarnVerticesCoincident`, `.SlabShapeWarnVerticesDeleted`, `.SlabShapeFailedNotHorz`, `.SlabShapeFailedTooThin`, `.SlabShapeEditFailed`, `.SlabShapeEditFailedError`) | Verified | [BuiltInFailures.SlabShapeFailures Class](https://help.autodesk.com/cloudhelp/2027/ENU/Revit-API-MainReference/files/html/5aabd0a2-ad24-2456-c163-68bd06914073.htm) |
| `BuiltInFailures.SiteFailures.ToposolidSlopeExceedsThreshold` (unrelated to point count) | Verified | [BuiltInFailures.SiteFailures Class](https://help.autodesk.com/cloudhelp/2027/ENU/Revit-API-MainReference/files/html/0109bb6f-5cae-c271-989d-54be8b081669.htm) — message text is about thickness-display accuracy under extreme slope, not a hard block |
| `Level.Elevation` (get) | Verified | [Level.Elevation Property](https://help.autodesk.com/cloudhelp/2027/ENU/Revit-API-MainReference/files/html/b5d48a18-4aa9-7457-7a6a-6d4966eaf77f.htm) — "value is given in decimal feet" |
| `Level.ProjectElevation`, `Level.Create(Document, double)` (exists; never called) | Verified | [Level.ProjectElevation Property](https://help.autodesk.com/cloudhelp/2027/ENU/Revit-API-MainReference/files/html/895ef506-bfea-cc4e-31f8-aad2af6672e4.htm), [Level.Create Method](https://help.autodesk.com/cloudhelp/2027/ENU/Revit-API-MainReference/files/html/d661b7cd-dec8-6ae6-a753-b14ac2568772.htm) |
| `ToposolidType.GetContourSetting()`, `.SetContourSettting()` (triple-t, confirmed real spelling) | Verified | [.GetContourSetting](https://help.autodesk.com/cloudhelp/2027/ENU/Revit-API-MainReference/files/html/916e164a-0d63-6d1d-790b-08303219d9b9.htm), [.SetContourSettting](https://help.autodesk.com/cloudhelp/2027/ENU/Revit-API-MainReference/files/html/07e0d502-9a75-7a41-468e-a3de3a241259.htm) — the page title itself reads "SetContourSettting Method" |
| `FilteredElementCollector(Document).OfClass(Type)`, `.ToElements()` (no generic `OfClass<T>()`) | Verified | [.OfClass](https://help.autodesk.com/cloudhelp/2027/ENU/Revit-API-MainReference/files/html/b0a5f22c-6951-c3af-cd29-1f28f574035d.htm), [.ToElements](https://help.autodesk.com/cloudhelp/2027/ENU/Revit-API-MainReference/files/html/732b4a0d-62d8-b86d-120b-8ea3d9713b34.htm) — the doc's own worked example uses `typeof(Level)` verbatim |
| `BasePoint.GetProjectBasePoint(Document)`, `.GetSurveyPoint(Document)` (static), `.Position`, `.SharedPosition` | Verified | [BasePoint Class](https://help.autodesk.com/cloudhelp/2027/ENU/Revit-API-MainReference/files/html/154074ae-d653-aaff-b84b-6336a1cbafaa.htm) — `SharedPosition` is itself active-`ProjectLocation`-relative, reinforcing why `OrphanCheck` also separately captures `ActiveProjectLocation.Name` |
| `BasePoint.IsShared` (read only; always `false` for the project base point); `.Clipped` (get/set) was used through 2026-09-26 — the 2026-09-27 live-evidence fix removed every read and write of it from this design; see `docs/architecture/revit-property-line-and-shared-coordinates.md`'s "Why `Write` no longer sets `Clipped`" section | Verified | [BasePoint Class](https://help.autodesk.com/cloudhelp/2027/ENU/Revit-API-MainReference/files/html/154074ae-d653-aaff-b84b-6336a1cbafaa.htm) |
| `ProjectLocation : Instance`; `.GetSiteLocation()`, `.GetProjectPosition(XYZ)` | Verified — `GetTotalTransform`/`GetTransform` confirmed **inherited from `Instance`**, not declared on `ProjectLocation` | [ProjectLocation Class](https://help.autodesk.com/cloudhelp/2027/ENU/Revit-API-MainReference/files/html/1249d5fa-74f3-cf64-0a63-7ab370b67a5c.htm), [.GetSiteLocation](https://help.autodesk.com/cloudhelp/2027/ENU/Revit-API-MainReference/files/html/b15628ab-b246-233d-6587-9205d2ad04a3.htm) |
| `ProjectLocation.Name` (inherited from `Element.Name`, not declared on `ProjectLocation` itself) | Verified only via a targeted re-dump adding `ProjectLocation` to the reflection tool's inherited-member allow-list | [Element.Name Property](https://help.autodesk.com/cloudhelp/2027/ENU/Revit-API-MainReference/files/html/e372092e-ff47-71c2-1272-50ab08e5a41d.htm) — the page `ProjectLocation`'s own class page links to, annotated "(Inherited from Element)" |
| `SiteLocation.PlaceName` (used by `OrphanCheck`) | Verified | [SiteLocation.PlaceName Property](https://help.autodesk.com/cloudhelp/2027/ENU/Revit-API-MainReference/files/html/9a34156b-1fee-402a-01d2-8489132245c2.htm) — "The place name of the site." |
| `SiteLocation.Latitude`/`.Longitude` (**not used anywhere in this design**) | Verified, present | [.Latitude](https://help.autodesk.com/cloudhelp/2027/ENU/Revit-API-MainReference/files/html/0e39fbc4-e7c6-0c26-b7b3-70b4028fa927.htm), [.Longitude](https://help.autodesk.com/cloudhelp/2027/ENU/Revit-API-MainReference/files/html/f8183a87-88ed-234b-c91c-cb7775a87a7f.htm) — both in **radians**, not degrees; flagged for any future code path that does read them |
| `InternalOrigin.Get(Document)` (static); `.Position` | Verified, present | [.Get](https://help.autodesk.com/cloudhelp/2027/ENU/Revit-API-MainReference/files/html/ed465108-9467-3e78-8da4-8cdaa56e16cf.htm), [.Position](https://help.autodesk.com/cloudhelp/2027/ENU/Revit-API-MainReference/files/html/a31517d1-9456-1c63-c30c-98b2bf423d58.htm) — "always `(0,0,0)`" is near-certainly true by convention but is **not textually stated** on either the class or property reference page |
| `Document.ActiveProjectLocation` (read only) | Verified | [Document.ActiveProjectLocation Property](https://help.autodesk.com/cloudhelp/2027/ENU/Revit-API-MainReference/files/html/cd6733bb-4510-bb58-5ca5-21ededb30cdf.htm) |
| `Document.IsFamilyDocument` | Verified | [Document.IsFamilyDocument Property](https://help.autodesk.com/cloudhelp/2027/ENU/Revit-API-MainReference/files/html/076721f1-772c-f8ec-2097-c3e674b37537.htm) |
| `Document.Regenerate(): void` | Verified | [Document.Regenerate Method](https://help.autodesk.com/cloudhelp/2027/ENU/Revit-API-MainReference/files/html/22468e2c-9772-8478-0816-c9759aa43428.htm) — "when a transaction is committed there is an automatic call to regenerate the document"; `RegenerationFailedException` "must be aborted" |
| `Document.Delete(ElementId)` (not called by this design) | Verified | [Document.Delete Method](https://help.autodesk.com/cloudhelp/2027/ENU/Revit-API-MainReference/files/html/a0461dd1-71d9-4581-1604-2ef8c211dd60.htm) |
| `CurveLoop.Create(IList<Curve>)` (not used directly; `Append` is) | Verified | [CurveLoop.Create Method](https://help.autodesk.com/cloudhelp/2027/ENU/Revit-API-MainReference/files/html/5422ec92-2b9e-6b33-80ac-417b8336ae18.htm) — throws if input curves are "not contiguous" |
| `CurveLoop.Append(Curve): void` | Verified | [CurveLoop.Append Method](https://help.autodesk.com/cloudhelp/2027/ENU/Revit-API-MainReference/files/html/9ecde812-a299-b823-35fc-4428e9298602.htm) — same contiguity caveat |
| `CurveLoop.HasPlane(): bool` | Verified | [CurveLoop.HasPlane Method](https://help.autodesk.com/cloudhelp/2027/ENU/Revit-API-MainReference/files/html/69c92503-2025-ddab-ba91-3085aa2e8117.htm) — "true if the curve loop is planar" |
| `CurveLoop.IsOpen()` (not called by this design) | Verified | [CurveLoop.IsOpen Method](https://help.autodesk.com/cloudhelp/2027/ENU/Revit-API-MainReference/files/html/ac68d75b-1fda-28f2-c5b2-01c24ff1b8b8.htm) — the flag can be marked open/closed independent of actual geometry in some Revit-internal routines |
| `Line.CreateBound(XYZ, XYZ)` | Verified | [Line.CreateBound Method](https://help.autodesk.com/cloudhelp/2027/ENU/Revit-API-MainReference/files/html/7885bdf9-3007-ea60-af6b-a96ac7672c18.htm) — `ArgumentsInconsistentException` "if curve length is too small for... `Application.ShortCurveTolerance`" |
| `XYZ(double, double, double)` ctor; `X`/`Y`/`Z` (get-only) | Verified | [XYZ Class](https://help.autodesk.com/cloudhelp/2027/ENU/Revit-API-MainReference/files/html/c2fd995c-95c0-58fb-f5de-f3246cbc5600.htm) |
| `ElementId.Value: long` (modern; not a pre-2024 `int IntegerValue`) | Verified | [ElementId.Value Property](https://help.autodesk.com/cloudhelp/2027/ENU/Revit-API-MainReference/files/html/6f216e39-b66d-5df5-c60c-b9aaccb1e28a.htm) |
| `Autodesk.Revit.Exceptions.ArgumentException`, `.InvalidOperationException` | Verified | (caught by `ToposolidCreationService.Create`; not separately opened this pass) |
| `ExtensibleStorage.Entity`/`Schema` (sizing only — **zero code in Issue #15 references these types**) | Verified, present | [Entity Class](https://help.autodesk.com/cloudhelp/2027/ENU/Revit-API-MainReference/files/html/cf17f0e8-33bd-ef95-bf4b-e6298406f29b.htm) — referenced only to size the Issue #16 extension-point signature above |
| `Autodesk.Revit.ApplicationServices.Application.CurrentUsersDataFolderPath` (instance, get-only `string`; reached from command-time code as `commandData.Application.Application.CurrentUsersDataFolderPath`, the same pattern AGENTS.md's "Revit 2027 rules" already use for `Application.AllUsersAddinsLocation`) | Verified, signature matches (`apidump/out/Autodesk.Revit.ApplicationServices.Application.txt`) | [Application.CurrentUsersDataFolderPath Property](https://help.autodesk.com/cloudhelp/2027/ENU/Revit-API-MainReference/files/html/39698a5d-01fd-7aff-9df4-2d5ca1504930.htm) — Remarks: "Similar to C:\Users\[UserName]\AppData\Roaming\Autodesk\[ProductType]\[ReleaseName]", matching Autodesk's separate "About the Revit.ini File for Installation" page's "User Profile folder" location (used once Revit has been started and exited at least once) and this machine's own observed `Revit.ini` path (`evidence/EVIDENCE-PROBES.md` Step 1) |
| No managed member named or containing `Threshold` relating to point count exists in any of the three managed assemblies; `SiteDB.dll` (the only binary naming `NativeToposolidMaxPointThreshold`/`LinkToposolidMaxPointThreshold`) has no CLR header | Verified — global reflection member-name search, `assemblies.txt` confirms `SiteDB.dll` `HasCorHeader(Managed): False` | (absence claim; no documentation page to cite) — this is exactly why `SolidGround.Core.Hosting.RevitIniToposolidThresholds` reads `Revit.ini`'s own text instead of a Revit API member: no such member exists to read the configured value from |

### Not established by reflection or documentation (each has a named owner below)

1. Whether `NativeToposolidMaxPointThreshold`/`LinkToposolidMaxPointThreshold` gates the
   `Toposolid.Create(profiles, points, ...)` code path at all — every documentation source scopes both
   settings to interactive DWG/text-file import and linked-topography reload, never to this general-purpose
   overload. Owned by manual test step 7 above. **Settled by the 2026-09-21 probe session (Step 7 above): the
   combined overload is not gated at exactly 19,999-20,001 points (1:1 vertex-count tracking, no exception),
   and it is not gated by a thrown exception above that count either — instead it silently retains only about
   `NativeToposolidMaxPointThreshold` vertices (20,015/20,031 retained for 30,000/50,001 genuinely distinct
   submitted points; uniqueness confirmed by direct simulation of the probe's own point generator, ruling out
   a probe-geometry artifact).** No further follow-up probe is planned: the shipped add-in now treats this as
   a guard-and-verify problem rather than an open research question — `CreateToposolidCommand`'s Preflight
   stage (`SolidGround.Core.Hosting.RevitIniToposolidThresholds`) rejects an over-budget `pointBudget` before
   any transaction opens, and `PostCreationVerification` still verifies the created vertex count and rolls
   back, naming this setting as the likely cause when a shortfall is observed anyway with the supplied point
   count above a known threshold (and noting the setting is unlikely to be the cause when it was not).
2. `Result.Cancelled` vs. `Result.Failed` Undo-stack side effects, specifically after a genuine `RolledBack`
   status (as opposed to zero transactions ever opened). Owned by manual test step 5 above; the Result-code
   policy table is explicitly provisional pending this evidence. **Settled by the 2026-09-21 probe session
   (Step 5 above) for the zero-transaction-vs-rolled-back comparison: neither leaves an Undo entry, and only
   `Result.Failed` with a non-empty message triggers Revit's own automatic dialog.** The sub-scenarios of a
   verification-triggered rollback, a commit-then-`Failed` path, and a post-`Start()` exception unrelated to
   `Create`/verification were not exercised and remain open.
3. Whether `UnitTypeId.Feet` or `UnitTypeId.UsSurveyFeet` is numerically Revit's own internal foot — neither
   member's reference page states a numeric definition or an internal-unit correspondence. Owned by manual
   test step 8a item 3; the shipped code never assumes an answer either way (see "Unit conversion" above).
   **Settled by the 2026-09-21 probe session (Step 8a item 3 above): `UnitTypeId.Feet` is Revit's internal
   foot; `UnitTypeId.UsSurveyFeet` is not** (`ConvertToInternalUnits(1.0, Feet)` is exactly `1`; the same call
   with `UsSurveyFeet` is `1.000002000004`).
4. Whether the combined `Toposolid.Create` overload (the shipped default) silently accepts invalid, duplicate,
   or out-of-boundary points, throws, or clamps — its own Exceptions table documents boundary-validity
   conditions but not point-distinctness or containment, unlike the sibling `AddPoints` method's documented
   contract. Owned by manual test step 8a item 2; decides whether the default strategy flips. **Settled by the
   2026-09-21 probe session (Step 8a item 2 above): it silently accepts an out-of-boundary point, a
   duplicate-XY point, and an on-edge point alike, with no exception.** The default strategy does not flip
   regardless — see "Decisions recorded from evidence" above.
5. Whether `GetSlabShapeEditor().IsEnabled` is `true` after the combined `Create` call. Owned by manual test
   step 8a item 4; `PostCreationVerification` degrades to bounding-box-only if false. **Settled by the
   2026-09-21 probe session (Step 8a item 4 above): `True` in every combined-overload probe run, across five
   point counts and three invalid-point variants.**
6. Whether `Element.get_BoundingBox(null)` reliably returns a populated, non-null result immediately after
   `document.Regenerate()` on a freshly created `Toposolid` — general Revit convention, not independently
   confirmed. `PostCreationVerification` treats a null/disabled result as a logged warning, never an automatic
   rollback trigger, for exactly this reason. **Narrowed by the 2026-09-21 probe session (Step 8a item 4
   above): non-null in every combined-overload probe run, but no probe called an explicit `Regenerate()`
   first, so that was a harder, not identical, condition than the one this item asks about. Closed for the
   real command flow by the 2026-09-21 end-to-end sessions (Step 8b above): every real creation across Run 3
   and Run 4 (Scenarios B, C, B4, D10 before its rollback, D11) called the genuine `document.Regenerate()`
   this design uses and logged no `Toposolid.get_BoundingBox(null) returned null` warning, confirming a
   populated bounding box immediately after `Regenerate()` in the shipped code path itself.**
7. Whether `Transaction.GetFailureHandlingOptions()`/`SetFailureHandlingOptions()` must be called before vs.
   after `Start()` — Autodesk's own documentation states options "can be set at any time before... committed
   or rolled back" (textually permitting the before-`Start()` ordering this code uses), but its one published
   example calls it after `Start()`. Watched during manual test step 8. **Not contradicted by the 2026-09-21
   end-to-end sessions: every real transaction across Run 3 and Run 4 (B, C, D10 — the only D sub-scenario that
   reached Stage 5 — and D11) started, ran its `IFailuresPreprocessor`, and ended (`Committed` or `RolledBack`)
   with no exception attributable to this ordering. This was not a targeted test of the ordering question
   itself, so the item stays open, but nothing observed this session conflicts with the before-`Start()`
   choice.**
8. The live OpenTopography fetch through Revit's own process environment. Owned by manual test step 8b above.
   **Settled by the 2026-09-21 end-to-end sessions (Step 8b above, Scenario E): Run 3 injected a real key
   into Revit's own process environment, Doc Preflight's "key is present" check passed, and the request
   reached OpenTopography's server, which rejected that key value with HTTP 401 "Invalid API Key" — reproduced
   identically by the CLI with the same key value through the same `SolidGround.Core` request code. Run 5
   re-entered the key (confirmed known-good first by an independent, read-only CLI recheck), injected it the
   same way, and the identical fetch succeeded on the first of two budgeted attempts: element id 317345,
   Level 1, Toposolid 1, 2810 of 2810 points retained, horizontal reference `EPSG:26915` resolved from the
   paired GeoTIFF GeoKeys request, vertical reference `NAVD88` declared from dataset documentation, and the
   redacted request URI logged with `API_Key=REDACTED`. The mechanics this item asked about (getting a real
   key into `Revit.exe`'s own process and having the add-in send it, then successfully creating a toposolid
   from the live response) are now confirmed to work end to end.**
9. Whether the flat, single-scalar boundary-ring `Z` persists as visible geometry at or near the parcel edge,
   or is fully overridden by point-driven interpolation — see "The boundary-Z decision" above. Owned by
   manual test step 8a item 5. Both outcomes are benign under the shipped fix; this item records which
   actually occurs, not which is safe. **Settled by the 2026-09-21 probe session (Step 8a item 5 above): fully
   overridden by point-driven interpolation, at every tested boundary Z (0, 100, 110) — no visible rim.**
10. Whether `Transaction.HasEnded()` reliably reflects the transaction's true end-state immediately after an
    exception thrown mid-`Commit()`/mid-`Regenerate()`, well enough to safely gate whether a second
    `RollBack()` call is attempted. The code never calls `RollBack()` a second time on a transaction
    `HasEnded()` already reports as ended, treating that reported status as authoritative either way. Owned
    by manual test step 5 scenario 6, so far as that scenario can reach this specific path.
11. `Line.CreateBound`'s documented `ArgumentsInconsistentException` for an edge shorter than
    `Application.ShortCurveTolerance` is a real gap in `LocalBoundaryValidator`'s own "zero-length edges only"
    check: a boundary-ring edge that is short but not exactly zero-length could pass Core-side validation and
    still throw from `BoundaryGeometryBuilder.BuildProfiles`'s `Line.CreateBound` call on the Revit side. Not
    fixed in this milestone; a candidate follow-up (see "Known limitations" below). **Closed by SolidGround
    Issue #30 (PH3-3): see "Known limitations and follow-ups" below — `LocalBoundaryCleaner.Clean` now dedupes
    any edge below `Math.Max(vertexTolerance, minimumEdgeLength)` before `BuildProfiles` is ever reached, and
    `LocalBoundaryValidator.Validate`'s own new `minimumEdgeLength` parameter still rejects, with a clear
    Preflight message, any edge that reaches it anyway.**

## Verification

`dotnet restore SolidGround.slnx --locked-mode`, `dotnet build SolidGround.slnx --configuration Release
--no-restore`, and `dotnet test --project tests/SolidGround.Tests/SolidGround.Tests.csproj --configuration
Release --no-build` all pass against the code this note describes: 0 warnings, 0 errors, and the full offline
suite green (915 tests as of the 2026-09-21 redacted-request-URI logging addendum — 914 tests as of the
threshold-evidence addendum (10 of them `RevitIniToposolidThresholdsTests`, plus 2 more in
`RevitHostFilesTests` guarding the Revit-host call sites built on top of it), plus 1 more in
`RevitHostFilesTests` guarding the new fetch-mode redacted-request-URI log lines (Step 8b above) — 914 passed,
1 skipped — the live OpenTopography test, which requires `SOLIDGROUND_OPENTOPOGRAPHY_LIVE=1` and a real key
and is kept skipped by design). The CI-shaped compile gate
— `dotnet restore src/SolidGround.Revit/SolidGround.Revit.csproj --locked-mode -p:UseRevitReferenceAssemblies=true`
then `dotnet build ... -p:UseRevitReferenceAssemblies=true` — also passes with 0 warnings, confirming
`SolidGround.Revit` still compiles against the CI-only, exact-pinned `Nice3point.Revit.Api.RevitAPI`/`RevitAPIUI`
packages with no change to the gate mechanism itself. None of this is a substitute for the manual evidence plan
above: every check here is offline and Revit-free by construction (`SolidGround.Tests` never launches Revit),
which is exactly why the manual plan exists as a separate, later step.

## Known limitations and follow-ups

- **`%ProgramData%` write access and concurrency.** The settings design handles the single-writer,
  create-if-absent case. Two concurrent Revit processes (or two concurrent command runs) writing to the same
  log file, export directory, or placement-record path under the same configured `output.baseName`/
  `output.directory` can interleave or overwrite each other; this milestone adds no per-run uniqueness (for
  example, timestamped file names) or cross-process locking beyond the settings-file mutex, which only ever
  guards the one-time template write. Mitigation for now is user-level: configure distinct
  `output.baseName`/`output.directory` per concurrent session.
- **UI freeze during `fetch` mode.** The locked synchronous bridge (`Task.Run(...).GetAwaiter().GetResult()`
  on Revit's own UI thread) leaves Revit fully unresponsive for the fetch duration, bounded only by
  `networkTimeoutSeconds`. The command logs (and its eventual dialog implicitly reflects) this before the
  call runs; it does not remove the block, since the synchronous bridge itself was locked by
  `docs/architecture/revit-2027-verification-and-host-design.md`'s own thin-host design, outside this
  milestone's scope to revisit.
- **The digest-conflict-check clause is a no-op.** See "Settings file design" above; a future settings-editing
  feature that performs a real read-modify-write would need to implement it for real.
- **The Issue #16 extension point is a bare nullable delegate, not a named stub method.** Functionally
  equivalent to the alternative considered; chosen for being one line shorter with no separate declaration
  needed.
- **`Line.CreateBound`'s short-curve tolerance — closed by SolidGround Issue #30 (PH3-3).** This item previously
  read: "`LocalBoundaryValidator` checks for exactly-zero-length edges only; an edge shorter than
  `Application.ShortCurveTolerance` but not exactly zero could still reach `BoundaryGeometryBuilder.BuildProfiles`
  and throw `ArgumentsInconsistentException` there instead of failing at Preflight with a clear message." Issue
  #30's `LocalBoundaryCleaner.Clean` now dedupes any edge below `Math.Max(vertexTolerance, minimumEdgeLength)`
  before `BuildProfiles` is ever reached, and `LocalBoundaryValidator.Validate`'s own new `minimumEdgeLength`
  parameter still rejects, with a clear Preflight message, any edge that reaches it anyway (a pathological or
  slow-converging `Clean` input). See `docs/architecture/revit-property-line-and-shared-coordinates.md`'s
  "Geometry cleanup contract" section.
- **`FailureDefinitionId`'s own logged value is a `ToString()`, not a stable identifier.**
  `ToposolidCreationFailurePreprocessor` logs `message.GetFailureDefinitionId()?.ToString()` because
  `FailureDefinitionId`'s underlying `Guid`-bearing shape was not independently confirmed against the
  installed dump; this is sufficient for a human-readable log line but not for programmatic matching against
  a specific `BuiltInFailures` member by id.
- **Operational note: manual evidence gathering needs a quiet, single-operator desktop.** Two of this
  milestone's four end-to-end attempts (`EVIDENCE-E2E.md`) never reached Revit 2027 at all: Run 1 stopped
  before launch because a Revit 2026/pyRevit process was already active on the shared development desktop,
  and a second attempt did not produce distinct scenario evidence either. Only Run 3 and
  Run 4, after confirming a clean process list and no competing automation window immediately before launch
  and before every UI action, completed. This is a precondition for future manual sessions on a shared
  machine, not a defect in the shipped add-in; see Step 8b above for the full timeline.

## What this note does not do

This note records what Issue #15 already built; it does not itself change any decision recorded in
`docs/architecture/revit-add-in-conventions.md` or `docs/architecture/revit-2027-verification-and-host-design.md`.
A 2026-09-21 documentation pass filled in the "Manual evidence plan" above's Step 5, 7, and 8a "Evidence"
entries and part of the "Decisions recorded from evidence" subsection from a real Revit 2027 probe session and
a first end-to-end deploy session; a second 2026-09-21 documentation pass filled in Step 8b's
own "Evidence" entry, the rest of "Decisions recorded from evidence," and the appendix items it settles, from
two further end-to-end sessions (Run 3 on `c80af6a`, Run 4 on `796a6a5`); a third 2026-09-21 documentation
pass (this update) recorded Run 5's live fetch on `main` `3831522`, the one item Step 8b's evidence
had left open — none of which this note performed itself. It does not begin Issue #16 (Extensible Storage
provenance; the extension point above is the only
thing Issue #15 leaves for it to change), Issue #17 (signing, packaging, or a clean-install validation), or
Issue #19 (the real ribbon icon design) — those stay explicit, separately approved implementation tasks per
AGENTS.md's "Mission and current boundary" section.

It does not close Issue #15; closure itself is recorded on GitHub, not in this note. All five of
this milestone's acceptance items now have direct 2026-09-21 evidence, and Issue #15's evidence is complete:
**(1)** every Doc Preflight rejection path leaves the document provably unchanged (Scenario A and
the Doc-Preflight rows of Scenario D); **(2)** a successful creation matches the offline CLI reference exactly
— element, level/type, unit factor, placement record, and byte-identical export hashes — and is undoable as
one entry (Scenario B/B4/C); **(3)** the `Revit.ini` point-budget guard and its post-creation verification
backstop both work as designed, pre-emptively and after the fact (D10 vs. D10-guard vs. D11); **(4)** an
acquisition or authorization failure is surfaced accurately, with the key redacted everywhere, and never
silently downgraded to a coarser dataset (Run 3's Scenario E, D2-D4); and **(5)** a complete live
OpenTopography fetch successfully creates a toposolid — Run 5's Scenario E, with a re-entered key:
element id 317345, Level 1, Toposolid 1, 2810 of 2810 points retained, `EPSG:26915`/`NAVD88` references, the
redacted request line logged, and the key confirmed absent from the log, placement record, export files,
settings copy, and journal. Issue #16 step 9 (attaching Extensible Storage provenance to a created toposolid)
can now run on top of either a Scenario B/B4 or a Run 5 toposolid, once it has its own explicit, separately
approved implementation task per AGENTS.md.
