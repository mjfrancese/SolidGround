import fs from 'node:fs';
import { createRequire } from 'node:module';
import { fromUrl } from '../../artifacts/field/node_modules/geotiff/dist-module/geotiff.js';
const dir = 'artifacts/ground/',
  out = dir + 'present/';
const read = (f) => JSON.parse(fs.readFileSync(dir + f));
const proj = createRequire(process.cwd() + '/' + dir + 'package.json')('proj4');
const dates = read('windows.json'),
  alts = new Map(read('alternates.json').map((p) => [p.id, p.url]));
fs.mkdirSync(out, { recursive: true });
const files = fs.readdirSync(dir + 'national');
async function inspect(p, url) {
  if (!url.startsWith('https://prd-tnm.s3.amazonaws.com/') || !url.endsWith('.tif'))
    return { reason: 'Unsupported tile' };
  let meta = dates[url];
  if (!meta) {
    const xml = url
      .replace('/TIFF/', '/metadata/')
      .replace('.tif', url.includes('USGS_one_meter_') ? '_meta.xml' : '.xml');
    const response = await fetch(xml, { signal: AbortSignal.timeout(15000) });
    if (!response.ok) throw Error('Metadata request');
    const text = (await response.text()).replace(/\s+/g, ' ');
    const begin = text.match(/<begdate>(\d{8})<\/begdate>/i)?.[1],
      end = text.match(/<enddate>(\d{8})<\/enddate>/i)?.[1];
    const vertical =
      /elevation values are in meters and are referenced to the North American Vertical Datum of 1988/i.test(
        text,
      )
        ? 'NAVD88 meters'
        : 'unconfirmed';
    meta = { begin, end, xml, vertical };
  }
  if (url === p.url) return { meta, x: p.x, y: p.y };
  const im = await (await fromUrl(url, { blockSize: 16384, allowFullFile: false })).getImage();
  const k = im.getGeoKeys(),
    [ox, oy] = im.getOrigin(),
    [dx, dy] = im.getResolution();
  if (
    k.ProjectedCSTypeGeoKey !== p.epsg ||
    k.ProjLinearUnitsGeoKey !== 9001 ||
    k.GTRasterTypeGeoKey !== 1 ||
    dx !== 1 ||
    dy !== -1
  )
    return { meta, reason: 'Grid mismatch' };
  const [u, v] = proj(
    '+proj=longlat +datum=NAD83',
    '+proj=utm +zone=' + (p.epsg - 26900) + ' +datum=NAD83 +units=m',
    [p.lon, p.lat],
  );
  const left = Math.round(u - ox - p.x),
    top = Math.round(oy - v - p.y),
    x = u - ox - left,
    y = oy - v - top;
  if (Math.max(Math.abs(x - p.x), Math.abs(y - p.y)) > 0.001) return { meta, reason: 'Grid offset' };
  if (left < 0 || top < 0 || left + 65 > im.getWidth() || top + 65 > im.getHeight())
    return { meta, reason: 'Tile edge' };
  const data = await im.readRasters({ window: [left, top, left + 65, top + 65], interleave: true });
  const values = Array.from(data, (z) =>
    Number.isFinite(z) && z !== im.getGDALNoData() && Math.abs(z) < 10000 ? z : null,
  );
  return { meta, x, y, values };
}
async function worker() {
  while (files.length) {
    const f = files.shift(),
      p = read('national/' + f);
    if (!p.values) continue;
    const today = new Date().toISOString().slice(0, 10);
    const prev = fs.existsSync(out + f) ? JSON.parse(fs.readFileSync(out + f)) : null;
    if (prev?.asOf === today && !prev.error && !prev.items.some((i) => i.failed)) continue;
    const params = new URLSearchParams({
      datasets: 'Digital Elevation Model (DEM) 1 meter',
      bbox: [p.lon - 0.00005, p.lat - 0.00005, p.lon + 0.00005, p.lat + 0.00005].join(','),
    });
    let items = [],
      error,
      unavailable = 0;
    try {
      const r = await fetch('https://tnmaccess.nationalmap.gov/api/v1/products?' + params, {
        signal: AbortSignal.timeout(16000),
      });
      if (!r.ok) throw Error();
      const page = await r.json();
      unavailable = Number(
        page.filteredOut?.match(
          /^(\d+) items have been removed because they don't have a download url/,
        )?.[1] ?? 0,
      );
      if (page.errors?.length || page.items.length + unavailable !== page.total) throw Error();
      items = page.items.map((a) => ({ url: a.downloadURL, published: a.publicationDate }));
    } catch {
      error = 'Incomplete catalog';
    }
    const rows = [];
    for (const url of new Set([p.url, alts.get(p.id), ...items.map((i) => i.url)].filter(Boolean))) {
      const hit = items.find((i) => i.url === url);
      let info;
      try {
        info = await inspect(p, url);
      } catch {
        info = { failed: true, reason: 'Read failed' };
      }
      rows.push({ url, listed: !!hit, published: hit?.published, ...info });
    }
    fs.writeFileSync(out + f, JSON.stringify({ asOf: today, id: p.id, error, unavailable, items: rows }));
  }
}
await Promise.all([worker(), worker(), worker()]);
