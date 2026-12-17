// Screen annual land cover only. Ground heights and selection decisions are
// never inputs to the classification, and no class is converted to a height.
const usable = (v) => [1, 2, 4, 5, 7, 8, 11].includes(v);
const target = (v) => v === 7 || v === 8;

export function transitions(grid, first, last) {
  const { years, w, h } = grid;
  const changes = [];
  let compared = 0;
  for (let i = 0; i < w * h; i++) {
    const start = years[first]?.[i],
      end = years[last]?.[i];
    if (!usable(start) || !usable(end)) continue;
    compared++;
    if (!target(end) || start === end) continue;
    let since = last;
    while (since > first && years[since - 1]?.[i] === end) since--;
    const repeated = since < last;
    const prior = years[since - 1]?.[i];
    const established = since >= first + 2 && usable(prior) && years[since - 2]?.[i] === prior;
    changes.push({ i, start, end, since, repeated, established });
  }
  const byCell = new Map(changes.map((c) => [c.i, c]));
  for (const c of changes) {
    const col = c.i % w;
    c.neighbors = [c.i - w, c.i + w, col > 0 ? c.i - 1 : -1, col < w - 1 ? c.i + 1 : -1].filter(
      (i) => byCell.get(i)?.end === c.end && byCell.get(i).repeated,
    ).length;
    c.adjacent = c.neighbors > 0;
  }
  return { compared, changes };
}

export function screen(grid, collectionEnd, last = 2025) {
  if (!collectionEnd) return { status: 'Unresolved terrain' };
  const first = Math.max(2017, Number(collectionEnd.slice(0, 4)) + 1);
  if (first >= last) return { status: 'Too few later years' };
  if (!grid?.years[first] || !grid.years[last]) return { status: 'Missing annual coverage' };
  const { compared, changes } = transitions(grid, first, last);
  if (!compared) return { status: 'Missing annual coverage' };
  const repeated = changes.filter((c) => c.repeated);
  const status = repeated.some((c) => c.neighbors >= 2)
    ? 'Persistent patch'
    : repeated.some((c) => c.adjacent)
      ? 'Persistent cluster'
      : repeated.length
        ? 'Persistent cell'
        : changes.length
          ? 'Recent signal'
          : 'No mapped signal';
  return {
    status,
    first,
    last,
    compared,
    changes,
    w: grid.w,
    h: grid.h,
    total: grid.mask?.filter(Boolean).length ?? grid.w * grid.h,
    initial: grid.years[first],
    final: grid.years[last],
    previous: grid.years[last - 1],
  };
}

// Evaluate the same cells in the next year, using no future labels to
// nominate them. Repeated years at one site are not independent surveys.
export function persistence(grids, first = 2017, through = 2024, from = first + 1) {
  const stages = [
    'Any transition',
    'Two final years',
    'Adjacent repeat',
    'Stable before and after',
    'Three years at center',
    'Two repeating neighbors',
    'Three repeating neighbors',
  ];
  const rows = stages.map((name) => ({ name, n: 0, retained: 0, sites: new Set() }));
  for (const g of grids) {
    for (let y = from; y <= through; y++) {
      const { changes } = transitions(g, first, y);
      for (const c of changes) {
        const next = g.years[y + 1]?.[c.i];
        if (!usable(next)) continue;
        const passes = [
          true,
          c.repeated,
          c.repeated && c.adjacent,
          c.repeated && c.adjacent && c.established,
          c.adjacent && y - c.since >= 2,
          c.repeated && c.neighbors >= 2,
          c.repeated && c.neighbors >= 3,
        ];
        passes.forEach((ok, j) => {
          if (!ok) return;
          rows[j].n++;
          rows[j].retained += Number(next === c.end);
          rows[j].sites.add(g.id);
        });
      }
    }
  }
  return rows.map((r) => ({ ...r, sites: r.sites.size }));
}

export function repeatTerrain(grid, present) {
  const diff = present.comparison;
  if (!diff || present.selected == null) return null;
  const earlier = present.candidates[diff.from].meta.end;
  const later = present.candidates[diff.to].meta.begin;
  const first = Math.max(2017, Number(earlier.slice(0, 4)) + 1);
  const last = Math.min(2025, Number(later.slice(0, 4)) - 1);
  if (first >= last || !grid.years[first] || !grid.years[last]) return null;
  const pixels = diff.pixels.split(',').map(Number);
  const { changes } = transitions(grid, first, last);
  const median = (a) => {
    a.sort((x, y) => x - y);
    return (a[Math.floor(a.length / 2)] + a[Math.floor((a.length - 1) / 2)]) / 2;
  };
  const signal = [],
    other = [],
    cluster = [];
  const byCell = new Map(changes.map((c) => [c.i, c]));
  for (let i = 0; i < grid.w * grid.h; i++) {
    if (!usable(grid.years[first][i]) || !usable(grid.years[last][i])) continue;
    const x = grid.x + 10 * (i % grid.w),
      y = grid.y + 10 * Math.floor(i / grid.w);
    const samples = [];
    if (grid.samples) samples.push(...grid.samples[i].map((j) => Math.abs(pixels[j]) / 100));
    else
      for (let row = Math.max(0, Math.ceil(y - 5 - 0.5)); row < Math.min(65, Math.ceil(y + 5 - 0.5)); row++)
        for (let col = Math.max(0, Math.ceil(x - 5 - 0.5)); col < Math.min(65, Math.ceil(x + 5 - 0.5)); col++)
          samples.push(Math.abs(pixels[row * 65 + col]) / 100);
    if (byCell.has(i)) {
      const height = median(samples);
      signal.push(height);
      if (byCell.get(i).repeated && byCell.get(i).adjacent) cluster.push(height);
    } else if (grid.years[first][i] === grid.years[last][i]) other.push(median(samples));
  }
  return { first, last, signal, other, cluster };
}
