import fs from 'node:fs';
import {compareCheckpoint} from './ground.mjs';

export function replay(){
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
      rows.push({...result,x:p.x,y:p.y,epsg:26900+Number(p.tile.split("_")[0]),project:p.url.split('/').at(-3),tile:p.tile,id:p.id,cover:p.cover});
    }
  }
  return rows;
}
