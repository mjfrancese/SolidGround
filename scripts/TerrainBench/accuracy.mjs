export function residualSummary(values) {
  const measured = values.filter(Number.isFinite);
  if (!measured.length) return {bias:null, p95:null};
  const sorted = measured.map(Math.abs).sort((a,b)=>a-b);
  return {bias:measured.reduce((a,b)=>a+b,0)/measured.length,
    p95:sorted[Math.ceil(.95*sorted.length)-1]};
}

// Read the published UTM position directly instead of reprojecting the map marker.
// NOAA's NETWORK row is horizontal 95% confidence in centimeters, not height error.
export function publishedMark(mark,tract,sheet){
  if(!sheet||sheet.pid!==mark.pid)return mark;
  const utm=sheet.text.match(/;UTM\s+(\d+)\s+-\s*([\d,.]+)\s+([\d,.]+)/);
  const height=sheet.text.match(/NAVD 88 ORTHO HEIGHT\s*-\s*(-?[\d.]+)/);
  const network=sheet.text.match(/FGDC \(95% conf, cm\)[^]*?NETWORK\s+([\d.]+)/);
  if(!utm||26900+Number(utm[1])!==tract.epsg||!height||
     Number(height[1])!==mark.orthometricHeightMeters)return {...mark,conflict:true};
  return {...mark,x:Number(utm[3].replaceAll(',','')),y:Number(utm[2].replaceAll(',','')),
    published:true,horizontal95Cm:network?Number(network[1]):null};
}

export function reviewMark(mark, tract, input, grade) {
  const reasons=[];
  if(mark.conflict)reasons.push('Published control data could not be reconciled');
  if (tract.epsg!==input.epsg || mark.horizontalDatum!=='NAD 83' ||
      (input.source.keys?.ProjectedCSTypeGeoKey!=null && input.source.keys.ProjectedCSTypeGeoKey!==input.epsg))
    reasons.push('Horizontal reference mismatch');
  if (mark.verticalDatum!=='NAVD 88') reasons.push('Vertical reference mismatch');
  if (mark.lastCondition!=='GOOD') reasons.push('Mark condition unconfirmed');
  if (!Number.isFinite(grade?.offsetMeters)) reasons.push('No measured ground offset');
  if (!['flush','raised','recessed'].includes(grade?.status)) reasons.push('Ground relation uncertain');
  return {datum:mark.verticalDatum, horizontal:mark.horizontalDatum, position:mark.positionSource,
    recovery:mark.lastRecovery, condition:mark.lastCondition, reasons,
    published:!!mark.published,
    positionPrecision:Number.isFinite(mark.horizontal95Cm)?
      'Horizontal network accuracy at 95% confidence: '+(mark.horizontal95Cm/2.54).toFixed(2)+' in. Vertical accuracy is separate.':'Position precision unavailable'};
}
