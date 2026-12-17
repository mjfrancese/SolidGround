// Survey, DEM and exported native coordinates use meters. The local patch is
// six cells wide, with its southwest corner at (0,0) and row zero at the north.
export function elevationAt(faces,x,y){
  let top=null;
  for(const [[ax,ay,az],[bx,by,bz],[cx,cy,cz]] of faces){
    const det=(bx-ax)*(cy-ay)-(by-ay)*(cx-ax);
    if(!det)continue;
    const u=((x-ax)*(cy-ay)-(y-ay)*(cx-ax))/det;
    const v=((bx-ax)*(y-ay)-(by-ay)*(x-ax))/det;
    if(Math.min(u,v,1-u-v)<-1e-10)continue;
    const z=az+(bz-az)*u+(cz-az)*v;
    if(top==null||z>top)top=z;
  }
  return top;
}

export function compareCheckpoint(p,mesh){
  if(!mesh||mesh.n!==p.n||mesh.id!==p.id)throw Error('Mismatched checkpoint and native surface');
  if(!Number.isFinite(p.z)||!Number.isFinite(p.u)||!Number.isFinite(p.t)||
     p.u<0||p.u>1||p.t<0||p.t>1||p.data.length!==36||!p.data.every(Number.isFinite))
    throw Error('Incomplete survey or DEM window');
  const {u,t,data}=p;
  const source=(1-t)*((1-u)*data[14]+u*data[15])+t*((1-u)*data[20]+u*data[21]);
  const native=elevationAt(mesh.faces,2.5+u,3.5-t);
  if(native==null)throw Error('Survey location outside native surface');
  let centerError=0;
  for(let i=0;i<36;i++){
    const value=elevationAt(mesh.faces,.5+i%6,5.5-Math.floor(i/6));
    if(value==null)throw Error('Missing native center');
    centerError=Math.max(centerError,Math.abs(value-data[i]));
  }
  return {source:source-p.z,native:native-p.z,added:native-source,centerError};
}

export function groundStats(values){
  if(!values.length)return null;
  if(!values.every(Number.isFinite))throw Error('Missing measurement');
  const mean=a=>a.reduce((s,x)=>s+x,0)/a.length;
  const abs=values.map(Math.abs).sort((a,b)=>a-b);
  return {count:values.length,bias:mean(values),rms:Math.sqrt(mean(values.map(v=>v*v))),
    median:(abs[Math.floor((abs.length-1)/2)]+abs[Math.floor(abs.length/2)])/2,
    p95:abs[Math.ceil(.95*abs.length)-1],worst:abs.at(-1)};
}
