# Native site drawings for Revit 2027

After a successful parcel creation, **Create site drawing** writes a compact
`Site.rvt` and a single-sheet `Site.pdf` under a unique subfolder of the export
directory. Review both before distribution. Print the PDF at actual size on
17 × 11 inch paper. The plan scale applies only to the plan. The shaded view
has its own scale. This is a site-form study. Critical elevations require
field verification. It is unsuitable for surveying or foundation grading.

## Model and sheet

The command creates a new project using the optional site template below.
Without that file it builds the same sheet in a blank imperial project.
It loads a title block and spot badge family in the blank workflow. It never
copies the active project, purges existing content
or writes shared coordinates to the drawing. Only the new document is
closed. A failure during this optional action leaves the original committed
terrain in place. Treat partial output as incomplete.

The drawing uses the same local samples, terrain profiles and separate legal
loops as creation. It verifies the new toposolid and closed property line and
attaches the original terrain identity and reversible V2 or V3 provenance.
The sheet starts in projected grid orientation. Convert the vertical origin
from its declared source unit and the local offset from Revit internal feet
to the same display unit before adding them. The sheet uses U.S. survey feet
(1200/3937 meters) by default, or international feet (0.3048 meters) for an
explicit international-foot export. Convert the area by the squared length
factor. The plan scale gives ground feet per printed inch, and the scale bar
uses the selected foot definition. Set contours at absolute intervals in
feet converted back to the model's local internal units. Every fifth interval defines a color break on the sheet. A nearly flat site can have no contour crossings. If the
parcel or terrain extent has a NODATA warning, the sheet also carries a
partial coverage notice. Blank space alone cannot distinguish a missing
elevation from a surface that never crosses a contour.

The plan and isometric are native views on a sheet with an ANSI B
title block family and five project text types. The blank project's default
system content remains. Scale comes from the model bounds and measured
viewport extents. The plan-to-paper transform locates the modeled high and
low vertices and selected major contours on the upper terrain facets. Labels
avoid the outer and inner boundaries. Notes, leaders and scale graphics are
editable sheet annotations. In the generated RVT, edit the toposolid in
Site - Site plan. The installed updater refits the two presentation views,
rebuilds colors, selects the matching family legend, and refreshes area,
relief, range, contour labels, spots and scale graphics on terrain or
parcel geometry changes. Generated annotations are replaced on refresh.
Keep manual annotations separate. The point counts and warning count describe creation.
Manual viewport or scale changes do not trigger a refresh. Changes made
without the updater may leave the display stale. The original project,
previously generated files and PDFs have no live link to this RVT.

## Optional imperial template

In Revit 2027 choose New Project, browse to
`%LocalAppData%\SolidGround\Revit\SolidGround Site Plan B.rte` and choose
Project. The same path enables the template for **Create site drawing** in
template-aware builds. Move the file elsewhere to use the blank workflow.
This does not change Revit's default project template. The add-in always
composes the export in a separate document.

The empty template starts with decimal feet, five text styles, two reusable
view templates, a SolidGround title block and four views. The aerial context
view hides the terrain and contains no imagery. Use only sourced imagery.
Keep sheet SG-01, the Site - Existing terrain and Site - Landform view names,
and the SG - Note, SG - Heading, SG - White, SG - Spot and SG - Title type names. Leave the viewports
unplaced. SolidGround fits the views and places both viewports once terrain
exists. Manual projects require manual placement and annotation. Revit
project length display and the declared foot definition on the exported
sheet are separate.

To reproduce the empty file in a disposable Revit session, create an imperial
document with `NewProjectDocument(UnitSystem.Imperial)`, create the companion
`SolidGround - Terrain 17 x 11.rfa` with `SiteDrawing.BuildTitleBlock`, run
`SiteDrawing.PrepareTemplate`, save with compact SaveAs to a new .rte path
and close the document. No project or site data is used. The local file is
kept outside source control.

The installed Revit 2027.4 SDK, RevitAPI.xml, documents
`Application.NewProjectDocument(string)` as the equivalent of New Project.
Additional members checked there include `Document.GetUnits/SetUnits`,
`Units.SetFormatOptions`, `FormatOptions(ForgeTypeId)`, `FormatOptions.Accuracy`,
`SpecTypeId.Length`, `UnitTypeId.Feet`, `View.CreateViewTemplate`,
`View.Duplicate(ViewDuplicateOption.Duplicate)` and `Document.SaveAs(string, SaveAsOptions)`.

In the six original comparisons before the family change, Revit created a project from the template
for each case and reopened all twelve saved models. The baseline used the
previous exporter. Reopened terrain vertices, sketch edges, property edges
and warning IDs matched between each pair. Both versions had seven families
and 249 types. The template added 4–8 KiB per model. Two sites retained two
off-axis warnings each. The other four had none. All twelve PDFs passed the
page, label and scale checks at 80 pixels per inch. Review the tight contours
on low relief and the stepped edge at missing data. These were API runs,
not a manual ribbon test. Regenerate the local comparison panel with
`node scripts/TerrainBench/templateReview.mjs artifacts/field` after the
paired measurements and files are present.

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
| PDF | `Document.Export(String, IList<ElementId>, PDFExportOptions)`, `PDFExportOptions.SetExportInBackground(false)`, `Combine`, `FileName`, `PaperFormat` (ANSI B), `PaperOrientation` (landscape), `PaperPlacement` (center), `ZoomType`, `ZoomPercentage` (100), `ColorDepth` (color), `HideCropBoundaries`, `HideScopeBoxes`, `HideReferencePlane`, `HideUnreferencedViewTags` |

## Local drawing evidence

Use the [field dashboard procedure](comparison-benchmark.md#drawing-comparison).
Each ignored `artifacts/field/imperial/NNN.json` contains `reduced` and
`standard` records with relative paths to the PDF, its preview PNG and an
optional editable RVT. The adjacent `imperial-index.js` supplies the revised
sheet, warning counts and geometric comparisons through `receiveImperial`.
Alongside each original PDF, the same basename has a Revit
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
  model and the independent sheet document. Since 2026-12-17 bounding-box,
  radius and whole-grid runs use it too: without it Revit extrapolated their
  outline heights from the nearest points.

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

## Off-axis sketch comparison and imperial reprints

The original edge construction divided every straight run at the source
pitch. Revit checks the sketch bearing on each line. A single long side
could therefore generate hundreds of copies of the same warning. The
creation preprocessor already recorded and dismissed transaction warnings.
The live comparison found that the document could still list them after
saving and reopening. The handling of warnings and errors is unchanged.

On the most affected example, separate creation transactions attributed
594 warnings to terrain and two to the legal property line. Creating at a
temporary angle produced zero initially but all 596 returned on rotating
back. A single straight sketch line with independent edge heights reduced
the total to four. Moving and restoring both elements still left four.

For the paired Revit 2027.4 study, a nonzero deviation below 0.2 degrees
from a multiple of 45 degrees identified all 88 affected properties and
none of the 421 controls. This is an observed construction heuristic,
not an Autodesk tolerance or permission to round bearings. On those runs,
keep the endpoints and insert intermediate shape points at their original
coordinates after regeneration. All other runs keep the existing sketch
construction. The separate legal profile is unchanged. The signed offset
and retained-point checks still run for both outputs.

### SDK and measurement evidence

The installed Autodesk Revit 2027.4 SDK, host 27.4.0.31, documents
`SlabShapeEditor.AddPoints(IList<XYZ>)` in `RevitAPI.xml`. It calls for
distinct XY coordinates inside the element boundary, an enabled editor
and regeneration after creation in the same transaction. Acceptance of
points directly on the boundary is empirical for this host. The combined
creation overload provides the enabled editor. The existing preflight
supplies `Application.ShortCurveTolerance`. One added point only 0.0295 in
from a retained sample did not survive as a distinct vertex. Retain that
station as a sketch corner when the separation is within this tolerance.

Additional diagnostic members verified in the same SDK include
`FailureMessageAccessor.GetFailingElementIds`, `GetFailureDefinitionId`,
`GuidEnum.Guid`, `FailuresAccessor.GetDocument`, `Document.GetWarnings`,
`Toposolid.SketchId`, `PropertyLine.SketchId`, `Sketch.GetAllElements`,
`Element.Id`, `ElementId.Value`, `CurveElement.GeometryCurve`,
`Curve.GetEndPoint`, `Line.CreateUnbound`, `XYZ.Zero`, `XYZ.BasisZ`,
`Transform.CreateRotationAtPoint`, `Transform.OfPoint`,
`CurveLoop.CreateViaTransform`, `ElementTransformUtils.RotateElement`,
`RotateElements`, `MoveElement`, `Document.ActiveProjectLocation` and
`ProjectLocation.GetProjectPosition` with its four position values.
The observed off-axis warning ID was `ec905b6a-064b-48e1-a6c7-51e2cf092490`.
No runtime filter uses this ID.

The imperial print check independently converts the retained point CSV
and source origin, checks the area, high and low notes, contour intervals,
foot definition and engineer scale, and measures the printed scale bar.
The grid comparison still runs in the source units. A different paper
scale moves the section locator in proportion to its distance from the
viewport center. Browser measurements and the review CSV use U.S. survey
feet for ground lengths, square feet for areas and inches for differences.

### Results of the imperial reprint and warning study

Revit 2027.4 generated 1,018 comparisons for 509 buildable study sites.
Both source declines remained declined. At each source budget the original
8,266 messages fell to 277, with 131 on the terrain and 146 on the
property line. Counts fell on 82 sites. Six retained their original counts
and the 421 controls remained clear. The remaining messages all identified
lines with real near-axis bearings. Their maximum measured direction
difference from the original lines was below 0.000001 degree. Project
position, parcel area and grid coverage passed the existing comparisons.
Two previously covered unsupported centers remained per budget.

The comparison kept both difference flags for one site. At each budget
25 perimeter heights differed by up to 0.00176 in. Independent interpolation
from the four adjacent source centers showed that every changed height was
closer to the input. At another site one height per budget also improved
by less than the comparison threshold. No sampled center was added or lost.
The largest grid-center change between the two edge constructions was
under 0.000012 in. This measures agreement with the previous mesh, not
field accuracy.

The close-point run originally failed its count check at 493 of 494
stations. With the sketch corner preserved, the original and revised
models both represent the close inputs with one vertex in the original
position. All 494 stations were applied and the retained-point check
passed before and after reopening. Warnings fell from 168 to three.
The revised construction affected this site alone in the recorded inputs.

Twenty revised files were reopened, moved and restored in disposable
transactions. No new warning appeared on edit. The 2,212 checked PDF files
include the pre-cut baseline, the revised sheet, and a separate intermediate
cut sheet for each originally affected case. Automated geometry, paper
scale and text checks are distinct from visual approval. These are
education-license outputs for noncommercial review. No working add-in
was replaced. The diagnostic runs exercised the sheet and terrain code,
not a ribbon click or the full interactive acquisition path.

Signed diagnostic Revit assembly SHA-256 values for the imperial batch
and the close-point rerun, respectively, were
`359EFD3B1D73F52802155722AA3BB4386E69BAF503028AD9CC18F72F3D29ACE2`
and `3B9671A83092ECE04966415D1F71C7051EFCA03880CA38B5DB7062F73CE53A34`.

## Editable elevation color study (2026-12-16)

Disposable Revit 2027.4 models only. No shipped behavior changed.
The installed 2027 SDK RevitAPI.xml entries for Document.Paint,
IsPainted, GetPaintedMaterial, Face.Triangulate, Material.Create and
Material.Color establish the face-paint path. On two models, all 3,516
and 30,538 top faces retained their paint after reopening. Assigning color
at each face center misplaces part of every face spanning a band break
(485 and 1,339 faces respectively). Paint alone also kept the old colors
after moving the terrain.

For the second path, intersect each upward triangle with horizontal
elevation planes, keeping the original units and vertical origin. Build
separate meshes per material within one DirectShape, including neutral
sides and contour curves. A single mixed-material mesh printed in one
color despite a successful build. The two sheet views hide the source
toposolid. It remains editable in other views. The display object adds
0.39 to 2.03 MB to the six compact models and needs visibility management
outside the sheet. It is derived geometry and must never enter terrain
quantities or serve as the source surface.

The installed RevitAPI.xml entries for TessellatedShapeBuilder,
TessellatedFace, DirectShape.CreateElement and SetShape, View.HideElements,
View.DisplayStyle and PDFExportOptions.ColorDepth cover this display path.
In build 27.4.0.31 all six color PDF renders matched their respective
pre-save renders byte for byte at 1,360 by 880 pixels. Projected area
before and after clipping agreed within 0.000001 square foot. This
checks the clipping calculation, not survey accuracy or print approval.

After reopening, the diagnostic registered a document-scoped IUpdater
using UpdaterRegistry.RegisterUpdater and AddTrigger with
Element.GetChangeTypeGeometry. Each model rebuilt after one interior
vertex change and a vertical move, with no increase in warning count.
See the installed 2027 SDK entries for Toposolid.GetSlabShapeEditor,
SlabShapeEditor.ModifySubElement and ElementTransformUtils.MoveElement.
The updater was active only in the experiment. Saved models cannot
refresh themselves. Sheet notes, spot labels and view framing were
outside this edit test. A production choice still needs a refresh
strategy for those items and for edits made without the add-in.

## Integrated title block and elevation display

The original mixed-material and paint studies above are historical.
The generated family uses the installed English-Imperial ANSI B template.
Its header, rules, fixed headings and color swatches are family elements.
Instance visibility parameters select one of one through eight swatches.
With at most 32 minor intervals and five per band, an unaligned range
can intersect at most eight bands. The sheet number, numeric labels and
leaders are project annotations. The plan and shaded view use three derived
Generic Model DirectShapes for the plan mesh, shaded landform and
the darker index curves. Exclude all three from takeoffs. They are hidden in the
other existing plan and 3D views. New views can show both surfaces.
The original editable toposolid retains the source provenance.
Near-vertical skirt triangles can have tiny positive projected area.
A normalized upward component over 0.00001 separates the surface from
that skirt for clipping and spot heights.

Additional references checked in the installed Revit 2027.4 SDK
(RevitAPI.xml and RevitAPIUI.xml) include
`Application.FamilyTemplatePath`, `NewFamilyDocument`, `Document.FamilyCreate`,
`ItemFactoryBase.NewDetailCurve`, `FilledRegion.Create` for a 2D family,
`FillPatternElement.GetFillPattern`, `FillPattern.IsSolidFill`,
`FilledRegionType.ForegroundPatternId/ForegroundPatternColor/BackgroundPatternId`,
`Document.FamilyManager`, `FamilyManager.CurrentType/NewType/AddParameter/Set`,
`AssociateElementParameterToFamilyParameter`, `GroupTypeId.Graphics`,
`SpecTypeId.Boolean.YesNo`, `IS_VISIBLE_PARAM`, `TEXT_BACKGROUND`, `LINE_COLOR`,
`Document.LoadFamily`, `Family.GetFamilySymbolIds`, `ViewSheet.Create`,
`FamilyInstance.Symbol`, `ElementType.FamilyName`, `Element.LookupParameter`,
`DirectShape.ApplicationId/ApplicationDataId`, `Element.UniqueId/OwnerViewId`,
`Document.GetElement(string)/Delete`, `Viewport.ViewId`, `Sketch.Profile`,
`PropertyLine.SketchId`, `XYZ.Normalize`, `UIControlledApplication.ActiveAddInId`,
`UpdaterRegistry.RegisterUpdater/AddTrigger/UnregisterUpdater`,
`UpdaterData.GetDocument/GetModifiedElementIds`, `ElementMulticlassFilter`
and `Element.GetChangeTypeGeometry`. The updater runs in the geometry
transaction. The display stores its source and generated annotation IDs.

Revit 2027.4 local verification used the installed signed updater and
six disposable drawings created by an isolated diagnostic command.
The command registered no updater of its own. Both views printed in
color and all six 1,360 by 880 PDF renders matched before and after
save/reopen. Each five-foot move changed both spot labels by five
feet at displayed precision. An interior point edit and separate
horizontal moves of the terrain and parcel committed in every model.
Four models had no warnings. Two retained two existing sketch warnings
each. The diagnostic exercised sheet composition and edits, not a
ribbon click, acquisition or an existing client project. The local
family and template are education-license outputs for noncommercial
review and remain outside the repository.

## Native sheet layout revision

The 3D inset fits the actual mesh projected onto the view axes. The
section box can extend beyond the printed landform in a rotated view.
Spot leaders prefer white space outside the terrain. Index labels start
near the center of the crossing segments and avoid spot labels and edges.
The graphic key, north arrow and header are title block linework and text.
The project supplies the CRS, point cap, source count, retained count and
creation warnings. The parcel perimeter sums the lengths of all sketch
rings in the selected foot definition. Earlier generated sheets keep
their original family and display objects when edited.

Additional API references verified in the installed Revit 2027.4
RevitAPI.xml include Categories.NewSubcategory, Category.LineColor,
SetLineWeight and GetGraphicsStyle, CurveElement.LineStyle,
FilledRegion.GetValidLineStyleIdsForFilledRegion and SetLineStyleId,
GraphicsStyleType.Projection, HorizontalTextAlignment.Right, Curve.Length,
Document.GetWarnings, View.RightDirection and UpDirection and XYZ.DotProduct.

The installed revision was checked on six disposable Revit 2027.4 models.
The original and reopened color sheet renders matched pixel for pixel at
1,360 by 880. The installed updater refreshed spot heights after five-foot
moves, and point edits and parcel moves committed. Two models kept two
existing off-axis warnings apiece. The full projected viewport bounds
include blank space beyond the 3D panel, so inspect the visible landform
in the export when evaluating the inset.

## Shaded landform, elevation badges and north arrow

The plan keeps its unshaded legend colors. A separate 3D display uses
the same clipped triangle coordinates, with neutral side materials and
a limited set of tones based on averaged incident face normals. These
tones compensate for highlights in Revit’s shaded view. They do not
smooth or resample the terrain. The camera turns elongated sites across
the panel and selects the other diagonal for steep western high ground.
The viewport centers the projected mesh using the actual Revit transform.

The title block carries the split north arrow. Grid north is identified
beside the projected CRS because the plan is oriented to the grid.
The SolidGround - Elevation badge generic annotation family supplies
two dark backplates. The updater repositions those instances and
regenerates the white spot notes and leaders. BuildTitleBlock generates
the badge companion from the English-Imperial Generic Annotation template.
The supplied project template embeds both families.

Installed 2027.4 RevitAPI.xml references for this revision include
View.GetViewDisplayModel, ViewDisplayModel.SmoothEdges, View.SetViewDisplayModel,
View3D.SetOrientation and SaveOrientation, ViewOrientation3D, XYZ.GetLength,
GetModelToProjectionTransforms, GetProjectionToSheetTransform,
Viewport.GetBoxCenter, Transform.OfPoint, Document.LoadFamily(string),
FamilySymbol.IsActive and Activate, ItemFactoryBase.NewFamilyInstance(XYZ,
FamilySymbol, View), FamilyInstance.Location and LocationPoint.Point.

Six installed-updater trials in Revit 2027.4 retained matching before
and reopened sheet renders. The high and low notes remained centered
on their badge instances after elevation and point edits. A separate
peak edit moved the high marker across a site. Compact drawings grew
by 0.38 to 1.97 MB relative to the previous six exports. Two models
kept two existing sketch warnings apiece.

## Vertical dividers and inset lighting

The installed Revit 2027 SDK (RevitAPI.xml, Autodesk.Revit.DB.View.SunlightIntensity,
View.DisplayStyle and OverrideGraphicSettings.SetProjectionLineWeight)
documents directional light from 0 through 100 and the projection weight
override. Revit scales model pens differently from annotation pens.
The property uses model weight 8 and the orange title block sample uses
annotation weight 7. Short vertical dividers separate related fields.
Source names pass through as supplied.

In a steep-site export, disabling directional light darkened the cliff.
Maximum light clipped the summit. FlatColors exposed the boundaries of
adjacent material meshes. The shaded view at intensity 55 keeps the
original mesh and adjusts only the display materials. Steep facets get
a lighter base tone to compensate for their darker presentation in Revit.
The inset is illustrative and cannot be used for solar analysis.

Six disposable Revit 2027.4 drawings produced pixel-identical sheet
renders before closing and after reopening. The terrain triangle exports
were byte-identical to those from the previous drawing revision. Terrain
moves, individual point edits and property moves succeeded. Two drawings
retained the same two sketch warnings each. The steep inset still shows
more face contrast than the graphic reference.

## Companion site analysis sheets

Verified against installed Revit 2027 RevitAPI.xml before implementation.
ViewDrafting.Create with ViewFamily.Drafting, View.Scale, FilledRegion.Create,
ViewSheet.Create, Document.LoadFamily, Viewport.Create and SetBoxCenter,
TextElement.Text, TextNote.Create and NewDetailCurve supply native drafting,
sheet placement and source review flags. RevitAPIUI.xml confirms both
TaskDialogCommandLinkId.CommandLink4 and TaskDialogResult.CommandLink4.

The completion dialog offers a local drawing set and a separate opt-in
action that sends the projected outline to FEMA. Both save Site.rvt,
the terrain PDF, numbered dimension and slope PDFs and Site.analysis.json.
The FEMA option adds a screening PDF. The new title block is built
beside the existing template on first use. Its fixed graphics are family
content. Drafting views hold editable regions and linework. Existing
terrain sheets and older saved models keep their own layout.

Older analysis sets carry only review-note IDs and retain their original
review behavior. New sets store the generated sheet, view, viewport and
content IDs with the terrain display. Changes apply inside the generated
Revit document. The source project, exported PDFs and original analysis
JSON remain independent files.

- Dimensions follow each original legal ring, including holes. Direction
  changes above 12 degrees split annotation runs. This is a drafting
  convention and does not identify legal corners. An endpoint-constrained
  circle minimizes squared radial residuals. Test vertices and the closest
  point of every chord against a 0.005 inch paper tolerance, require
  consistent direction and compare chord headings with midpoint tangents
  within one degree. At least four chords support an estimated arc label.
  Shorter bends retain their mapped length. Candidate radii, fit errors,
  original local-foot vertices and bearings are in the analysis export.
  Use the run key to distinguish C (estimated arc), R (mapped run) and
  S (straight). Source polygons supply no recorded arc definitions.
- Slopes use the weighted 3 by 3 Horn derivative on the original source
  grid, in consistent horizontal and vertical units. Any missing neighbor
  leaves that area unsupported. Clip horizontal cell footprints to the
  parcel. Bands break at 5, 10, 20 and 35 percent for display only.
  Arrows show local downhill direction. They do not predict drainage
  through culverts, across missing cells or outside the parcel.
- Map areas use the selected foot definition before display rounding.
  Revit display rings use a 0.01 ft lattice and are split where Revit
  rejects a point contact. Calculations and the model retain original
  coordinates. Analysis coordinates are relative to the terrain frame.

The Revit 2027 SDK also documents UpdaterRegistry.AddTrigger,
Element.GetChangeTypeAny, ElementMulticlassFilter, PropertyLine.SketchId
and Sketch.GetAllElements. A property move was missed by the geometry
trigger alone. Observe the parcel and its sketch, restricting the refresh
to changes belonging to the saved parcel.
### Revit 2027.4 evidence

A local noncommercial probe exercised drawing creation and the installed
updater on six disposable models. All 26 PDF sheets rendered identically
before save and after reopen. Terrain triangle exports matched the prior
drawing set byte for byte. The same two models retained two pre-existing
warnings each. Terrain and parcel edit checks flagged the source-derived
sheets for review. A separate parcel-only move confirmed the sketch trigger.

Every source segment was accounted for. The 26-segment example produced
five keys. Independent grade areas agreed within 0.001 square foot per
class and the mixed-zone overlay agreed within 0.01 square foot per zone.
Four final screenings returned zones, one returned no mapped coverage and
one remained unavailable on retry. Neither unknown result implies low risk.

### Model-linked dimensions and slope

The installed Revit 2027 SDK (RevitAPI.xml) documents View.Duplicate,
Sketch.Profile, Curve.Tessellate, Element.GetDependentElements,
Document.EditFamily, Family.FamilyCategory, AnnotationLabel,
IndependentTag.Create, LeaderEndCondition, SetLeaderEnd, TagHeadPosition,
GetTaggedLocalElementIds and TagText. The imperial project template supplies
a Mark label. The local family builder removes its original linework and
sets the property line segment tag category. Only the resulting key family
is loaded. The native plan shows the original PropertyLine. An inset fill
keeps the boundary visible. A single segment near the midpoint carries the
run Mark to avoid duplicate Mark warnings. Comments on the constituent
segments give the run key and total. An unavailable family or unmatched
segment falls back to a drawn key. A fitted curve never replaces a group
of actual property segments. Along boundary means the sum of those edges.

ViewSchedule.IsValidCategoryForSchedule, ViewSchedule.CreateSchedule,
ScheduleDefinition.GetSchedulableFields, AddField and IsItemized are
documented in the same SDK. The browser schedule exposes individual
segments. The formatted sheet summary uses generated notes for combined
lengths and estimated curve parameters. Preserve ring direction and
starting corner because Revit may reverse a sketch on a move.

The updater reads Toposolid.GetSlabShapeEditor, SlabShapeVertices and
SlabShapeVertex.Position. Shape comparison uses relative heights. On
recalculation the model supplies face gradients at sample centers at the
original pitch. Unsupported centers stay gray. This is a different basis
from the source grid's neighborhood average. The label identifies which
method produced the sheet. Existing generated content is replaced inside
a SubTransaction. A failed refresh rolls back that work and marks affected
pages. A parcel change marks the FEMA result as belonging to the prior
parcel. Request a new screening to send the revised boundary to FEMA.

Three disposable Revit 2027.4 models reopened with 13 native keys across
35 segments. The six dimension and grade sheets rendered identically
before save and after reopen. A uniform five-foot lift left all six
unchanged. Raising a point changed each grade map. Moving the property
kept the same keys with no new warnings. The browser schedule exposed
Mark, Distance, N/S, Bearing, E/W and Comments. The probe exercised the
installed updater and used the same drawing sources in an isolated build.
These tests did not cover editing a curve into the sketch or adding pages.

### Slope display boundaries

The source and edited grade maps keep their original samples, directions
and clipped areas. Only the polygons passed to the native filled regions
change. At a shared two-color turn, take half a cell along each arm and
join those points through a shared middle vertex. Balance the triangle
areas exchanged in each direction for that pair of colors within each
12 by 12 sample neighborhood. An unmatched
pair keeps its original corners. Parcel edges, missing support, clipped
short arms and junctions remain fixed. Count every ring visiting a vertex
before selecting corners, including clipped contacts with islands.

The drawn edge between samples is a graphic approximation. Read the
legend for measured areas. The existing 0.01 ft drawing lattice affects
the final region outlines. The local probe used FilledRegion.GetBoundaries
and Curve.GetEndPoint from the installed Revit 2027 SDK (RevitAPI.xml)
to compare native geometry to the source areas.

In three disposable models all 16,294 parcel sample centers retained their
grade class and the display polygons preserved each grade area within
0.00000001 sq ft before drawing precision. The largest absolute difference
between a reopened native fill total and the corresponding source area
was 0.91 sq ft. Reopened PDFs matched pre-save renders. A uniform lift
preserved the grade plan and a point edit changed it in each model.

### Slope refresh time

The display pass indexes ring segment envelopes once, including holes
and missing coverage. At a valid shared turn, both arms extend past the
quarter-cell box. Its open interior starts inside the convex band. If no
edge can enter the interior, the closed band covers the box. Whenever
an envelope could enter, the original full polygon coverage check still
decides. This changes neither the cuts nor the underlying slope samples.

The local Revit 2027.4 check raised each disposable terrain by 5 ft,
then timed a 1 ft lift of its first interior vertex through transaction
commit, including the installed updater. PDF export and area readback
were outside the timer. The installed Revit 2027 SDK (RevitAPI.xml)
documents SlabShapeEditor.ModifySubElement, Transaction.Commit,
FilledRegion.Create, FilledRegion.GetBoundaries and Curve.GetEndPoint.

In individual local runs the same first-interior-point operation on
SG-001 took 29.70 s before and 23.80 s after. SG-001 and SG-005 matched
the archived native areas and slope and dimension sheet renders.
One SG-002 run differed from its archive by up to 10.82 sq ft per band.
That run did not record which vertex Revit enumerated first, so the
cause of the cross-run difference is unresolved. A separate SG-002
check applied both algorithms to the same edited surface in one session.
All polygons matched coordinate for coordinate, all six native areas
matched exactly and the slope sheet renders were pixel-identical.
These are local observations, not a guaranteed refresh time.

### Incremental slope drawings

Each terrain change still samples the edited Revit surface and computes
the full slope map, including the shared, area-balanced display edges.
The drawing pass restricts reuse to the previous slope page's
tracked analysis fills. It reads their actual boundaries and matches
the fill type and sorted undirected line segments of each requested
batch, including holes. Coordinates round to nine decimal feet for
matching only. The existing 0.01 ft drawing lattice is unchanged.
Each match retains its native ID once. New and changed batches use
the existing creation and split rules. Obsolete fills are removed
before the arrows and outline are drawn. The page still updates in
the existing subtransaction. The optional FromEditedSurface flag
defaults to false for older files. The first transition from the source
grid to the Revit surface does a full redraw. When both retained and new fills
are present, the updater sends entire bands behind the annotations in
reverse palette order after regeneration.

SDK reference: installed Revit 2027 RevitAPI.xml entries for
FilledRegion.GetBoundaries, Curve.GetEndPoint, Element.GetTypeId,
Element.UniqueId, Document.Delete(ICollection<ElementId>) and
DetailElementOrderUtils.SendToBack(Document, View, ICollection<ElementId>).

On three disposable Revit 2027.4 models, a 5 ft uniform lift followed
by 1 ft and 2 ft point edits used matching logged vertex coordinates
for both builds. Second edit times through commit changed from 21.93
to 16.80 s, 13.68 to 1.93 s and 9.60 to 5.50 s respectively. The middle
case edited the same vertex twice and left every fill unchanged. These
are single workstation runs. First edits still took 8.49 to 22.59 s.

All six sorted sets of typed boundary segments matched to eight decimal
feet, with absolute band area differences below 0.00000001 sq ft.
Four exported slope renders matched exactly. PDF drawing order still
varied on the two partial redraws. Of 1,196,800 pixels, 6,899 and
4,298 differed respectively, all at color transitions in the reference
render. No pixel within a uniform 3 by 3 neighborhood changed.

### Geographic slope updates

A parcel-wide transfer ratio previously let a new corner move distant
edges. Each pair of colors now balances within a fixed 12 by 12 block
of sample pitches anchored at the local coordinate origin. The size
keeps the calculation local while allowing opposite turns to pair.
Corners with no local counterpart stay square. The classifier, cell
spacing, source areas and downhill directions are unchanged.

For drawing, group whole polygons using the lower left of each envelope
on that same grid. This keeps a new island from shifting subsequent
batches across the parcel. Never cut a polygon at a block boundary.
A large connected polygon can still span multiple blocks. Group rings
without shared vertices, keeping the existing 48 polygon limit and the
existing Revit split fallback. Other analysis pages keep their prior
grouping. The installed Revit 2027 SDK RevitAPI.xml documents the
FilledRegion.Create(Document, ElementId, ElementId, IList<CurveLoop>)
loop requirements. The native matching and ordering APIs are unchanged.

On the three disposable Revit 2027.4 models above, second edits at the
same recorded vertices took 3.66, 1.59 and 1.41 s. First edits still took
21.68, 11.66 and 7.73 s. Grouping alone took 14.88 s on the first model's
second edit. These single-run observations include transaction commit.

Independent redraws after the second edits matched every typed native
boundary segment to eight decimal feet. All 16,311 in-parcel sample
centers retained their classes. Before drawing precision the maximum
absolute band area change was below 0.000000001 sq ft. After drawing,
the maximum discrepancy from measured areas fell from 1.35 to 1.33 sq ft.
PDF render comparisons against the new full redraw differed at 929,
0 and 143 pixels out of 1,196,800 respectively, all at color transitions.
The new local cuts intentionally differ from the former parcel-wide cuts.

### First edit after the source grid

A first shape edit switches from slope samples on the original grid
to samples on the Revit top faces. Across three saved models none of
the new 651, 394 and 288 native region batches matched an original
batch by fill type and complete edge set. Reusing by proximity would
leave incorrect grades. These edits still require a full drawing.

For a slope polygon whose hole touches another ring at a vertex,
apply the existing horizontal split before allocating native lines.
Subtract one closing point per ring when counting distinct vertices.
The same split function handles Revit rejections, and an unsplittable
polygon still goes through native validation. The precision grid,
smoothing, classification and subsequent matching rules are unchanged.

The installed Revit 2027 SDK RevitAPI.xml describes the nonintersecting
loop requirement for FilledRegion.Create(Document, ElementId, ElementId,
IList<CurveLoop>), CurveLoop.Append, Line.CreateBound, and the readback
methods FilledRegion.GetBoundaries and Curve.GetEndPoint. An isolated
experiment with NurbSpline.CreateCurve(Int32, IList<Double>, IList<XYZ>)
failed the drawing comparison. Revit rejected interior knots for the
linear chain. Cubic chains changed the returned segment sets and PDF
interiors. Neither representation is used in the add-in.

The local Revit 2027.4 measurements used three independent opens per
build and site. Each applied a uniform 5 ft lift and then raised the
same recorded vertex by 1 ft, timing through commit. In the first
repeat on each site a separate instrumented redraw checked sample
classes and areas outside the timer. The probe also saved, reopened,
read the native geometry again and ran a second 2 ft edit. Model
creation was timed separately with the same inputs and template.

First-edit seconds, previous to candidate (median, worst):

| Model | Previous runs | Candidate runs | Previous median, worst | Candidate median, worst |
| --- | --- | --- | --- | --- |
| SG-001 | 22.260, 21.857, 21.267 | 21.076, 20.481, 19.942 | 21.857, 22.260 | 20.481, 21.076 |
| SG-002 | 11.807, 11.931, 12.330 | 11.607, 12.005, 11.441 | 11.931, 12.330 | 11.607, 12.005 |
| SG-005 | 7.650, 8.226, 8.248 | 7.469, 7.353, 7.497 | 8.226, 8.248 | 7.469, 7.497 |

Only three of nine candidate edits finished under ten seconds. On the
separate SG-001 redraw, preparation through surface sampling took 0.78 s,
cleanup through deletion 1.72 s, smoothing and setup 0.06 s, band drawing
11.78 s and remaining graphics through regeneration 0.78 s. These timings
exclude the outer terrain transaction and are not additive to the edit
times. Single checks of creation, reopen and the next edit were all
slightly faster. The runs are local observations, not performance guarantees.

The nine candidate first edits matched reference native band areas and
all typed boundary segments at eight decimal feet. No sample class
changed at the 16,311 locations checked. All twelve rendered comparisons
(first edit, full redraw, reopen and next edit for each site) matched
pixel for pixel. SG-005 retained the same two warnings in both builds.
