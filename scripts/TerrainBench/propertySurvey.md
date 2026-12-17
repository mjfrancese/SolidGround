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
