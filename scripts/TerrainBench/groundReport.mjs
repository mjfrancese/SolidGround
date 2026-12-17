import fs from 'node:fs';
import {groundStats} from './ground.mjs';

import {replay} from './groundReplay.mjs';
const rows=replay().map(({x,y,epsg,...row})=>row);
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
