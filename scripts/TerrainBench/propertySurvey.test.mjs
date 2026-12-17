import test from 'node:test';
import assert from 'node:assert/strict';
import {surveyComparison} from './propertySurvey.mjs';

const input={x:100,y:200,w:2,h:2};
const mark={x:100.75,y:201.25,Z:10,Cover:'VVA'};
test('ground differences interpolate north-first centers and preserve the sign for each cap',()=>{
 const s=surveyComparison(input,mark,[11,15,3,7],[12,16,4,8],[10,14,2,6]);
 assert.equal(s.x,.25);
 assert.equal(s.y,.25);
 assert.equal(s.dem,0);
 assert.equal(s.native,1);
 assert.equal(s.standard,-1);
});
test('outside support and voids stay unscored even where the model has heights',()=>{
 const z=[11,15,3,7];
 for(const s of [surveyComparison(input,mark,[11,null,3,7],z,z),
   surveyComparison(input,{...mark,x:100.2},z,z,z)]){
   assert.equal(s.dem,null);
   assert.equal(s.native,null);
   assert.equal(s.standard,null);
 }
 assert.equal(surveyComparison(input,mark,z).native,null);
});
