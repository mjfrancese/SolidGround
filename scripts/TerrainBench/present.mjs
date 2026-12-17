import { sample } from './propertySurvey.mjs';
import { day } from './selection.mjs';
import { groundStats } from './ground.mjs';

// A collection interval bounds the possible date at a site. Publication
// dates and checkpoint heights are deliberately absent from the ranking.
export function choosePresent(items, asOf, review) {
  const limit = day(asOf.replaceAll('-', ''));
  const candidates = items.map((item, index) => {
    const { begin, end, vertical } = item.meta ?? {};
    const start = day(begin),
      finish = day(end);
    const reason =
      item.reason ||
      (!item.listed
        ? 'Outside current catalog'
        : vertical !== 'NAVD88 meters'
          ? 'Unconfirmed vertical reference'
          : limit == null || start == null || finish == null || start > finish || finish > limit
            ? 'Unconfirmed dates'
            : item.missing
              ? 'Incomplete window'
              : null);
    return { ...item, index, start, finish, reason };
  });
  const valid = candidates.filter((c) => !c.reason);
  const newestStart = Math.max(...valid.map((c) => c.start));
  const possible = valid.filter((c) => c.finish >= newestStart);
  const pick = possible.length === 1 ? possible[0] : null;
  const status =
    review ||
    (!pick
      ? valid.length
        ? 'Overlapping dates'
        : 'No complete candidate'
      : valid.length === 1
        ? 'Only complete source'
        : pick.index === 0
          ? 'Original is newer'
          : 'Newer source');
  return {
    status,
    eligible: valid.length,
    selected: review ? null : (pick?.index ?? null),
    contenders: possible.map((c) => c.index),
    candidates,
  };
}

export function assessWindow(p, capture, priorUrl, review) {
  if (p.id !== capture.id || p.url !== capture.items[0].url) throw Error('Window identity mismatch');
  const grids = capture.items.map((item) => (item.url === p.url ? p.values : item.values));
  const items = capture.items.map(({ values, ...item }, i) => {
    const grid = grids[i];
    if (!item.reason && grid?.length !== 65 * 65) throw Error('Incomplete grid read');
    const missing = grid?.filter((z) => !Number.isFinite(z)).length;
    return { ...item, missing };
  });
  const result = choosePresent(
    items,
    capture.asOf,
    review || capture.error || (items.some((c) => c.failed) ? 'Candidate read failed' : null),
  );
  const { selected, candidates } = result;
  const prior = candidates.findIndex((c) => c.url === priorUrl);
  const chosen = candidates[selected];
  const baseline = candidates[prior];
  const gain =
    chosen && baseline && !baseline.reason && selected !== prior ? chosen.start - baseline.finish : null;
  // Compare to the previous choice when switching, otherwise to the most
  // recently started other complete source. Positive values mean higher.
  const reference = chosen ?? candidates[0];
  const other =
    chosen && gain != null
      ? baseline
      : candidates.filter((c) => !c.reason && c !== reference).sort((a, b) => b.start - a.start)[0];
  let comparison = null;
  if (other && !reference.reason) {
    const diff = grids[reference.index].map((v, i) => (v - grids[other.index][i]) / 0.0254);
    const stats = groundStats(diff);
    const peak = diff.findIndex((d) => Math.abs(d) === stats.worst);
    comparison = {
      from: other.index,
      to: reference.index,
      peak,
      stats,
      pixels: diff.map((d) => Math.round(100 * d)).join(','),
    };
  }
  // Evaluate only after selection, on the unchanged survey coordinate.
  let evaluation = null;
  if (gain > 0 && p.date) {
    const [m, d, y] = p.date.split('/');
    const surveyDay = day(y + m.padStart(2, '0') + d.padStart(2, '0'));
    const residual = (c) => (sample(grids[c.index], c.x - 0.5, c.y - 0.5, 65, 65) - p.z) / 0.0254;
    evaluation = {
      before: residual(baseline),
      after: residual(chosen),
      timing:
        surveyDay == null
          ? 'Unknown'
          : surveyDay > chosen.finish
            ? 'After both'
            : surveyDay < chosen.start
              ? 'Before newer'
              : 'During newer',
    };
  }
  return {
    ...result,
    prior,
    gain,
    comparison,
    evaluation,
    unavailable: capture.unavailable ?? 0,
    asOf: capture.asOf,
  };
}
