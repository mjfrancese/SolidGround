import fs from 'node:fs';
const root='artifacts/ground/',folder=root+'national/';
const dates=fs.existsSync(root+'windows.json')?JSON.parse(fs.readFileSync(root+'windows.json')):{};
const tiles=fs.readdirSync(folder).map(f=>JSON.parse(fs.readFileSync(folder+f)).url);
if(fs.existsSync(root+'alternates.json'))tiles.push(...JSON.parse(fs.readFileSync(root+'alternates.json')).map(a=>a.url));
const urls=[...new Set(tiles.filter(u=>u&&dates[u]?.vertical===undefined))];
async function worker(){
 while(urls.length){
  const url=urls.shift(),xml=url.replace('/TIFF/','/metadata/').replace('.tif',url.includes('USGS_one_meter_')?'_meta.xml':'.xml');
  try{
    const response=await fetch(xml,{signal:AbortSignal.timeout(12000)});
    if(!response.ok)continue;
    const text=await response.text();
    const begin=text.match(/<begdate>(\d{8})<\/begdate>/i)?.[1],end=text.match(/<enddate>(\d{8})<\/enddate>/i)?.[1];
    const vertical=/elevation values are in meters and are referenced to the North American Vertical Datum of 1988/i.test(text.replace(/\s+/g,' '))?'NAVD88 meters':'unconfirmed';
    if(begin&&end&&begin<=end)dates[url]={begin,end,xml,vertical};
  }catch{ /* Keep unconfirmed windows visible. */ }
 }
}
await Promise.all([worker(),worker()]);
fs.writeFileSync(root+'windows.json',JSON.stringify(dates));
console.log(Object.keys(dates).length,'dated terrain tiles');
