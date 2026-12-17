import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
import {runInNewContext} from 'node:vm';
import {test} from 'node:test';

const render=runInNewContext(readFileSync(new URL('drawing.js',import.meta.url),'utf8')+'\nterrainDrawing');
const row={w:3,h:3,code:'A',state:'TEST',outline:[[0,0],[3,0],[3,3],[0,3],[0,0]],holes:[],
  native:{measured:9,max:.25,gaps:0,unsupported:0},cap:1600,area:9,perimeter:12,points:9,
  warnings:[],missing:0,epsg:26915,edgeCount:8,valid:9};
const grid={source:[10,11,12,10,11,12,10,11,12],native:Array(9).fill(.25)};
test('Sheet uses measured heights, graphic scale, grid north and the selected cap',()=>{
  const svg=render(row,grid,values=>{
    assert.equal(values[0],10.25);
    assert.equal(values[8],12.25);
    return 'data:,';
  });
  assert.match(svg,/HI 40\.19/);
  assert.match(svg,/LO 33\.63/);
  assert.match(svg,/1,600 CAP/);
  assert.match(svg,/GRID/);
  assert.match(svg,/0\.25 ft contour interval/);
  assert.match(svg,/EPSG 26915/);
  assert.match(svg,/9\.84 in max/);
  assert.doesNotMatch(svg,/NaN|Infinity|undefined/);
  assert.match(svg,/>2 ft<\/text>/);
  const length=Number(svg.match(/M39 688v9h([0-9.]+)/)[1]);
  assert.ok(Math.abs(length-2*(1200/3937)*520/3)<1e-9);
});
test('No contour crosses a square with a missing corner and the parcel hole stays clipped',()=>{
  const g=structuredClone(grid);
  g.source[4]=null;
  const hole=[[1,1],[2,1],[2,2],[1,2],[1,1]];
  const svg=render({...row,holes:[hole],missing:1},g,a=>{assert.equal(a[4],null);return 'data:,'});
  assert.match(svg,/clipPath id="tract"><path d="M[^"]+ZM[^"]+Z" clip-rule="evenodd"/);
  assert.doesNotMatch(svg.split('</g>')[0],/stroke="#697e65"|stroke="#3c6153"/);
  assert.match(svg,/Missing source data/);
});
test('No model means no sheet. Flat terrain has one value and no artificial relief.',()=>{
  assert.equal(render(row,{...grid,native:null}),null);
  const svg=render(row,{source:Array(9).fill(0),native:Array(9).fill(0)},()=> 'data:,');
  assert.match(svg,/Z 0\.00/);
  assert.match(svg,/0\.00 ft relief/);
  assert.doesNotMatch(svg,/NaN|Infinity|undefined/);
});
