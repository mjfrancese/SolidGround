import assert from 'node:assert/strict';
import {test} from 'node:test';
import {sheetIssues,spotText} from './nativeProof.mjs';

test('Exact halfway heights use the even hundredth printed by .NET F2',()=>{
 assert.deepEqual([7.125,7.375,-7.125,-7.375,7.125001,7.124999].map(spotText),
   ['7.12','7.38','-7.12','-7.38','7.13','7.12']);
});

function example(){
 return {
   code:'TEST',area:500,elevations:[-1.5,1.25,2],
   audit:{Width:8,Height:8,IsoWidth:4,IsoHeight:3,ScaleError:0,Scale:500,
     before:[7,246],after:[7,249],vertices:3,Interval:.5,area:500,
     measured:{Measured:9,Gaps:0,OutsideSupport:0,Worst:{SignedResidual:-.4},RmsMeters:.05}},
   reference:{measured:9,gaps:0,unsupported:0,max:.4,rms:.05},
   print:{passed:true,render:{pixelsPerInch:80},pages:[{text:
     'SG-TEST PLAN SCALE 1 : 500 / N GRID 0 25 m HI 2.00 LO -1.50 Retained range -1.50 to 2.00 m '+
     'NAVD88 Site form only Terrain points 3 retained Contour step 0.5 m / index 2.5 m'}]},
   bar:{pixels:158}
 };
}

test('Matching terrain and actual-size print pass independently of the worst residual sign',()=>{
 const result=sheetIssues(example());
 assert.deepEqual(result.issues,[]);
 assert.ok(result.barError<1);
});
test('Missing elevations require a visible notice even with no gaps in supported cells',()=>{
 const input=example();
 input.missing=5;
 assert.deepEqual(sheetIssues(input).issues,['Missing-data notice']);
 input.print.pages[0].text+=' PARTIAL COVERAGE';
 assert.deepEqual(sheetIssues(input).issues,[]);
});
test('Incorrect printed scale and shifted spot heights are visible even if the view transform passed',()=>{
 const input=example();
 input.bar.pixels=150;
 input.elevations[0]=-.5;
 assert.deepEqual(sheetIssues(input).issues,['Sheet labels or spot heights','Printed scale bar']);
});
test('Reports changed terrain, clipped viewports and loaded families separately',()=>{
 const input=example();
 input.audit.after[0]++;
 input.audit.Width=12;
 input.audit.measured.Gaps++;
 input.audit.measured.RmsMeters=.1;
 assert.deepEqual(sheetIssues(input).issues,[
   'Viewport or model scale','Family or type count','Surface coverage','Surface residuals']);
});
