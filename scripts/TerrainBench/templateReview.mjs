import { readFileSync, writeFileSync, accessSync } from 'node:fs';
import { join } from 'node:path';

// Regenerate only the template panel, leaving the field dashboard and its refresh loop intact.
const root = process.argv[2];
const path = join(root, 'dashboard.html');
const rows = JSON.parse(readFileSync(join(root, 'template/pairs.json'), 'utf8'));
const notes = {
  'Low relief': 'Review the dense quarter-foot contours near the southeast corner.',
  'Partial coverage': 'The stepped eastern edge follows missing data. Keep the coverage notice visible.',
  'Concave': 'The narrow southern extension and reentrant corner remain visible.',
  'Steep': 'Index contours are heavier than the intermediate lines.',
  'Large': 'The drawn scale bar spans 200 feet.',
  'Narrow': 'Grid north stays up. The extra side margins preserve orientation.'
};
const escape = value => String(value).replaceAll('&', '&amp;').replaceAll('<', '&lt;').replaceAll('"', '&quot;');
function sheet(item, i) {
  for (const ext of ['pdf','png','rvt']) accessSync(join(root, item.file + '.' + ext));
  const file = escape(item.file);
  const title = i ? 'After · Site template' : 'Before · Blank project';
  return `<div style="min-width:0"><strong>${title}</strong> · ${item.kb.toLocaleString('en-US')} KiB
    <a href="${file}.pdf" target="_blank"><img loading="lazy" style="width:100%;height:auto;display:block" width="1360" height="880" alt="${title} sheet" src="${file}.png"></a>
    <a href="${file}.pdf">Full PDF</a> · <a href="${file}.rvt">Revit model</a>
    · ${item.families} families · ${item.types} types · ${item.warnings} warnings</div>`;
}
function comparison({code,label,pair}, i) {
  const issues = pair.flatMap(item => item.issues);
  const delta = pair[1].kb - pair[0].kb;
  return `<details ${i ? '' : 'open'} style="padding:12px 0;border-top:1px solid #d4ded6">
    <summary>${escape(label)} · SG-${escape(code)} · 1 in = ${pair[1].scale} ft · ${delta >= 0 ? '+' : ''}${delta} KiB</summary>
    <p>${escape(notes[label] ?? '')} ${pair[1].warnings ? 'Review the existing off-axis sketch warnings.' : ''}</p>
    <div style="display:grid;grid-template-columns:repeat(auto-fit,minmax(min(100%,420px),1fr));gap:14px">${pair.map(sheet).join('')}</div>
    <p class="${issues.length ? 'bad' : 'good'}">${issues.length ? escape(issues.join(', ')) : 'Reopened geometry and PDF checks passed'} · Maximum scale bar difference ${Math.max(...pair.map(item => item.barError)).toFixed(2)} px at 80 ppi</p>
  </details>`;
}
const panel = `<!--site-template--><section id="site-template">
<div class="row"><h2>Revit 2027 · Site template</h2><a href="template/SolidGround%20Site%20Plan.rte">Download the imperial template</a></div>
<p>${rows.length} matched sites · 17 × 11 in at actual size · Noncommercial review</p>
<p>The template stores the sheet layout, text styles and four views. The printed design stays consistent. Select a drawing for the full PDF.</p>
${rows.map(comparison).join('')}</section><!--/site-template-->`;
const html = readFileSync(path, 'utf8').replace(/<!--site-template-->[\s\S]*?<!--\/site-template-->/, '');
if (!html.includes('</header>')) throw Error('Missing dashboard header');
writeFileSync(path, html.replace('</header>', () => '</header>' + panel));
