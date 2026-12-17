import fs from 'node:fs';
import { createRequire } from 'node:module';
import { fromUrl } from '../../artifacts/field/node_modules/geotiff/dist-module/geotiff.js';

const root = 'artifacts/ground/',
  dir = root + 'cover/';
fs.mkdirSync(dir, { recursive: true });
const proj = createRequire(process.cwd() + '/' + root + 'package.json')('proj4');
const files = fs.readdirSync(root + 'national');
const groups = new Map();
for (const f of files) {
  const p = JSON.parse(fs.readFileSync(root + 'national/' + f));
  if (!p.values) continue;
  const zone = Math.floor((p.lon + 180) / 6) + 1;
  const sourceZone = p.epsg - 26900;
  const tile = String(zone).padStart(2, '0') + 'CDEFGHJKLMNPQRSTUVWX'[Math.floor((p.lat + 80) / 8)];
  const [x, y] = proj('+proj=utm +zone=' + zone + ' +datum=WGS84').forward([p.lon, p.lat]);
  // Use pixel centers inside the original 65 m square. Coordinates in
  // the study run east and south from its upper left corner.
  const west = x - p.x,
    north = y + p.y;
  const path = dir + f;
  const cached = fs.existsSync(path) ? JSON.parse(fs.readFileSync(path)) : null;
  const row = cached?.tile === tile ? cached : { id: p.id, tile, west, north, years: {} };
  // Some DEMs extend across UTM boundaries. Project the actual grid
  // centers to the land cover zone instead of assuming parallel axes.
  if (zone !== sourceZone && !row.samples) {
    const utm = (z) => '+proj=utm +zone=' + z + ' +datum=WGS84';
    const transform = proj(utm(sourceZone), utm(zone));
    const [east, n] = proj(utm(sourceZone)).forward([p.lon, p.lat]);
    const toCover = (u, v) => transform.forward([east - p.x + u, n + p.y - v]);
    const corners = [
      [0, 0],
      [65, 0],
      [0, 65],
      [65, 65],
    ].map(([u, v]) => toCover(u, v));
    row.extent = [
      Math.min(...corners.map((c) => c[0])),
      Math.max(...corners.map((c) => c[1])),
      Math.max(...corners.map((c) => c[0])),
      Math.min(...corners.map((c) => c[1])),
    ];
    row.project = {
      toCover,
      inside: (u, v) => {
        const [a, b] = transform.inverse([u, v]);
        return a >= east - p.x && a < east - p.x + 65 && b <= n + p.y && b > n + p.y - 65;
      },
    };
  }
  if (row.west !== west || row.north !== north || row.tile !== tile) throw Error('Window changed');
  for (let year = 2017; year <= 2025; year++) {
    if (row.years[year]) continue;
    const key = tile + '_' + year;
    if (!groups.has(key)) groups.set(key, []);
    groups.get(key).push({ row, path, year });
  }
}
const jobs = [...groups];
async function worker() {
  while (jobs.length) {
    const [key, targets] = jobs.shift();
    try {
      const im = await (
        await fromUrl('https://io-10m-annual-lulc.s3.amazonaws.com/' + key + '.tif', {
          blockSize: 32768,
          allowFullFile: false,
          cacheSize: 24,
        })
      ).getImage();
      const [ox, oy] = im.getOrigin(),
        [dx, dy] = im.getResolution(),
        k = im.getGeoKeys();
      if (
        dx !== 10 ||
        dy !== -10 ||
        k.ProjectedCSTypeGeoKey !== 32600 + Number(key.slice(0, 2)) ||
        k.GTRasterTypeGeoKey !== 1
      )
        throw Error('Unexpected grid');
      for (const { row, path, year } of targets) {
        const [west, north, east, south] = row.extent ?? [row.west, row.north, row.west + 65, row.north - 65];
        const left = Math.ceil((west - ox) / 10 - 0.5),
          top = Math.ceil((oy - north) / 10 - 0.5);
        const x = ox + 10 * left + 5 - row.west,
          y = row.north - oy + 10 * top + 5;
        const w = Math.ceil((east - ox) / 10 - 0.5) - left,
          h = Math.ceil((oy - south) / 10 - 0.5) - top;
        if (left < 0 || top < 0 || left + w > im.getWidth() || top + h > im.getHeight()) continue;
        const data = await im.readRasters({ window: [left, top, left + w, top + h], interleave: true });
        if (
          row.w &&
          (row.w !== w || row.h !== h || Math.abs(row.x - x) > 0.001 || Math.abs(row.y - y) > 0.001)
        )
          throw Error('Unaligned annual grids');
        Object.assign(row, { w, h, x, y });
        if (row.project) {
          const x0 = ox + left * 10,
            y0 = oy - top * 10;
          row.mask = Array.from(data, (_, i) =>
            row.project.inside(x0 + 10 * (i % w) + 5, y0 - 10 * Math.floor(i / w) - 5),
          );
          row.samples = Array.from(data, () => []);
          for (let j = 0; j < 4225; j++) {
            const [a, b] = row.project.toCover((j % 65) + 0.5, Math.floor(j / 65) + 0.5);
            const col = Math.floor((a - x0) / 10),
              r = Math.floor((y0 - b) / 10);
            if (col >= 0 && col < w && r >= 0 && r < h) row.samples[r * w + col].push(j);
          }
          delete row.project;
        }
        row.years[year] = Array.from(data, (v, i) => (row.mask && !row.mask[i] ? 0 : v));
        fs.writeFileSync(path, JSON.stringify(row));
      }
    } catch (e) {
      console.log(key, e.message.slice(0, 65));
    }
  }
}
await Promise.all(Array.from({ length: 4 }, worker));
console.log('Annual tiles checked', groups.size);
