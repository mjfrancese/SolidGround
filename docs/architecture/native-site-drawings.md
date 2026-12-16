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
