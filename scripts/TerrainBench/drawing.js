// Grid coordinates are meters from the northwest corner, with north at the top.
// The renderer consumes observed Revit heights. It never edits model geometry.
// Field-study drawings use SolidGround's default U.S. survey foot.
const surveyFoot = 1200 / 3937;
const feet = meters => meters == null ? null : meters / surveyFoot;
const squareFeet = area => area == null ? null : area / (surveyFoot * surveyFoot);
const inches = meters => meters == null ? null : meters / .0254;
function terrainDrawing(row, grid, raster) {
  const {w,h,outline,holes,code,state}=row;
  if(!grid.native || !row.native?.measured) return null;
  const sourceHeights=grid.native.map((v,i)=>v==null||grid.source[i]==null?null:grid.source[i]+v);
  const heights=sourceHeights.map(feet);
  let low=-1,high=-1;
  heights.forEach((z,i)=>{
    if(z==null)return;
    if(low<0||z<heights[low])low=i;
    if(high<0||z>heights[high])high=i;
  });
  if(low<0)return null;
  const min=heights[low],max=heights[high],relief=max-min;
  const nice=value=>{
    const base=10**Math.floor(Math.log10(value));
    return [1,2,2.5,5,10].find(n=>base*n>=value)*base;
  };
  const interval=nice(Math.max(.25,relief/30));
  const scale=Math.min(610/w,520/h),left=363-scale*w/2,top=380-scale*h/2;
  const X=x=>left+x*scale,Y=y=>top+y*scale;
  const f=x=>Number(x.toFixed(2)),xy=([x,y])=>f(X(x))+','+f(Y(y));
  const path=[outline,...holes].map(ring=>'M'+ring.map(xy).join('L')+'Z').join('');
  const lines=new Map();
  // March only fully measured squares. Split ambiguous saddles around the bilinear center.
  for(let y=0;y<h-1;y++)for(let x=0;x<w-1;x++){
    const i=y*w+x,z=[heights[i],heights[i+1],heights[i+1+w],heights[i+w]];
    if(z.includes(null))continue;
    const corners=[[x+.5,y+.5],[x+1.5,y+.5],[x+1.5,y+1.5],[x+.5,y+1.5]];
    for(let k=Math.floor(Math.min(...z)/interval)+1;k*interval<=Math.max(...z);k++){
      const level=k*interval,cuts=[];
      for(let j=0;j<4;j++){
        const n=(j+1)%4;
        if((z[j]<level)===(z[n]<level))continue;
        const t=(level-z[j])/(z[n]-z[j]);
        cuts.push(corners[j].map((p,a)=>p+t*(corners[n][a]-p)));
      }
      if(cuts.length===4&&((z[0]<level)!==(z.reduce((a,b)=>a+b)/4<level)))cuts.unshift(cuts.pop());
      for(let j=0;j<cuts.length;j+=2){
        if(xy(cuts[j])===xy(cuts[j+1]))continue;
        if(!lines.has(k))lines.set(k,[]);
        lines.get(k).push([cuts[j],cuts[j+1]]);
      }
    }
  }
  const ink='#143f40',rust='#af421e',muted='#48635e',paper='#fffefa';
  const esc=s=>String(s).replaceAll('&','&amp;').replaceAll('<','&lt;').replaceAll('>','&gt;');
  const text=(x,y,value,size=16,weight=500,color=ink,extra='')=>
    `<text x="${f(x)}" y="${f(y)}" font-size="${size}" font-weight="${weight}" fill="${color}" ${extra}>${esc(value)}</text>`;
  const small=(x,y,str)=>text(x,y,str,13,700,muted,'letter-spacing="1.5"');
  const rule=(d,color='#b7c7c1',width=1)=>`<path d="${d}" stroke="${color}" stroke-width="${width}" fill="none"/>`;
  const bar=nice(feet(80/scale)),size=bar*surveyFoot*scale;
  let svg=`<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 1000 780" width="1000" height="780" font-family="Arial,sans-serif">
  <title>Terrain review / ${esc(code)} / ${esc(state)}</title>
  <defs><clipPath id="tract"><path d="${path}" clip-rule="evenodd"/></clipPath>
  <pattern id="gap" width="6" height="6" patternUnits="userSpaceOnUse"><path d="M0 6L6 0" stroke="#ab6543" stroke-width="1.4"/></pattern>
  <linearGradient id="relief"><stop stop-color="#a2c8c3"/><stop offset=".5" stop-color="#dee6c8"/><stop offset="1" stop-color="#f5d39a"/></linearGradient>
  </defs><rect width="1000" height="780" fill="${paper}"/><rect x="12" y="12" width="976" height="756" fill="none" stroke="${ink}" stroke-width="2"/>
  <rect x="13" y="13" width="974" height="66" fill="${ink}"/>`;
  svg+=text(34,55,'Existing terrain',31,700,paper)+text(311,54,'SITE FORM   /   '+state,15,600,'#c5e0d6','letter-spacing="1.3"');
  svg+=text(964,55,'SG  /  '+code,23,700,paper,'text-anchor="end"');
  svg+=rule('M716 79V725M12 725H988',ink,1.5);
  svg+=`<g clip-path="url(#tract)"><rect x="12" y="79" width="704" height="646" fill="url(#gap)"/>
    <image href="${raster(sourceHeights,w,h,sourceHeights[low],sourceHeights[high])}" x="${left}" y="${top}" width="${w*scale}" height="${h*scale}" preserveAspectRatio="none" style="image-rendering:pixelated"/>`;
  const labels=[],occupied=[];
  const spots=high===low?[low]:[high,low];
  for(const i of spots){
    const x=X(i%w+.5),y=Y(Math.floor(i/w)+.5);
    // Row-major order puts one leader above and the other below, including same-row ties.
    const dx=x>365?-1:1,dy=i===Math.min(...spots)?-1:1;
    const tx=x+dx*64,ty=y+dy*23;
    occupied.push([tx,ty,66,24],[x,y,17,17]);
    labels.push(rule(`M${x} ${y}l${dx*17} ${dy*23}H${tx}`,ink,1.5)+
      `<circle cx="${x}" cy="${y}" r="5" fill="${ink}" stroke="white" stroke-width="2"/>
      <rect x="${tx-49}" y="${ty-12}" width="98" height="24" rx="3" fill="${ink}"/>`+
      text(tx,ty+5,(spots.length===1?'Z':i===low?'LO':'HI')+' '+heights[i].toFixed(2),14,700,paper,'text-anchor="middle"'));
  }
  for(const [k,segments] of lines){
    const major=k%5===0;
    svg+=rule(segments.map(([a,b])=>'M'+xy(a)+'L'+xy(b)).join(''),major?'#3c6153':'#697e65',major?1.9:.85);
    if(!major||segments.length<6)continue;
    // Put a single horizontal index label on a clear stretch, away from the parcel line.
    for(const [p] of segments.slice(Math.floor(segments.length/4))){
      const x=X(p[0]),y=Y(p[1]);
      if(occupied.some(([a,b,u,v])=>Math.abs(x-a)<u+38&&Math.abs(y-b)<v+14))continue;
      const nearEdge=[outline,...holes].some(r=>r.slice(1).some(([a,b],i)=>{
        const [c,d]=r[i],dx=a-c,dy=b-d;
        const t=Math.max(0,Math.min(1,((p[0]-c)*dx+(p[1]-d)*dy)/(dx*dx+dy*dy||1)));
        return Math.hypot(p[0]-c-t*dx,p[1]-d-t*dy)*scale<34;
      }));
      if(nearEdge)continue;
      occupied.push([x,y,42,18]);
      labels.push(text(x,y+5,f(k*interval),14,700,ink,'text-anchor="middle" stroke="#fffef6" stroke-width="5" stroke-linejoin="round" paint-order="stroke"'));
      break;
    }
  }
  svg+='</g>'+rule(path,paper,5)+rule(path,rust,2.8)+labels.join('');
  // The north arrow and scale are outside the parcel's drawing rectangle.
  svg+=text(690,105,'N',16,700,ink,'text-anchor="middle"')+`<path d="M690 111L678 151L690 143L702 151Z" fill="${ink}"/><path d="M690 119V140L698 146Z" fill="white"/>`;
  svg+=text(690,165,'GRID',10,700,ink,'text-anchor="middle"');
  svg+=rule(`M39 688v9h${size}v-9M${39+size/2} 697v-7`,ink,2)+text(39,714,'0',13)+text(39+size,714,f(bar)+' ft',13,600,ink,'text-anchor="middle"');
  svg+=text(687,704,'NAD83   /   EPSG '+row.epsg,14,600,muted,'text-anchor="end"');
  svg+=small(738,114,'TRACT AREA')+text(738,148,Math.round(squareFeet(row.area)).toLocaleString('en-US')+' sq ft',24,700);
  svg+=text(738,174,f(feet(row.perimeter))+' ft total perimeter',15,500,muted);
  svg+=rule('M738 195H966M738 366H966M738 535H966');
  svg+=small(738,224,'NAVD88  /  U.S. SURVEY FT')+text(738,259,relief.toFixed(2)+' ft relief',24,700);
  svg+='<rect x="738" y="277" width="224" height="12" fill="url(#relief)"/>';
  svg+=text(738,310,min.toFixed(2)+' ft',15)+text(962,310,max.toFixed(2)+' ft',15,500,ink,'text-anchor="end"');
  svg+=text(738,343,f(interval)+' ft contour interval',16,600);
  svg+=small(738,395,'PLAN KEY');
  for(const [i,[name,color,width]] of [['NPS tract boundary',rust,3],['Index / '+f(5*interval)+' ft','#3c6153',2],['Intermediate contour','#697e65',1]].entries()){
    svg+=rule('M739 '+(423+28*i)+'h34',color,width)+text(784,428+28*i,name,15);
  }
  svg+='<rect x="739" y="499" width="34" height="14" fill="url(#gap)"/>'+text(784,512,'No sampled height',15);
  svg+=small(738,565,'REVIT  /  '+row.cap.toLocaleString('en-US')+' CAP')+text(738,595,row.points.toLocaleString('en-US')+' retained points',17,600);
  svg+=text(738,621,(inches(row.native.max)).toFixed(2)+' in max vs. grid',16);
  svg+=text(738,647,row.missing+' missing  /  '+row.native.gaps+' uncovered',15)+text(738,672,holes.length+' exclusions  /  '+row.warnings.length+' warnings',15);
  const flag=row.edgeCount>=row.points&&row.edgeCount<row.valid?'Edge samples only':row.lowPs>1?'Coarser source detail':row.native.unsupported?'Outside grid support':row.missing?'Missing source data':'Use graphic scale';
  svg+=text(738,701,flag,16,700,flag==='Use graphic scale'?muted:rust);
  svg+=text(34,752,'USGS 3DEP  /  NPS Land Resources Division  /  Revit heights sampled at 3.28 ft',15,500,muted);
  svg+=text(966,752,'SITE REVIEW ONLY  /  NOT A SURVEY',14,700,rust,'text-anchor="end"');
  return svg+'</svg>';
}

function terrainTint(heights,w,h,min,max){
  const canvas=document.createElement('canvas');
  canvas.width=w;canvas.height=h;
  const ctx=canvas.getContext('2d'),pixels=ctx.createImageData(w,h);
  const colors=[[162,200,195],[222,230,200],[245,211,154]];
  for(const [i,z] of heights.entries()){
    if(z==null)continue;
    const t=max===min?1:2*(z-min)/(max-min),a=t<1?0:1;
    for(let c=0;c<3;c++)pixels.data[4*i+c]=colors[a][c]+(t-a)*(colors[a+1][c]-colors[a][c]);
    pixels.data[4*i+3]=255;
  }
  ctx.putImageData(pixels,0,0);
  return canvas.toDataURL('image/png');
}
