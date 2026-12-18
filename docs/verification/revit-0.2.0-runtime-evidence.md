# Revit 2027 runtime evidence for SolidGround 0.2.0

Recorded 2026-12-17 against `docs/verification/revit-60-runtime-checklist.md`. Each case is marked passed,
failed (and what was done), or not run.

## Build and method

- Host: Revit 2027.4 (Education), Windows 11. Revit.ini sets no toposolid threshold, so the native
  threshold is the 20,000 default.
- First pass: release candidate from commit `ec31a32`. Final pass: the release package from commit
  `909df12`, which adds the pasted-polygon fix (`c7619b9`) and the shared outline-station code
  (`909df12`). That package was installed with its own `Install-SolidGround.ps1`. `Deploy-RevitAddIn.ps1
  -Verify` matched all 7 deployed files, and the toposolid's provenance reports
  `0.2.0+ec31a328…` on the first pass.
- Revit was driven by an agent through Windows UI Automation and window messages only (the
  handle-only method of earlier live sessions; no computer use, no screen capture). A disposable,
  unsigned inspector add-in read element state: counts, vertices, property-line curves, base and
  survey points, project position, and Extensible Storage fields. It also made three deliberate test
  mutations: copying elements in the same document, copying them to another project, and moving one
  slab vertex.
- Data: live USGS 1 m fetches at the public example site, the synthetic example-site parcel fixture used
  as a local parcel file, and the synthetic example-site raster for local-raster checks. Disposable
  projects come from the default Revit 2027 template. The Legacy v1 case used an unsaved copy of an
  owner model, which was deleted afterward.

## Native integrity

| Case | Result |
| --- | --- |
| Ordinary creation | Passed. A parcel run committed one toposolid and its property line together. 1,600 of 1,600 points; source-grid reconstruction 0 cm; Revit mesh maximum 0.00037 in. Revit reported 8 "slightly off axis" sketch warnings. The placement record's origin plus model X/Y reproduces the parcel's UTM corners within 1 mm. One Undo removed both elements; Redo restored them with the same ids and UniqueIds. After save and reopen, v2 provenance was fully readable: build identity, references, origin, unit, counts, parcel and license text, original document and UniqueId, vertex fingerprint. |
| Point threshold rejection | Passed. A 50,000-point budget showed a message naming the machine's 20,000 threshold and its Revit.ini path. Create stayed disabled, with no acquisition and no transaction. Lowering the budget through the dialog's Settings button re-enabled Create and kept the confirmed parcel; the floor reference had to be chosen again. |
| Vertex corruption | Not run. This needs a bounded diagnostic build. Verification behavior was not inferred from Core tests. |
| Exact repeat | Passed. Refused, listing the existing id. No new elements; export files were not rewritten. Also refused after save and reopen. |
| Changed content | Passed. A different point budget for the same parcel was refused, with the existing id. |
| Copy and edit | Passed. A copy in the same document was refused ("more than one … identity stem", both ids). A copy in another project was refused ("different current UniqueId … copied or stale"). An edited vertex was refused ("does not match its current native terrain vertices"). |
| Save As | Recorded. A file-level copy of the saved model, opened under a new name, kept its CreationGUID and UniqueIds and was treated as the same lineage (exact repeat refused). Revit's own Save As command was not exercised. |
| Legacy v1 | Passed. A model holding one v1-provenance toposolid asked, on each run, for acknowledgement "for this run only". Cancel created nothing. Yes created one v2 terrain. The next run asked again, and Yes did not bypass the v2 duplicate refusal. The v1 element's 36 fields and vertices were unchanged. |
| Shared-coordinate opt-in | Passed. The option starts off on every run. The opt-in write set the east/west and north/south project position to the recorded origin (exact in meters), with elevation 0 and angle 0. Revit moved the survey point. The record shows `verified: true`. A second opt-in run in the now-coordinated model was refused by Preflight and changed nothing. |
| Failure recovery | Partly passed. These cases each changed nothing and gave an actionable message: a raster smaller than the parcel (local-raster mode), an export folder that cannot be created, a 1 mm legal edge, and a rejected access key. A cancelled run left the Undo and Redo stacks unchanged. Not run: no valid legal samples, NODATA/topology warnings, and a forced transaction failure. |
| CRS display | Partly passed. Live fetches report convergence in radians and degrees and a dimensionless point scale from the resolved grid CRS. The Lambert conformal conic fixture smoke was not run in Revit. |
| Completion | Passed. Show terrain opened a view showing the new toposolid, after Revit's own "search closed views?" prompt. The outcome text carries the save reminder. Open export folder was not clicked. |

## UI and setup

| Case | Result |
| --- | --- |
| No active document | Not applicable as written. Revit 2027.4's Home view has no ribbon, so Settings and Create are reachable only with a model open. |
| Fresh settings | Passed. Starting new settings, the source, a local parcel file (with its label and license) and the export folder were all set in the dialog, and Save wrote the per-user file. |
| Legacy settings | Passed. Cancel left no per-user file and the legacy bytes unchanged. Import kept the legacy bytes, rebased the registry path, and carried over origin and extension, with no shared-coordinate setting. |
| Malformed/future settings | Passed for malformed JSON. Start new settings was offered. Cancel, and Start new followed by Cancel, both left the bytes unchanged. Future schema was not run. |
| Competing save | Passed. A save over a changed file was refused, with Reload saved and Reapply draft offered and the other edit kept. Reapply draft, after confirmation, saved the draft over the latest file. |
| Session keys | Passed. The key field is masked. A session key took precedence over the environment key, and its rejection was redacted. The key never reached settings, logs or exports. Clear restored the environment key, and a restart cleared the override. Not run: Settings Cancel with unsaved key text. |
| One-click Find | Passed for coordinates. One Find reached Parcel with the single location shown. Address and ambiguous-location cases were not run. |
| Parcel confirmation | Passed, with one finding. The details explain containment, area, source, license and accuracy, and Use this parcel confirms. The row for a containing parcel says "Nearby distance: 0.0 ft" (#36). |
| Source repair | Not run. |
| Cancellation/stale completion | Not run. |
| Other area options | Passed for bounding box, radius and pasted polygon. A pasted polygon failed on the first build (wrong WGS 84 reference) and passed after the fix in `c7619b9`. File Browse was not run (it uses the same path). |
| Help/links/estimate | Partly passed. The estimate labels itself as a fetch-envelope approximation. Map and portal links were not opened. |
| Keyboard/accessibility | Not run with a keyboard or screen reader. UI Automation findings are listed below. |
| Themes/scaling | Not run. |
| Terrain edge experiment | Not run (owner experiment). |
| Formative-user rounds | Not run. The owner chose to release without them. |

## Findings not fixed in 0.2.0

0.2.1 fixes or explains each of these; see `revit-0.2.1-runtime-evidence.md`.

- Location type, elevation mode and the Review summary show internal enum names ("BoundingBox",
  "LocalGeometry", "Process", "Fetch · 15000 points · UsSurveyFoot").
- List and combo items expose record dumps as their accessible names (for example
  "AddressGeocodeCandidate { … }" and "NamedElevationCandidate { … }"). The Settings error message is
  hidden from screen readers, because its accessible name "Settings error status" replaces its text.
- Review for a bounding box shows the parcel-only "cadastral/assessor tax-map" sentence. The
  Other-area text says a polygon "does not create a property line", but a pasted polygon does create one.
- The rejected session key's message names `OPENTOPOGRAPHY_API_KEY`, although the session key was in use.
- For a parcel, the fetch envelope is planned across every North American UTM candidate. For the
  1,600 m² example parcel this requested about 0.2 km² (207,980 cells outside the parcel).
- A settings file rewritten with a UTF-8 byte-order mark could not be reloaded for Reapply draft.
