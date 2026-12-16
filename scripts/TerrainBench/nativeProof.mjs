// .NET F2 rounds an exact midpoint to the even hundredth. The only binary
// fractions exactly halfway between hundredths are odd multiples of 1/8.
export function spotText(value){
 if(Number.isInteger(value*8)&&!Number.isInteger(value*4)){
   const lower=Math.floor(value*100);
   return ((lower%2===0?lower:lower+1)/100).toFixed(2);
 }
 return value.toFixed(2);
}

// Compare the independently measured drawing with the earlier Revit surface run.
// Distances in the terrain comparison are meters. Paper dimensions are inches.
export function sheetIssues({code, audit, print, bar, reference, area, elevations, missing=0}) {
 const issues=[];
 const {Width, Height, IsoWidth, IsoHeight, ScaleError, Scale, before, after, measured}=audit;
 if(!print.passed)issues.push('PDF page or content');
 if(Width>10.9||Height>8.85||IsoWidth>5.1||IsoHeight>3.9||ScaleError>1e-7)
   issues.push('Viewport or model scale');
 if(before[0]!==after[0]||after[1]-before[1]!==3)issues.push('Family or type count');
 if(Math.abs(audit.area-area)>.0001)issues.push('Property area');
 if(measured.Measured!==reference.measured||measured.Gaps!==reference.gaps||
    measured.OutsideSupport!==reference.unsupported)issues.push('Surface coverage');
 if(Math.abs(Math.abs(measured.Worst.SignedResidual)-reference.max)>.00001||
    Math.abs(measured.RmsMeters-reference.rms)>.00001)issues.push('Surface residuals');
 const text=print.pages[0]?.text||'';
 if((missing>0)!==text.includes('PARTIAL COVERAGE'))issues.push('Missing-data notice');
 // Older proof sets have no display-unit tag. Keep verifying their original labels.
 const imperial=audit.unit==='us-ft'||audit.unit==='ft';
 const factor=audit.unit==='us-ft' ? 1200/3937 : imperial ? .3048 : 1;
 const suffix=imperial?' ft':' m';
 const hi=spotText(Math.max(...elevations)/factor),lo=spotText(Math.min(...elevations)/factor);
 const expected=['SG-'+code,imperial?'PLAN SCALE 1 in = '+Scale/12+' ft /':'PLAN SCALE 1 : '+Scale+' /','HI '+hi,
   'Retained range '+lo+' to '+hi+suffix,'NAVD88','Site form only',
   'Terrain points '+elevations.length.toLocaleString('en-US')+' retained',
   'Contour step '+audit.Interval+suffix+' / index '+(5*audit.Interval)+suffix];
 if(imperial)expected.push('Mapped area '+(area/(factor*factor)).toLocaleString('en-US',{minimumFractionDigits:1,maximumFractionDigits:1})+' sq ft',
   'Contours in '+(audit.unit==='us-ft'?'U.S. survey ft':'international ft'));
 if(hi!==lo)expected.push('LO '+lo);
 if(audit.vertices!==elevations.length||expected.some(label=>!text.includes(label)))
   issues.push('Sheet labels or spot heights');
 const meters=Number((imperial?/N GRID 0 ([\d.]+) ft/:/N GRID 0 ([\d.]+) m/).exec(text)?.[1])*factor;
 const barError=Math.abs(bar.pixels-meters/.0254/Scale*print.render.pixelsPerInch);
 // Allow a rasterized pixel at each end of the line.
 if(!(barError<=2))issues.push('Printed scale bar');
 return {issues,barError};
}
