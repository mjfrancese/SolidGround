import {screen,persistence,repeatTerrain} from './cover.mjs';
import {assessWindow} from './present.mjs';
import {referenceStatus,chooseSource,compareChoices} from './selection.mjs';
import {sourceTrials} from './sourceTrials.mjs';
import fs from 'node:fs';
import assert from 'node:assert/strict';
import {elevationAt,groundStats} from './ground.mjs';
import {sample} from './propertySurvey.mjs';
const root='artifacts/ground/',read=f=>JSON.parse(fs.readFileSync(root+f));
const windows=read('windows.json'),scores=new Map(read('national-scores.json').map(p=>[p.id,p]));
const archive=new Map(read('candidates.json').map(p=>[p.id,p]));
const review=fs.existsSync(root+'national-review.json')?read('national-review.json'):{};
const rows=[],declines={};
for(const file of fs.readdirSync(root+'national')){
 const p=read('national/'+file);
 if(p.reason){declines[p.reason]=(declines[p.reason]||0)+1;continue}
 const a=archive.get(p.id),model=scores.get(p.id);
 assert.ok(model);
 for(const key of ['z','project','lon','lat','cover'])assert.equal(p[key],a[key]);
 const dem=sample(p.values,p.x-.5,p.y-.5,65,65);
 assert.ok(Number.isFinite(dem));
 const tile=p.url.split('/').at(-3);
 const r={id:p.id,state:p.state,cover:p.cover,project:p.project,collection:p.collection,date:p.date,
  tile,dates:windows[p.url],url:p.url,matched:tile===p.collection,hold:p.project%5===0,
  review:review[p.project],survey:p.z,source:(dem-p.z)/.0254};
 for(const k of ['uniform','reduced','full']){
  const {triangle,elevation,count}=model[k];
  assert.equal(count,k==='full'?4225:1600);
  for(const [x,y,z] of triangle)assert.equal(z,p.values[(64-Math.floor(y))*65+Math.floor(x)]);
  const check=elevationAt([triangle],p.x,65-p.y);
  assert.ok(check!=null&&Math.abs(check-elevation)<1e-8);
  r[k]=(elevation-p.z)/.0254;
 }
 rows.push(r);
}
assert.equal(scores.size,rows.length);
assert.equal(new Set(rows.map(r=>r.id)).size,rows.length);
const summaries=[];
for(const [name,filter] of Object.entries({
 'All windows':()=>true,'Outside flagged projects':r=>!r.review,'Same project name':r=>r.matched,'Different names':r=>!r.matched,
 'Same name · open':r=>r.matched&&r.cover==='NVA','Same name · vegetated':r=>r.matched&&r.cover==='VVA',
 'Development projects':r=>!r.hold,'Separate projects':r=>r.hold})){
 const list=rows.filter(filter);
 if(!list.length)continue;
 const summary={name,count:list.length};
 for(const k of ['source','uniform','reduced','full'])summary[k]=groundStats(list.map(r=>r[k]));
 for(const k of ['uniform','reduced'])summary[k+'Added']=groundStats(list.map(r=>r[k]-r.full));
 summaries.push(summary);
 console.log(name,list.length,...['source','uniform','reduced','full','uniformAdded','reducedAdded'].map(k=>summary[k].p95.toFixed(3)));
}
const tests=sourceTrials(rows,root);
const alternatives=new Map((fs.existsSync(root+'alternates.json')?read('alternates.json'):[]).map(a=>[a.id,a]));
for(const r of rows){
 const p=archive.get(r.id),alt=alternatives.get(r.id);
 r.reference={unit:p.unit,geoid:p.geoid,epsg:p.verticalEpsg,original:p.originalHeight};
 r.alternateDates=windows[alt?.url];
 const issue=referenceStatus(p,r.dates,r.review);
 r.choice=chooseSource(r.date,r.dates,r.alternateDates,issue||(alt&&!r.alternateDates?'Missing alternate metadata':null));
}
if(fs.existsSync(root+'present')){
 for(const r of rows){
  const p=read('national/'+r.id+'.json');
  const prior=r.choice.latest==='Alternate'?alternatives.get(r.id).url:r.url;
  r.present=assessWindow(p,read('present/'+r.id+'.json'),prior,r.choice.latest==='Review'?r.choice.reason:null);
 }
}
const choices=compareChoices(rows);
let coverStudy;
if(fs.existsSync(root+'cover')&&rows.every(r=>r.present)){
 const grids=[],pairs=[];
 for(const r of rows){
  const p=r.present,file='cover/'+r.id+'.json';
  const g=fs.existsSync(root+file)?read(file):null;
  p.cover=screen(g,p.candidates[p.selected]?.meta.end);
  if(!g)continue;
  if(g.id!==r.id)throw Error('Annual cover identity mismatch');
  grids.push(g);
  const pair=repeatTerrain(g,p);
  if(pair){
    pairs.push(pair);
    p.cover.interval={first:pair.first,last:pair.last,signal:groundStats(pair.signal)?.median,other:groundStats(pair.other)?.median};

  }
 }
 const paired=pairs.filter(p=>p.signal.length&&p.other.length);
 const clusters=paired.filter(p=>p.cluster.length);
 coverStudy={clusters:clusters.length,clusterHigher:clusters.filter(p=>groundStats(p.cluster).median>groundStats(p.other).median).length,count:grids.length,development:persistence(grids,2017,2023),validation:persistence(grids,2017,2024,2024),
    stronger:paired.filter(p=>groundStats(p.signal).median>groundStats(p.other).median).length,intervals:pairs.length,paired:paired.length,signal:groundStats(paired.flatMap(p=>p.signal)),other:groundStats(paired.flatMap(p=>p.other))};
 console.log(JSON.stringify(coverStudy));
}
const data={rows,summaries,declines,tests,choices,coverStudy};
console.log(JSON.stringify(choices.map(c=>[c.mode,c.group,c.count,c.changed,c.wins,c.losses,c.chosen.median,c.chosen.p95])));
console.log(rows.filter(r=>r.choice.latest==='Review').length,'reference reviews');
console.log('dated',rows.filter(r=>r.dates).length,'states',new Set(rows.map(r=>r.state)).size);
fs.writeFileSync('artifacts/field/national.html',fs.readFileSync('scripts/TerrainBench/national.html','utf8')
 .replace('/* DATA */',()=>JSON.stringify(data).replaceAll('<','\\u003c')));
