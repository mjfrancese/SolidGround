import {groundStats} from './ground.mjs';

const units=new Map([[5703,'meter'],[6360,'U.S. Survey Feet'],[8228,'International Feet']]);

// The archive's updated height already includes its geoid update. Never
// rescale that field using the units of the original observation.
export function referenceStatus(point,tile,review){
 if(review)return review;
 if(!units.has(point.verticalEpsg)||units.get(point.verticalEpsg)!==point.unit)return 'Check source units';
 if(!point.geoid||point.geoid==='UNK')return 'Unknown survey geoid';
 if(tile?.vertical!=='NAVD88 meters')return 'Unconfirmed DEM reference';
 return null;
}

export function day(value){
 if(!/^\d{8}$/.test(value))return null;
 const d=new Date(value.slice(0,4)+'-'+value.slice(4,6)+'-'+value.slice(6)+'T00:00:00Z');
 return Number.isFinite(+d)&&d.toISOString().slice(0,10).replaceAll('-','')===value?+d/86400000:null;
}

export function chooseSource(date,original,alternate,issue){
 if(issue)return {historical:'Review',latest:'Review',reason:issue};
 if(!alternate)return {historical:'Original',latest:'Original',reason:'Only one verified tile'};
 const [month,d,year]=date.split('/');
 const target=day(year+month.padStart(2,'0')+d?.padStart(2,'0'));
 const [a,b,c,e]=[original.begin,original.end,alternate.begin,alternate.end].map(day);
 if(alternate.vertical!==original.vertical||[target,a,b,c,e].includes(null)||a>b||c>e)
   return {historical:'Review',latest:'Review',reason:'Incomplete dates or conflicting references'};
 const gap=(start,end)=>Math.max(start-target,target-end,0);
 const first=gap(a,b),second=gap(c,e);
 return {historical:second<first?'Alternate':'Original',latest:c>b?'Alternate':'Original',
  reason:'Days from survey project to collection window · '+first+' vs '+second+
   (first===second?' · Original retained on tie':'')+(c<=b&&e>=a?' · Collection windows overlap':'')};
}

export function compareChoices(rows){
 const results=[];
 for(const mode of ['historical','latest']){
  const pairs=rows.filter(r=>r.alternate!=null&&r.choice[mode]!=='Review');
  for(const [group,list] of [['All pairs',pairs],['Separate projects',pairs.filter(r=>r.hold)]]){
   if(!list.length)continue;
   const picked=list.map(r=>r.choice[mode]==='Alternate'?r.alternate:r.source);
   results.push({mode,group,count:list.length,changed:list.filter(r=>r.choice[mode]==='Alternate').length,
    wins:picked.filter((v,i)=>Math.abs(v)<Math.abs(list[i].source)).length,
    losses:picked.filter((v,i)=>Math.abs(v)>Math.abs(list[i].source)).length,
    original:groundStats(list.map(r=>r.source)),chosen:groundStats(picked)});
  }
 }
 return results;
}
