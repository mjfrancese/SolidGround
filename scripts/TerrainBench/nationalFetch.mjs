import fs from 'node:fs';
import {createRequire} from 'node:module';
const dir='artifacts/ground/',read=f=>JSON.parse(fs.readFileSync(dir+f));
const proj=createRequire(process.cwd()+'/'+dir+'package.json')('proj4');
const {fromUrl}=await import('../../artifacts/field/node_modules/geotiff/dist-module/geotiff.js');
const out=dir+'national/';
fs.mkdirSync(out,{recursive:true});
const states=read('states.json').features.flatMap(({geometry:g,properties:p})=>(g.type==='Polygon'?[g.coordinates]:g.coordinates).map(([ring])=>{
 const x=ring.map(v=>v[0]),y=ring.map(v=>v[1]);
 return {name:p.name,ring,left:Math.min(...x),right:Math.max(...x),bottom:Math.min(...y),top:Math.max(...y)};
}));
function state(x,y){
 return states.find(({ring,left,right,bottom,top})=>{
 if(x<left||x>right||y<bottom||y>top)return false;
 let inside=false;
 for(let i=1;i<ring.length;i++){
 const [a,b]=ring[i-1],[c,d]=ring[i];
 if((b>y)!==(d>y)&&x<a+(c-a)*(y-b)/(d-b))inside=!inside;
 }
 return inside;
 })?.name;
}
const catalog=new Map(fs.readFileSync(dir+'Checkpoints_3DEP_2004_2025_Sources.csv','utf8').split(/\r?\n/).slice(1).map(line=>{
 const [date,id,project]=line.split(',');return [+id,{date,project}];
}));
const groups=new Map(),used=new Set();
const rank=p=>(p.id*2654435761)>>>0;
for(const p of read('candidates.json').sort((a,b)=>rank(a)-rank(b))){
 const meta=catalog.get(p.project);
 if(!meta?.project)continue;
 const name=state(p.lon,p.lat);
 if(!name||name==='Puerto Rico')continue;
 const cell=Math.floor(p.lon*20)+','+Math.floor(p.lat*20);
 if(used.has(cell))continue;
 used.add(cell);
 const key=name+' '+p.cover;
 if(!groups.has(key))groups.set(key,[]);
 groups.get(key).push({...p,state:name,date:meta.date,collection:meta.project});
}
for(const group of groups.values()){
 const counts={};
 for(const p of group)p.order=counts[p.project]=(counts[p.project]||0)+1;
 group.sort((a,b)=>a.order-b.order);
}
console.log(groups.size,new Set([...groups.values()].map(a=>a[0].state)).size);
async function get(p){
 const {lon,lat}=p;
 const args=new URLSearchParams({datasets:'Digital Elevation Model (DEM) 1 meter',bbox:[lon-.00005,lat-.00005,lon+.00005,lat+.00005].join(',')});
 const res=await fetch('https://tnmaccess.nationalmap.gov/api/v1/products?'+args,{signal:AbortSignal.timeout(15000)});
 if(!res.ok)throw Error('catalog '+res.status);
 const {items}=await res.json();
 let reason='no tile';
 for(const item of items){
 const url=item.downloadURL;
 if(!url.startsWith('https://prd-tnm.s3.amazonaws.com/')||!url.endsWith('.tif'))continue;
 const tif=await fromUrl(url,{blockSize:16384,allowFullFile:false}),im=await tif.getImage(),k=im.getGeoKeys(),[ox,oy]=im.getOrigin(),[dx,dy]=im.getResolution();
 const epsg=k.ProjectedCSTypeGeoKey,zone=epsg-26900;
 if(!(zone>=1&&zone<=23)||k.ProjLinearUnitsGeoKey!==9001||k.GTRasterTypeGeoKey!==1||dx!==1||dy!==-1){reason='grid';continue}
 const [x,y]=proj('+proj=longlat +datum=NAD83','+proj=utm +zone='+zone+' +datum=NAD83 +units=m',[lon,lat]);
 const left=Math.floor(x-ox)-32,top=Math.floor(oy-y)-32;
 if(left<0||top<0||left+65>im.getWidth()||top+65>im.getHeight()){reason='edge';continue}
 const v=await im.readRasters({window:[left,top,left+65,top+65],interleave:true});
 if(v.length!==4225||v.some(z=>!Number.isFinite(z)||z===im.getGDALNoData()||Math.abs(z)>10000)){reason='missing';continue}
 return {...p,url,epsg,x:x-ox-left,y:oy-y-top,values:Array.from(v)};
 }
 return {...p,reason};
}
const queue=[...groups.values()];
const extra=new Set(queue.slice(0,30));
let n=0;
async function worker(){
 while(queue.length){
 const group=queue.shift();
 let count=0;
 for(const p of group.slice(0,20)){
 const path=out+p.id+'.json';
 let r;
 if(fs.existsSync(path))r=JSON.parse(fs.readFileSync(path));
 else{
 try{r=await get(p)}catch(e){r={...p,reason:'request failed'};}
 fs.writeFileSync(path,JSON.stringify(r));
 }
 if(r.values){n++;count++;if(n%25===0)console.log(n)}
 if(count>=(extra.has(group)?6:5))break;
 }
 }
}
await Promise.all(Array.from({length:3},worker));
console.log('complete',n);
