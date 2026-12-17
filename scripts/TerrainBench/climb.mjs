import assert from 'node:assert/strict';
import fs from 'node:fs';

// Independently rescore the displayed review circles against the original grids.
// Run after field.mjs. Each property receives one vote regardless of its size.
const read=(file,prefix)=>{
 const text=fs.readFileSync('artifacts/field/'+file,'utf8');
 assert.ok(text.startsWith(prefix)&&text.endsWith(');'));
 return JSON.parse(text.slice(prefix.length,-2));
};
const rows=read('index.js','receive(');
for(const name of ['native','standardNative']){
 const trials=[];
 for(const r of rows){
   if(!r[name])continue;
   const data=read('data/'+r.code+'.js','showGrid("'+r.code+'",')[name];
   const review=r[name].review;
   const cells=data.flatMap((z,i)=>Math.abs(z)>=.0000254?[i]:[]);
   if(!cells.length){assert.equal(review,null);continue}
   const {stages,stops}=review;
   const total=cells.reduce((s,i)=>s+data[i]**2,0);
   const score=centers=>cells.reduce((s,i)=>s+(centers.some(j=>
     Math.hypot(i%r.w-j%r.w,Math.floor(i/r.w)-Math.floor(j/r.w))<=3.048)?data[i]**2:0),0)/total;
   const top=cells.sort((i,j)=>Math.abs(data[j])-Math.abs(data[i])).slice(0,3);
   assert.ok(Math.abs(score([top[0]])-stages[0])<1e-10);
   assert.ok(Math.abs(score(top)-stages[1])<1e-10);
   assert.ok(Math.abs(score(stops.map(s=>s.i))-stages.at(-1))<1e-10);
   assert.equal(stages.at(-1),stages.at(-2));
   trials.push(stages);
 }
 if(trials.length){
   const n=Math.max(...trials.map(t=>t.length));
   console.log(name,trials.length,'properties, mean coverage by pass',
     Array.from({length:n},(_,k)=>trials.reduce((s,t)=>s+(t[k]??t.at(-1)),0)/trials.length));
 }
}
