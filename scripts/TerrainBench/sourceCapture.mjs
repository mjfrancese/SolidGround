// Offline analysis uses sourceTrials.mjs. Run this acquisition explicitly from the repository root.
import fs from 'node:fs';
import { createRequire } from 'node:module';
import { fromUrl } from '../../artifacts/field/node_modules/geotiff/dist-module/geotiff.js';
process.chdir('artifacts/ground');
const require = createRequire(process.cwd() + '/package.json'),
  proj = require('proj4');
const read = (f) => JSON.parse(fs.readFileSync(f));
async function tiles() {
  const read = (f) => JSON.parse(fs.readFileSync(f)),
    todo = fs
      .readdirSync('national')
      .map((f) => read('national/' + f))
      .filter((p) => p.values && p.collection !== p.url.split('/').at(-3));
  let found = [],
    attempted = todo.length;
  async function worker() {
    while (todo.length) {
      const p = todo.shift(),
        tile = p.url.match(/x\d+y\d+/)?.[0];
      if (!tile) continue;
      for (let stem of ['USGS_1M_' + (p.epsg - 26900) + '_', 'USGS_one_meter_']) {
        let url =
          'https://prd-tnm.s3.amazonaws.com/StagedProducts/Elevation/1m/Projects/' +
          p.collection +
          '/TIFF/' +
          stem +
          tile +
          '_' +
          p.collection +
          '.tif';
        try {
          let r = await fetch(url, { method: 'HEAD', signal: AbortSignal.timeout(8000) });
          if (!r.ok) continue;
          const im = await (await fromUrl(url, { allowFullFile: false })).getImage(),
            k = im.getGeoKeys(),
            [x, y] = im.getOrigin(),
            [dx, dy] = im.getResolution();
          if (
            k.ProjectedCSTypeGeoKey !== p.epsg ||
            dx !== 1 ||
            dy !== -1 ||
            k.GTRasterTypeGeoKey !== 1 ||
            k.ProjLinearUnitsGeoKey !== 9001
          )
            continue;
          const original = await (await fromUrl(p.url, { allowFullFile: false })).getImage(),
            [ox, oy] = original.getOrigin();
          if (Math.abs(ox - x) > 0.001 || Math.abs(oy - y) > 0.001) continue;
          const [u, v] = proj('+proj=utm +datum=NAD83 +zone=' + (p.epsg - 26900)).forward([p.lon, p.lat]);
          let i = Math.floor(u - x - 0.5),
            j = Math.floor(y - v - 0.5),
            z = Array.from(await im.readRasters({ window: [i, j, i + 2, j + 2], interleave: true }));
          if (z.length === 4 && z.every((n) => Number.isFinite(n) && n !== im.getGDALNoData()))
            found.push({ id: p.id, url, z, u: u - x - 0.5 - i, v: y - v - 0.5 - j });
          break;
        } catch {
          console.warn('Tile request failed', p.id);
        }
      }
    }
  }
  await Promise.all([worker(), worker()]);
  console.log(attempted, found.length);
  fs.writeFileSync('alternates.json', JSON.stringify(found));
}
async function clouds() {
  let prefix = '',
    a = [];
  do {
    let t = await (
      await fetch('https://usgs-lidar-public.s3.amazonaws.com/?list-type=2&delimiter=/' + prefix)
    ).text();
    a.push(...[...t.matchAll(/<CommonPrefixes><Prefix>(.*?)\/<\/Prefix>/g)].map((m) => m[1]));
    let next = t.match(/<NextContinuationToken>(.*?)<\//);
    prefix = next ? '&continuation-token=' + encodeURIComponent(next[1]) : '';
  } while (prefix);

  const e = a;
  const rows = fs
    .readdirSync('national')
    .map((f) => read('national/' + f))
    .filter((p) => p.values);
  const base = 'https://usgs-lidar-public.s3.amazonaws.com/';
  const norm = (v) =>
    v
      .replace(/^USGS_LPC_/, '')
      .replace(/_LAS_\d{4}$/, '')
      .replace(/_\d+_(20\d\d)/, '_$1')
      .replace(/_[A-Z]\d\d(_DRRA)?$/, '')
      .toLowerCase();

  const paths = {};
  for (let p of rows) {
    const name = p.url.split('/').at(-3);
    for (const n of e.filter((n) => norm(n) === norm(name))) (paths[n] ??= []).push(p);
  }
  console.log(Object.keys(paths).length);
  let todo = Object.keys(paths),
    ok = [];
  async function worker() {
    while (todo.length) {
      let name = todo.shift();
      try {
        let h = await (await fetch(base + name + '/ept.json')).json();
        for (let p of paths[name]) {
          let [x, y] = proj('EPSG:3857').forward([p.lon, p.lat]),
            b = h.boundsConforming;
          if (h.srs.horizontal == 3857 && x >= b[0] && y >= b[1] && x < b[3] && y < b[4])
            ok.push({ id: p.id, name, x, y, b: h.bounds, span: h.span });
        }
      } catch {
        console.warn('Metadata unavailable', name);
      }
    }
  }
  await Promise.all([worker(), worker()]);
  console.log(ok.length);
  fs.writeFileSync('overlap.json', JSON.stringify(ok.sort((a, b) => a.id - b.id)));
}
async function extract() {
  const base = 'https://usgs-lidar-public.s3.amazonaws.com/';
  const seen = new Set(),
    counts = {},
    tasks = read('overlap.json').filter((a) => {
      const p = read('national/' + a.id + '.json');
      if (p.collection !== p.url.split('/').at(-3) || seen.has(p.project)) return false;
      const k = p.cover + (p.project % 5 === 0 ? 'test' : 'train');
      if ((counts[k] || 0) >= (k.endsWith('test') ? 4 : 8)) return false;
      counts[k] = (counts[k] || 0) + 1;
      seen.add(p.project);
      return true;
    });
  console.log(counts);
  fs.mkdirSync('returns', { recursive: true });

  const lib = await require('laz-perf').create();
  for (const a of tasks) {
    let file = 'returns/' + a.id + '.json';
    if (fs.existsSync(file)) continue;
    let p = read('national/' + a.id + '.json'),
      scale = Math.cos((p.lat * Math.PI) / 180),
      root = base + a.name + '/',
      points = [],
      nodes = 0;
    async function tree(k) {
      const data = await (
        await fetch(root + 'ept-hierarchy/' + k + '.json', { signal: AbortSignal.timeout(15000) })
      ).json();
      for (let [key, n] of Object.entries(data)) {
        const [d, x, y, z] = key.split('-').map(Number),
          w = (a.b[3] - a.b[0]) / 2 ** d;
        if (
          Math.abs(a.x - a.b[0] - (x + 0.5) * w) > w / 2 + 5 / scale ||
          Math.abs(a.y - a.b[1] - (y + 0.5) * w) > w / 2 + 5 / scale
        )
          continue;
        if (n === -1) {
          await tree(key);
          continue;
        }
        let r = await fetch(root + 'ept-data/' + key + '.laz', { signal: AbortSignal.timeout(25000) });
        if (!r.ok) throw Error(r.status);
        let b = Buffer.from(await r.arrayBuffer()),
          src = lib._malloc(b.length),
          reader = new lib.LASZip();
        lib.HEAPU8.set(b, src);
        reader.open(src, b.length);
        let len = reader.getPointLength(),
          ptr = lib._malloc(len),
          fmt = reader.getPointFormat(),
          v = Buffer.from(lib.HEAPU8.buffer, ptr, len);
        try {
          if (reader.getCount() !== n) throw Error('count');
          let sx = b.readDoubleLE(131),
            sy = b.readDoubleLE(139),
            sz = b.readDoubleLE(147),
            ox = b.readDoubleLE(155),
            oy = b.readDoubleLE(163),
            oz = b.readDoubleLE(171);
          for (let i = 0; i < n; i++) {
            reader.getPoint(ptr);
            if (fmt >= 6 ? v[16] !== 2 || v[15] & 4 : (v[15] & 159) !== 2) continue;
            let dx = (ox + v.readInt32LE(0) * sx - a.x) * scale,
              dy = (oy + v.readInt32LE(4) * sy - a.y) * scale;
            if (Math.hypot(dx, dy) <= 5) points.push([dx, dy, oz + v.readInt32LE(8) * sz]);
          }
          nodes++;
        } finally {
          reader.delete();
          lib._free(src);
          lib._free(ptr);
        }
      }
    }
    try {
      await tree('0-0-0-0');
      fs.writeFileSync(file, JSON.stringify({ id: a.id, name: a.name, points, nodes }));
      console.log(a.id, nodes, points.length, points[0]?.[2], p.z);
    } catch (e) {
      console.log(a.id, e.message);
    }
  }
}
if (process.argv[2] === 'tiles') await tiles();
else if (process.argv[2] === 'lidar') {
  await clouds();
  await extract();
} else throw Error('Choose tiles or lidar');
