import test from 'node:test';
import assert from 'node:assert/strict';
import {projectEvidence,reviewStops} from './confidence.mjs';

test('source project controls stay separate by cover and distance uses only matching zones',()=>{
 const input={source:{url:'https://example.invalid/Projects/Synthetic/TIFF/a.tif'},epsg:26918,x:0,y:0,w:10,h:10};
 const p={project:'Synthetic',epsg:26918,x:5,y:17,cover:'NVA',source:-.1};
 const other={...p,epsg:26917,y:5,cover:'VVA',source:.3};
 const result=projectEvidence(input,[p,other,{...p,project:'Elsewhere',y:5}]);
 assert.equal(result.nearest,12);
 assert.equal(result.inWindow,0);
 assert.equal(result.open.p95,.1);
 assert.equal(result.vegetated.p95,.3);
 assert.equal(projectEvidence(input,[other]).nearest,null);
 assert.equal(projectEvidence({...input,source:{}},[p]),null);
});

test('review areas count overlap once and locate separated signed peaks',()=>{
 const data=Array(35).fill(null);
 for(const [i,z] of [[0,-1],[1,.99],[2,.98],[15,.9],[34,-.8]])data[i]=z;
 const result=reviewStops(data,35);
 assert.deepEqual(result.stops.map(s=>s.delta),[-1,.9,-.8]);
 assert.ok(result.stages.at(-1)>result.stages[1]);
 assert.ok(Math.abs(result.stages.at(-1)-1)<1e-12);
 assert.deepEqual(reviewStops(data,35),result);
});

test('circles respect raster boundaries and skip missing and subprecision values',()=>{
 assert.equal(reviewStops([null,0,-.000001],3),null);
 const a=Array(20).fill(null);a[9]=.02;a[10]=.03;
 assert.equal(reviewStops(a,10).stops.length,2);
});
