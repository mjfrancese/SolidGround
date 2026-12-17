import {test} from 'node:test';
import assert from 'node:assert/strict';
import {residualSummary,reviewMark} from './accuracy.mjs';
test('bias and nearest-rank absolute percentile omit unsupported cells',()=>{
  assert.deepEqual(residualSummary([null]),{bias:null,p95:null});
  assert.deepEqual(residualSummary([...Array(19).fill(-1),null,21]),{bias:.1,p95:1});
});
test('historic and unknown ground offsets do not qualify as ground evidence',()=>{
  const mark={verticalDatum:'NAVD 88',horizontalDatum:'NAD 83',lastCondition:'GOOD'};
  const site={epsg:26915,source:{}};
  const review=(status,offsetMeters)=>reviewMark(mark,site,site,{status,offsetMeters}).reasons;
  assert.deepEqual(review('flush',0),[]);
  assert.ok(review('raised-historical',.2).length);
  assert.ok(review('recessed',null).length);
  mark.verticalDatum='Unknown';
  assert.ok(review('flush',0).length);
});
import {publishedMark} from './accuracy.mjs';
import {compareCheckpoint,elevationAt,groundStats} from './ground.mjs';

test('published coordinates retain zone and height checks and distinguish horizontal precision',()=>{
  const mark={pid:'SYNTHETIC',orthometricHeightMeters:12.34};
  const sheet={pid:mark.pid,text:'NAVD 88 ORTHO HEIGHT - 12.340 (meters)\n FGDC (95% conf, cm)\n NETWORK 1.27 2.2\n;UTM  18  - 4,123,456.78  456,789.12'};
  const result=publishedMark(mark,{epsg:26918},sheet);
  assert.equal(result.x,456789.12);
  assert.equal(result.y,4123456.78);
  assert.equal(result.horizontal95Cm,1.27);
  assert.equal(publishedMark(mark,{epsg:26917},sheet).conflict,true);
  assert.equal(publishedMark({...mark,orthometricHeightMeters:11},{epsg:26918},sheet).conflict,true);
});

test('survey residuals separate interpolation from native mesh and use north-first rows',()=>{
  const data=Array.from({length:36},(_,i)=>(i%6+.5)*2+5.5-Math.floor(i/6));
  const p={id:1,n:'test',u:.25,t:.75,z:8,data};
  const faces=[[[0,0,1],[6,0,13],[6,6,19]],[[6,6,19],[0,6,7],[0,0,1]]];
  assert.deepEqual(compareCheckpoint(p,{id:1,n:'test',faces}),
    {source:.25,native:1.25,added:1,centerError:1});
  assert.equal(elevationAt(faces,7,1),null);
  assert.throws(()=>compareCheckpoint(p,{id:1,n:'test',faces:[]}));
  data[14]=null;
  assert.throws(()=>compareCheckpoint(p,{id:1,n:'test',faces}));
});

test('ground statistics preserve bias sign and include the largest misses',()=>{
  assert.deepEqual(groundStats([-3,1]),{count:2,bias:-1,rms:Math.sqrt(5),median:2,p95:3,worst:3});
  assert.equal(groundStats([]),null);
  assert.throws(()=>groundStats([null]));
});
