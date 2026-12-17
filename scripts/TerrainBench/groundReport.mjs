import fs from 'node:fs';
import {compareCheckpoint,groundStats} from './ground.mjs';

// Local, offline replay. The two captures split the same study into the initial
// sample and the remaining checkpoints. Keep a one-to-one ordered join because
// some contractors reused point IDs within a project.
const read=file=>fs.readFileSync('artifacts/'+file,'utf8');
const rows=[],seen=new Set();
for(const [batch,run] of [['observed','ground-live'],['additional','ground-more']]){
  const points=JSON.parse(read('ground/'+batch+'.json'));
  const meshes=read('field/nativeanalysis/'+run+'/readback.jsonl').trim().split(/\r?\n/).map(JSON.parse);
  if(points.length!==meshes.length)throw Error('Incomplete native readback');
  for(const [i,p] of points.entries()){
    const key=[p.x,p.y].join(',');
    if(seen.has(key)||!['NVA','VVA'].includes(p.cover))throw Error('Check point identity and cover');
    seen.add(key);
    const result=compareCheckpoint(p,meshes[i]);
    if(Math.abs(p.sample-result.source-p.z)>1e-9)throw Error('Source interpolation mismatch');
    rows.push({...result,project:p.url.split('/').at(-3),tile:p.tile,id:p.id,cover:p.cover});
  }
}
const projects=[...new Set(rows.map(p=>p.project))].sort();
const summary=[];
for(const project of ['All projects',...projects]){
  for(const cover of ['NVA','VVA']){
    const group=rows.filter(p=>(project==='All projects'||project===p.project)&&cover===p.cover);
    const summaryRow={project,cover};
    for(const k of ['native','source','added'])summaryRow[k]=groundStats(group.map(p=>p[k]/.0254));
    if(cover==='VVA'&&project!=='All projects'){
      const other=rows.filter(p=>p.cover===cover&&p.project!==project);
      const bias=groundStats(other.map(p=>p.native/.0254)).bias;
      const errors=group.map(p=>p.native/.0254-bias);
      summaryRow.trial={bias,stats:groundStats(errors),
        worse:errors.filter((e,i)=>Math.abs(e)>Math.abs(group[i].native/.0254)).length};
    }
    summary.push(summaryRow);
  }
}
const escape=s=>s.replaceAll('<','\\u003c');
const report=fs.readFileSync('scripts/TerrainBench/ground.html','utf8')
  .replace('/* RESULTS */',()=>escape(JSON.stringify({summary,rows:rows.sort((a,b)=>Math.abs(b.native)-Math.abs(a.native))})));
fs.writeFileSync('artifacts/field/ground.html',report);
console.log(rows.length,'native patches, largest center difference in inches',Math.max(...rows.map(p=>p.centerError))/.0254);
