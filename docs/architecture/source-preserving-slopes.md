# Source-preserving slope updates and field evidence

## What the sheet represents

New site sheets use a nine-cell slope on the original grid. For a vertical edit, the input at each supported center is the source height plus the change in height of the Revit surface since creation. This is an estimate of edited site form. It is different from instantaneous triangle slope and cannot validate the terrain against current ground.

The drawing state keeps the original source, the sampled initial mesh, the last evaluated heights and a gradient cache. The grid stores source heights in horizontal grid units. Factor converts those units to the selected drawing feet. Mesh heights are in those feet relative to the level plus height offset. A uniform datum shift does not affect grade. Row order is explicit. Every update uses the original reference, avoiding accumulation. Mesh differences at or below 1e-9 drawing feet are roundoff. A missing source neighbor stays missing. A neighbor outside the initial mesh can contribute its source elevation at a clipped edge. Lost mesh support invalidates a previously supported sample.

Recompute the nine-cell neighborhoods touching changed samples. Rebuild polygon runs and compare native geometry and type before reusing fills. The full mesh is still sampled. The cost includes grid storage in the model. Old files have no grid and retain their previous calculation. A changed horizontal vertex layout switches that drawing to the existing full Revit face calculation, labeled on the sheet. This includes horizontal moves and changes in vertex membership. The original grid cannot be realigned by assuming the new coordinates have the same source. A parcel-only move reclips the available analysis and redraws dimensions.

## API evidence

The installed Autodesk Revit 2027 SDK RevitAPI.xml entries for Toposolid.GetSlabShapeEditor, SlabShapeEditor.SlabShapeVertices, SlabShapeVertex.Position, Face.Triangulate, Element.LevelId, Level.ProjectElevation and BuiltInParameter.TOPOSOLID_HEIGHTABOVELEVEL_PARAM were checked against the local installation. The test cases also used SlabShapeEditor.ModifySubElement, ElementTransformUtils.MoveElement, Level.Elevation and TransactionGroup.RollBack. Matching a single editor vertex by floating-point mesh coordinates is an observed precision improvement. Autodesk does not guarantee this correspondence. Ambiguous matches retain the tessellated vertex.

## Verification scope

The local Revit 2027.4 comparison uses disposable site files. Three opens per site per build use the same input and edited vertex. Timings include transaction commit and exclude PDF export. Separate cases cover lift, one vertex, multiple vertices, horizontal terrain move, parcel move and level change. Compare sorted typed region boundaries including arrowheads to a fresh drawing and after save/reopen. Test reversal by rolling back the transaction group. A separate offline comparison recomputes the entire gradient cache. Input elevation differences and original face positions are also checked by barycentric interpolation and paired differences outside the updater.

The field dashboard rebuilds from local evidence with
`node scripts/TerrainBench/field.mjs`. It checks the bindings of saved Revit height arrays to their source, profile and point set. Native statistics use measured centers only. Bias is signed model minus source. P95 is nearest rank on absolute differences. Preserve coverage counts and mark extra model centers on the map. A valid raster value outside the selected clip is still excluded.

NOAA mark descriptions are historical screening evidence. Compare only records with a documented offset and compatible references and condition. Uncertain offsets remain unscored. A reported position without a confirmed precision unit cannot support a field accuracy claim. Display source and selected-budget model differences separately. The field collection consists of public tracts and is not a representative sample of residential lots. It covers 49 states and the District of Columbia. Alaska lacks a verified matching input in the local study. No grade or model residual establishes survey accuracy.
