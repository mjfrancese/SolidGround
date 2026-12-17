import {groundStats} from './ground.mjs';

// Keep field evidence separate from mesh agreement. Only compare projected
// distances within the same NAD83 UTM zone as the checkpoint capture.
export function projectEvidence(input,points){
 const project=input.source.url?.match(/\/Projects\/([^/]+)\//)?.[1];
 const group=points.filter(p=>project && p.project===project);
 if(!group.length)return null;
 const local=group.filter(p=>p.epsg===input.epsg);
 const distances=local.map(p=>Math.hypot(p.x-input.x-input.w/2,p.y-input.y-input.h/2));
 const inside=local.filter(p=>p.x>=input.x&&p.x<input.x+input.w&&p.y>=input.y&&p.y<input.y+input.h);
 const stats=cover=>groundStats(group.filter(p=>p.cover===cover).map(p=>p.source));
 return {project,nearest:local.length?Math.min(...distances):null,inWindow:inside.length,
   open:stats('NVA'),vegetated:stats('VVA')};
}

// A review stop means inspecting the measured centers within ten feet.
// Only propose centers with a visible discrepancy at the report's precision.
// Score the union so overlapping circles never earn duplicate credit.
export function reviewStops(values,w){
 const h=values.length/w,weights=values.map(v=>Math.abs(v)>=.0000254?v*v:0);
 const candidates=[],offsets=[];
 let total=0;
 weights.forEach((v,i)=>{if(v){total+=v;candidates.push(i)}});
 if(!total)return null;
 for(let y=-3;y<=3;y++)for(let x=-3;x<=3;x++)if(x*x+y*y<=9)offsets.push([x,y]);
 function visit(i,fn){
   const col=i%w,row=Math.floor(i/w);
   for(const [x,y] of offsets)if(col+x>=0&&col+x<w&&row+y>=0&&row+y<h)fn(i+x+y*w);
 }
 const gain=new Float64Array(values.length),hits=new Uint8Array(values.length);
 for(const i of candidates)visit(i,j=>{gain[j]+=weights[i]});
 let covered=0;
 function change(i,d){
   visit(i,j=>{
     if(!weights[j])return;
     hits[j]+=d;
     if(hits[j]===(d>0?1:0)){
       covered+=d*weights[j];
       visit(j,k=>{gain[k]-=d*weights[j]});
     }
   });
 }
 const top=[];
 for(const i of candidates){
   let k=0;
   while(k<top.length&&weights[top[k]]>=weights[i])k++;
   if(k<3){top.splice(k,0,i);top.length=Math.min(top.length,3)}
 }
 const stages=[];
 for(const [k,i] of top.entries()){change(i,1);if(!k)stages.push(covered/total)}
 stages.push(covered/total);
 for(const i of top)change(i,-1);
 const stops=[],epsilon=total*1e-12;
 function best(){
   let winner=candidates[0];
   for(const i of candidates)if(gain[i]>gain[winner]+epsilon)winner=i;
   return winner;
 }
 while(stops.length<3){
   const i=best();
   if(gain[i]<=epsilon)break;
   change(i,1);stops.push(i);
 }
 stages.push(covered/total);
 let improved;
 do{
   improved=false;
   for(const [k,old] of stops.entries()){
     change(old,-1);
     const next=best();
     if(gain[next]>gain[old]+epsilon){stops[k]=next;improved=true}
     change(stops[k],1);
   }
   stages.push(improved?covered/total:stages.at(-1));
 }while(improved);
 return {stages:stages.map(v=>Math.min(1,v)),stops:stops.map(i=>{
   let peak=i;
   visit(i,j=>{if(weights[j]>weights[peak])peak=j});
   return {i,peak,delta:values[peak]};
 })};
}
