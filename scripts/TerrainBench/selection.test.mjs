import test from 'node:test';
import assert from 'node:assert/strict';
import {chooseSource,referenceStatus,compareChoices} from './selection.mjs';
const old={begin:'20150101',end:'20151231',vertical:'NAVD88 meters'};
const recent={...old,begin:'20200101',end:'20201231'};
test('historical and latest choose by acquisition window before survey scores are seen',()=>{
 const choice=chooseSource('6/1/2015',recent,old);
 assert.equal(choice.historical,'Alternate');
 assert.equal(choice.latest,'Original');
 assert.equal(chooseSource('6/1/2015',old,recent).latest,'Alternate');
 const rows=[{choice,hold:true,alternate:-3,source:1}];
 assert.equal(compareChoices(rows)[0].losses,1);
 assert.equal(compareChoices(rows)[1].chosen.median,3);
});
test('overlapping windows keep the original on a tie',()=>{
 const choice=chooseSource('5/1/2015',old,{...old,end:'20161231'});
 assert.equal(choice.historical,'Original');
 assert.equal(choice.latest,'Original');
});
test('reference conflicts and unknown survey geoids suspend automated selection',()=>{
 for(const [verticalEpsg,unit] of [[5703,'meter'],[6360,'U.S. Survey Feet'],[8228,'International Feet']]){
  const p={verticalEpsg,unit,geoid:'GEOID12B'};
  assert.equal(referenceStatus(p,old),null);
  for(const reason of [referenceStatus(p,old,'Unit conflict'),referenceStatus({...p,geoid:'UNK'},old),referenceStatus({...p,unit:'unknown'},old),referenceStatus(p,null)]){
   assert.equal(chooseSource('6/1/2015',old,recent,reason).latest,'Review');
  }
 }
 assert.equal(chooseSource('6/1/2015',old,{...recent,vertical:'unconfirmed'}).historical,'Review');
});
