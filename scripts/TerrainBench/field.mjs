// Rebuild the local review from completed evidence only. Run from the repository root.
import {residualSummary,reviewMark,publishedMark} from './accuracy.mjs';
import fs from 'node:fs';
import {createHash} from 'node:crypto';
import path from 'node:path';
import {sheetIssues} from './nativeProof.mjs';
import {surveyComparison,sample} from './propertySurvey.mjs';
import {replay} from './groundReplay.mjs';
import {projectEvidence,reviewStops} from './confidence.mjs';
const checkpoints=fs.existsSync('artifacts/ground/observed.json')&&fs.existsSync('artifacts/ground/additional.json')&&['ground-live','ground-more'].every(run=>fs.existsSync('artifacts/field/nativeanalysis/'+run+'/readback.jsonl'))?replay():[];
const dir='artifacts/field/', site=dir+'site/', out=dir+'results/';
const read=p=>fs.existsSync(p)?JSON.parse(fs.readFileSync(p)):null;
const write=(path,text)=>{fs.writeFileSync(path+'.tmp',text);fs.renameSync(path+'.tmp',path)};
const archive=read('artifacts/ground/inside.json');
const surveyDates=read('artifacts/ground/survey-dates.json');
const marks=read('artifacts/ground/marks.json')?.results;
const controls=read('artifacts/control/control-tracts-extended.json')?.selected||[];
const grades=read('artifacts/control/grade-all.json')||read('artifacts/control/grade.json')||[];
const sheets=['datasheets','datasheets-extended'].flatMap(name=>read('artifacts/control/'+name+'.json')||[]);
const acquisitions=read('artifacts/ground/acquisitions.json')||{};
const rows=[];
const address=read(dir+'address-summary.json');
const bindings=read(out+'bindings.json');
const hash=path=>createHash('sha256').update(fs.readFileSync(path)).digest('hex');
function nativeSheets(code){
 const result=read(dir+'imperial/'+code+'.json');
 if(!result||typeof result!=='object')return null;
 const asset=value=>{
   if(typeof value!=='string'||!value.trim())return null;
   const relative=value.replaceAll('\\','/');
   const absolute=path.resolve(dir,relative);
   if(path.isAbsolute(relative)||relative.split('/').includes('..')||
      (absolute!==path.resolve(dir)&&!absolute.startsWith(path.resolve(dir)+path.sep))||
      !fs.existsSync(absolute)||!fs.statSync(absolute).isFile())return null;
   return relative;
 };
 return Object.fromEntries(['reduced','standard'].map(key=>{
   const entry=result[key];
   if(!entry||typeof entry!=='object')return [key,null];
   const pdf=asset(entry.pdf),png=asset(entry.png);
   return [key,pdf&&png?{...entry,pdf,png,rvt:asset(entry.rvt)}:null];
 }));
}
fs.mkdirSync(dir+'data',{recursive:true});
function control(input,source,model,standard){
 const tract=controls.find(a=>a.id===input.id);
 const raw=tract?.marks[0];
 if(!raw)return null;
 const mark=publishedMark(raw,tract,sheets.find(s=>s.pid===raw.pid));
 const dates=acquisitions[input.code];
 const grade=grades.find(a=>a.id===input.id);
 const x=mark.x-input.x-.5,y=input.h-.5-(mark.y-input.y);
 const review=reviewMark(mark,tract,input,grade);
 const ground=review.reasons.length?null:mark.orthometricHeightMeters-grade.offsetMeters;
 const residual=values=>{
   if(ground==null||!values)return null;
   const z=sample(values,x,y,input.w,input.h);
   return z==null?null:z-ground;
 };
 return {x,y,ground,review,collection:dates&&dates.tile===input.source.url?[dates.begin,dates.end]:null,source:residual(source),native:residual(model),standard:residual(standard),status:grade?.status||'Unreviewed',
   reason:grade?.reason,year:grade?.lastObservationYear,offset:grade?.offsetMeters};
}
function context(c) {
 if(!c)return null;
 const sum=(values,key)=>values.some(v=>v[key]?.count==null)?null:values.reduce((n,v)=>n+v[key].count,0);
 return {land:c.landCover?.className,urban:c.urbanArea?.tract?.count,
    scopes:['tract','vicinity'].map(key=>[sum(Object.values(c.roads),key),sum(Object.values(c.hydrography),key),
        c.footprints?.[key]?.count,c.structures?.[key]?.count])};
}
for(const file of fs.readdirSync(site).filter(n=>/^\d+\.json$/.test(n)).sort()){
 const raw=fs.readFileSync(dir+'input/'+file),input=JSON.parse(raw),s=read(site+file);
 const {code,source,map,outline,...row}=s;
 row.sheets=nativeSheets(code);
 if(address?.match===code)row.address=address;
 row.code=code;row.state=input.state;row.w=input.w;row.h=input.h;
 row.outline=outline||input.ring.map(([x,y])=>[x-input.x,input.h-(y-input.y)]);
 row.holes=(input.holes||[]).map(ring=>ring.map(([x,y])=>[x-input.x,input.h-(y-input.y)]));
 row.image=fs.existsSync('artifacts/imagery/registration/'+file)&&fs.existsSync('artifacts/imagery/'+code+'.jpg');
 const c=read('artifacts/context/'+file);
 row.context=c?.inputSha===input.sha?context(c):null;
 const screening=archive?.[code];
 if(screening&&screening.hash!==createHash('sha256').update(raw).digest('hex').toUpperCase())throw Error('Stale survey search '+code);
 const dates=surveyDates?.[code];
 row.surveyYears=dates&&dates.tile===input.source.url?[...new Set([dates.begin.slice(0,4),dates.end.slice(0,4)])].join(' to '):null;
 row.markCount=marks?.find(m=>m.tract===file&&m.epsg===input.epsg)?.marksInside?.length;
 row.survey=screening?[]:null;
 row.evidence=projectEvidence(input,checkpoints);
 row.published=input.source.published;
 row.method=(input.source.method||'USGS 3DEP image service').replace('1 m DEM','3.28 ft grid DEM');
 if(s.error){
   if(screening)row.survey=screening.matches.map(m=>surveyComparison(input,m,[]));
   row.control=control(input,[],null);rows.push(row);continue
 }
 if(createHash('sha256').update(raw).digest('hex').toUpperCase()!==s.inputHash)throw Error('Changed input '+code);
 const primary=read(out+file);
 const err=out+code+'.error',warnings=out+code+'.warnings';
 row.failure=fs.existsSync(err)?fs.readFileSync(err,'utf8').trim():null;
 row.warnings=fs.existsSync(warnings)?fs.readFileSync(warnings,'utf8').trim().split(/\r?\n/):[];
 row.views=['plan','iso'].every(k=>fs.existsSync(out+code+'/'+k+'.png'));
 const standardResult=read(out+code+'s.json');
 row.control=control(input,source,primary?.heights,standardResult?.heights);
 if(screening)row.survey=screening.matches.map(m=>surveyComparison(input,m,source,primary?.heights,standardResult?.heights));
 const secondary=out+code+'s';
 row.standardFailure=fs.existsSync(secondary+'.error')?fs.readFileSync(secondary+'.error','utf8').trim():null;
 row.standardWarnings=fs.existsSync(secondary+'.warnings')?fs.readFileSync(secondary+'.warnings','utf8').trim().split(/\r?\n/):[];
 let native=null,standardNative=null;
 for(const [key,id,r] of [['native',code,primary],['standardNative',code+'s',standardResult]]){
   if(!r)continue;
   if(bindings){
     const prefix=site+code+(key==='native'?'':'.standard');
     const binding=bindings[id];
     if(!binding||binding.input!==s.inputHash||binding.points!==hash(prefix+'.points.csv')||
        binding.profile!==hash(site+code+'.profile')||binding.result!==hash(out+id+'.json'))
       throw Error('Revit evidence is no longer current for '+id);
   }
   if(r.heights.length!==source.length)throw Error('Mismatched native grid '+code);
   const outside=[];
   let measured=0,gaps=0,unsupported=0,max=null,squares=0,worst=null;
   const residuals=source.map((v,i)=>{
     const z=r.heights[i];
     if(v==null){if(z!=null){unsupported++;outside.push(i)}return null}
     if(z==null){gaps++;return null}
     const delta=z-v;measured++;squares+=delta*delta;
     if(max==null||Math.abs(delta)>max){max=Math.abs(delta);worst=i}
     return delta;
   });
   if(measured+gaps!==s.valid)throw Error('Unaccounted cells '+code);
   if(key==='native')native=residuals;
   else standardNative=residuals;
   const stats=row[key]={...residualSummary(residuals),outside,measured,gaps,unsupported,max,worst,rms:measured?Math.sqrt(squares/measured):null,areaDelta:r.area-s.area};
   stats.review=reviewStops(residuals,input.w);
   const sheet=row.sheets?.[key==='native'?'reduced':'standard'];
   if(sheet){
     const base=dir+sheet.pdf.slice(0,-4);
     const audit=read(base+'.audit'),print=read(base+'.json'),bar=read(base+'.bar');
     if(audit&&print&&bar){
       const origin=read(site+code+'.profile').Z;
       const csv=site+code+(key==='native'?'':'.standard')+'.points.csv';
       const elevations=fs.readFileSync(csv,'utf8').trim().split(/\r?\n/).map(line=>Number(line.split(',')[2])+origin);
       const result=sheetIssues({code,audit,print,bar,reference:stats,area:s.area,elevations,missing:s.missing});
       sheet.barError=result.barError;
       sheet.issues=[...new Set([...(sheet.issues||[]),...result.issues])];
       sheet.passed=sheet.passed&&sheet.issues.length===0;
     }else{
       sheet.passed=false;
       sheet.issues=['Print verification incomplete'];
     }
   }
   const check=read(out+id+'.comparison');
   if(check){
     if(check.Measured!==measured||check.Gaps!==gaps||check.OutsideSupport!==unsupported)
       throw Error('Native coverage disagrees '+id);
     stats.maxDifference=check.Worst==null?null:Math.abs(check.Worst.SignedResidual)-max;
     stats.rmsDifference=check.RmsMeters==null?null:check.RmsMeters-stats.rms;
     if(Math.abs(stats.maxDifference)>1e-6||Math.abs(stats.rmsDifference)>1e-6)
       console.warn(id,'projected vs local measurement difference in meters',stats.maxDifference,stats.rmsDifference);
   }
 }
 // The production structural pass reserves samples beside any excluded or missing neighbor.
 const w=row.w, offsets=[-w-1,-w,-w+1,-1,1,w-1,w,w+1];
 row.edgeCount=source.reduce((count,v,i)=>count+Number(v!=null&&
   (i%w===0||i%w===w-1||offsets.some(offset=>source[i+offset]==null))),0);
 row.relief=s.maximum-s.minimum;
 rows.push(row);
 const path=dir+'data/'+code+'.js';
 const detail='showGrid('+JSON.stringify(code)+','+JSON.stringify({source,map,native,standardNative})+');';
 if(!fs.existsSync(path)||fs.readFileSync(path,'utf8')!==detail)write(path,detail);
}
write(dir+'index.js','receive('+JSON.stringify(rows)+');');
const sections={};
for(const code of ['001','002','005','035','460','511']){
 for(const id of [code,code+'s']){
   const section=read(dir+'sections/'+id+'.json');
   const scale=read(dir+'imperial/'+code+'.json')?.[id.endsWith('s')?'standard':'reduced']?.scale;
   if(section&&scale){
     // Keep the section marker registered to the same model point at the new paper scale.
     const center=[5.94*80,880-5.83*80];
     section.pixel=section.pixel.map((x,i)=>center[i]+(x-center[i])*section.scale/scale);
     section.scale=scale;
     sections[id]=section;
   }
 }
}
const template=fs.readFileSync('scripts/TerrainBench/field.html','utf8')
 .replace('/* SECTIONS */{}',()=>JSON.stringify(sections))
 .replace('/* EDGE DATA */',['imperial-index.js'].filter(file=>fs.existsSync(dir+file))
   .map(file=>"load('"+file+"');").join(''));
const national=fs.existsSync(dir+'national.html')?'<a href="national.html">Nationwide survey windows</a>':'';
const ground=fs.existsSync(dir+'ground.html')?'<a href="ground.html">Independent ground checks</a>':'';
const benchmark=fs.existsSync(dir+'nativeanalysis/candidate.html')?
  '<a href="nativeanalysis/candidate.html">Source-preserving slope trials and PDFs</a>':'';
write(dir+'dashboard.html',template.replace('<!-- SLOPE TRIAL -->',[national,ground,benchmark].filter(Boolean).join(' &nbsp; | &nbsp; ')).replace('/* DRAWING */',()=>fs.readFileSync('scripts/TerrainBench/drawing.js','utf8')));
console.log(rows.length,'attempted,',rows.filter(r=>r.native).length,'native,',rows.filter(r=>r.standardNative).length,'standard native,',rows.filter(r=>r.context).length,'context');
