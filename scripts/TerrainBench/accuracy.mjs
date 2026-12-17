export function residualSummary(values) {
  const measured = values.filter(Number.isFinite);
  if (!measured.length) return {bias:null, p95:null};
  const sorted = measured.map(Math.abs).sort((a,b)=>a-b);
  return {bias:measured.reduce((a,b)=>a+b,0)/measured.length,
    p95:sorted[Math.ceil(.95*sorted.length)-1]};
}

// Historic descriptions support screening only. Position accuracy is retained as
// recorded because the mark files do not specify a unit for that field.
export function reviewMark(mark, tract, input, grade) {
  const reasons=[];
  if (tract.epsg!==input.epsg || mark.horizontalDatum!=='NAD 83' ||
      (input.source.keys?.ProjectedCSTypeGeoKey!=null && input.source.keys.ProjectedCSTypeGeoKey!==input.epsg))
    reasons.push('Horizontal reference mismatch');
  if (mark.verticalDatum!=='NAVD 88') reasons.push('Vertical reference mismatch');
  if (mark.lastCondition!=='GOOD') reasons.push('Mark condition unconfirmed');
  if (!Number.isFinite(grade?.offsetMeters)) reasons.push('No measured ground offset');
  if (!['flush','raised','recessed'].includes(grade?.status)) reasons.push('Ground relation uncertain');
  return {datum:mark.verticalDatum, horizontal:mark.horizontalDatum, position:mark.positionSource,
    recovery:mark.lastRecovery, condition:mark.lastCondition, reasons,
    positionPrecision:String(mark.horizontalAccuracy??'').trim()?'Reported precision has no confirmed unit':'Position precision unavailable'};
}
