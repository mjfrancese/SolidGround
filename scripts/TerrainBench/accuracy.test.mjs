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
