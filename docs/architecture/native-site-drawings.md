# Native site drawings for Revit 2027

After a successful parcel creation, **Create site drawing** writes a compact
`Site.rvt` and a single-sheet `Site.pdf` under a unique subfolder of the export
directory. Review both before distribution. Print the PDF at actual size on
17 × 11 inch paper. The plan scale applies only to the plan. The shaded view
has its own scale. This is a site-form study. Critical elevations require
field verification. It is unsuitable for surveying or foundation grading.

## Model and sheet

The command starts from a new imperial project without a project template.
It never copies the active project, loads a family, purges existing content
or writes shared coordinates to the drawing. Only the new document is
closed. A failure during this optional action leaves the original committed
terrain in place. Treat partial output as incomplete.

The drawing uses the same local samples, terrain profiles and separate legal
loops as creation. It verifies the new toposolid and closed property line and
attaches the original terrain identity and reversible V2 or V3 provenance.
The sheet starts in projected grid orientation. Source heights in meters
include the local frame's vertical origin. Each contour is set at an absolute
interval converted to the model's local internal units. Every fifth one has
a stronger pen. A nearly flat site can have no contour crossings. If the
parcel or terrain extent has a NODATA warning, the sheet also carries a
partial coverage notice. Blank space alone cannot distinguish a missing
elevation from a surface that never crosses a contour.

The plan and isometric are native views on a sheet with a detail-line border,
three text types and no title block family. The blank project's default
system content remains. Scale comes from the model bounds and measured
viewport extents. The plan-to-paper transform locates the retained high and
low samples and selected major contours on the upper terrain facets. Labels
avoid the outer and inner boundaries. Notes, leaders and scale graphics are
editable sheet annotations. Regenerate the drawing after changing terrain,
view positions or scale. They do not track edits automatically.

## 2027 SDK evidence

Verified against Autodesk Revit 2027.4 (27.4.0.31), installed SDK
`RevitAPI.xml`, `RevitAPIUI.xml` and the corresponding assemblies. The
following are the SDK member names used to locate the contracts. The
[creation](revit-toposolid-creation.md) and
[property-line](revit-property-line-and-shared-coordinates.md) contracts
still apply.

| Purpose | Autodesk 2027 API members |
| --- | --- |
| Completion and file lifecycle | `TaskDialog.AddCommandLink`, `TaskDialogCommandLinkId.CommandLink3`, `TaskDialogResult.CommandLink3`, `Application.NewProjectDocument(UnitSystem)`, `Document.SaveAs`, `SaveAsOptions.Compact`, `Document.Close`, `Application.OpenDocumentFile` for read-back |
| Surface | `ToposolidType.GetContourSetting`, `ToposolidType.SetContourSettting` (SDK spelling), `ContourSetting.GetContourSettingItems`, `RemoveItem`, `AddSingleContour`, `BuiltInCategory.OST_ToposolidContours` and `OST_ToposolidSecondaryContours`, `UnitUtils.ConvertFromInternalUnits` |
| Vertex fingerprint | `SlabShapeEditor.SlabShapeVertices`, `SlabShapeVertexArray.Size`, indexed `Item`, `SlabShapeVertex.Position`. Read the collection once per fingerprint. Repeated access rebuilt native wrappers at each index on the large test model. Every vertex is still included. |
| Views | `ViewPlan.Create`, `GetViewRange`, `PlanViewRange.SetOffset`, `SetViewRange`, `View3D.CreateIsometric`, `SetSectionBox`, `IsSectionBoxActive`, `View.ViewTemplateId`, `CropBox`, `CropBoxActive`, `CropBoxVisible`, `DisplayStyle`, `Scale`, `CanCategoryBeHidden`, `SetCategoryHidden`, `SetCategoryOverrides`, `SetElementOverrides`, `Element.CanBeHidden`, `View.HideElements`, `OverrideGraphicSettings.SetProjectionLineWeight` and `SetProjectionLineColor` |
| Paper | `ViewSheet.Create` with `ElementId.InvalidElementId`, `SheetNumber`, `GetAllViewports`, `Viewport.Create`, `GetBoxOutline`, `SetBoxCenter`, `GetProjectionToSheetTransform`, `View.GetModelToProjectionTransforms`, `TransformWithBoundary.GetModelToProjectionTransform`, `Transform.OfPoint`, `StartingViewSettings.GetStartingViewSettings` and `ViewId` |
| Annotation | `Document.GetDefaultElementTypeId`, `ElementType.Duplicate`, `TextNote.Create`, `TextNoteOptions.HorizontalAlignment` and `VerticalAlignment`, `BuiltInParameter.TEXT_FONT`, `TEXT_SIZE`, `TEXT_STYLE_BOLD`, `VIEWPORT_ATTR_SHOW_LABEL`, `Line.CreateBound`, `ItemFactoryBase.NewDetailCurve` |
| PDF | `Document.Export(String, IList<ElementId>, PDFExportOptions)`, `PDFExportOptions.SetExportInBackground(false)`, `Combine`, `FileName`, `PaperFormat` (ANSI B), `PaperOrientation` (landscape), `PaperPlacement` (center), `ZoomType`, `ZoomPercentage` (100), `ColorDepth` (grayscale), `HideCropBoundaries`, `HideScopeBoxes`, `HideReferencePlane`, `HideUnreferencedViewTags` |

## Local drawing evidence

Use the [field dashboard procedure](comparison-benchmark.md#drawing-comparison).
Each ignored `artifacts/field/native/NNN.json` contains `reduced` and
`standard` records with relative paths to the PDF, its preview PNG and an
optional editable RVT. Alongside each PDF, the same basename has a Revit
measurement report (`.audit`), a parsed and rasterized PDF report (`.json`)
and the measured graphic scale length in pixels (`.bar`). Generated reports
and property data remain local. No Autodesk binaries or PDF dependencies
are required by the dashboard.

Run `node --test scripts/TerrainBench/drawing.test.mjs scripts/TerrainBench/nativeProof.test.mjs`
and `node scripts/TerrainBench/field.mjs`. The latter rechecks the print
against the point CSV, origin, mapped area and earlier measured Revit grid.
The comparison allows 0.00001 m between two numerical evaluations of the
same surface and 0.0001 square meter for area. These are reproduction
tolerances, not source accuracy claims. A PDF can pass reproduction checks
and still show substantial simplification error. Check the terrain residuals,
sample support and warnings separately. Visual review means inspection of
the rendered sheet, separate from owner acceptance or physical print proof.

## Local verification, 2026-12-15

The signed diagnostic used the production composition and PDF export methods
in disposable projects on Revit 2027.4 Education (noncommercial), with a
20,000-point host threshold. It exercised the drawing methods directly,
without clicking through the completion dialog. Two of 511 inputs remained
declined. Both budgets for 509 tracts produced 1,018 one-page PDFs. Twelve
compact examples from six sites were closed, reopened, checked for their
two viewports, toposolid and property line, then printed. The other cases
used rolled-back transaction groups. All cases added zero families and
three types relative to the blank project. The models retained its seven
default families.

All 1,018 passed the automated comparison. The largest graphic scale error
was 1.016 pixels at 80 pixels per inch. No valid centers were uncovered.
Two tracts each retained one unsupported center at both budgets. Four tracts
with missing cells were reprinted with the partial coverage notice. A
complete-coverage control retained the same terrain measurements without
the notice. The 192 visually inspected previews included all 88 sites with
off-axis sketch warnings. No mapped segment was straightened to silence
those warnings. Other previews remain open for visual review.

Both local diagnostic builds report version `0.1.0+3bef550af72dc6bfef0f019c1dc04ab7bb214b9e`
from the pre-commit checkout. The signed binary hashes distinguish them.

| Evidence | MVID | SHA-256 |
| --- | --- | --- |
| Main run | `ffe36cbe-a2ef-4aaf-92fb-f5cfdcc2d345` | `ADD6F3758CAA3A29DB31D1DFE236924748F4667EEC252A5933D2C0543D9E9590` |
| Partial coverage and control | `c42e7248-59ff-43f1-8f6f-2fa8f65f0192` | `EAAD59E69A6F31FD04D286029194B481CADE658E9923E16972EEF66FB5C25035` |

## Terrain at the cut

The horizontal sketch defines the footprint. The finished perimeter needs a
separate height at each station. On the steep pilot the old surface was 46.71 m
away from the interpolated grid 2 cm inside one cut, even though every retained
sample was present. An integrity check on retained points alone cannot see this.

We compared these approaches in disposable Revit 2027 models.

- Shading removes facet lines in the axonometric view. It leaves the low rim in
  sections and in the model.
- Subdividing the horizontal sketch alone gave Revit more points on the wrong
  plane. On the nine-hole pilot at 1,600 points the whole-site RMS difference
  increased from 0.559 to 0.865 m.
- Adding boundary samples to the creation point list required spare capacity.
  Some stations still fell to the sketch plane.
- Editing the native sketch vertices after creation kept the interior samples
  and controlled the cut directly. This is the parcel path in both the working
  model and the independent sheet document.

### Construction

`TerrainCut` divides each cleaned straight terrain segment into equal lengths
no longer than the smaller grid pitch, including inner rings. The native property
line keeps its own original profile. No buffer is added. At a station, use
bilinear interpolation on the source raster before clipping. At the raster
limit or a missing neighbor, use only a valid pixel whose footprint contains
the station. With no such pixel there is no sampled offset. The missing-data
diagnostics still apply. A point on a cut is an estimate, never a survey shot.

Use the lower of the supported cut and retained minima for the horizontal
sketch. The combined creation overload can set its level offset from the lowest
retained point regardless of sketch Z. On the long slope the difference was
0.730 m. Lower that offset by the difference, regenerate, and restore the
retained vertices relative to the new plane. Set perimeter offsets relative to
the same plane. Require every sampled station to match and keep the existing
retained-point verification and rollback. The 1,600 and 15,000 budgets count
source points. Sketch vertices add native geometry and can multiply Revit's
slightly-off-axis warnings. We keep the original bearings and report warnings.
The drawing uses a weight 4 property line and shaded axonometric view.

### Verification basis

The installed Autodesk Revit 2027.4 SDK (`RevitAPI.xml` and `RevitAPI.dll`,
host 27.4.0.31) supplied the member signatures and enum values used here.
See `Curve.Length`, `Curve.Evaluate(double, bool)`, `CurveLoop()`,
`CurveLoop.Append`, `Line.CreateBound`, `UnitUtils.ConvertFromInternalUnits`
and `ConvertToInternalUnits`, `Element.get_Parameter`,
`BuiltInParameter.TOPOSOLID_HEIGHTABOVELEVEL_PARAM`, `Parameter.AsDouble`,
`Parameter.Set(double)`, `Document.Regenerate`, `Toposolid.GetSlabShapeEditor`,
`SlabShapeEditor.SlabShapeVertices`, `SlabShapeVertexArray.Size` and its indexer,
`SlabShapeVertex.Position`, `SlabShapeEditor.ModifySubElement(SlabShapeVertex, double)`,
`View.DisplayStyle`, `DisplayStyle.Shading`, and `View.SetElementOverrides`.
The level behavior and absolute offsets were checked in the running host.

Compare old and revised top faces at the same valid cell centers, separately
reporting the band within 2 m of any ring. For six pilots, also sample the
rim 2 cm inward at up to half-meter intervals where both surfaces and the
grid support a measurement. Sections show 2.4 m of terrain inward with a
second vertical scale for detail. The grid-center check alone misses the
strip between the last sample and the boundary. Grid agreement measures
reconstruction, not real-world elevation accuracy.

### Local Revit 2027.4 results, December 2026

The diagnostic build (signed Revit assembly SHA-256
`24B50DED4423DA61EC3DCE94C65BE242D21F29DE41929F957918E8886DB9DF95`)
ran the native construction and sheet code in disposable documents. It did
not exercise the interactive ribbon. Of 511 cases, 509 produced paired
drawings and two remained declined. All 1,018 revised exports passed the
automated sheet and surface comparisons. The twelve pilot models reopened.
These education-license files are for noncommercial review.

| Source point cap | Pooled edge-band RMS before | After | Lower maximum | Within 0.01 mm | Higher maximum |
| --- | ---: | ---: | ---: | ---: | ---: |
| 1,600 | 5.467 cm | 1.534 cm | 8 | 499 | 2 |
| 15,000 | 0.0829 cm | 0.0758 cm | 453 | 56 | 0 |

Each cap covered 3,087,522 valid centers, including 347,338 in the band.
Two previously unsupported centers remained covered per cap. No new ones
appeared. The maximum over the entire site never increased by more than
0.01 mm, the comparison precision used here. Two reduced-budget band
maxima increased by 5.83 and 6.74 mm. New triangulation can change heights
at omitted grid centers. At the steep pilot the rim RMS fell from 10.36 m
to 3.57 cm at both budgets. The six pilots all improved at the rim.

The largest combined source and sketch count was 18,228 on a host set to
20,000. At each budget 88 sites reported off-axis sketch lines, up to 596
warnings on one site. All remain visible in the audit. Automated checks do
not establish visual approval of every sheet.
