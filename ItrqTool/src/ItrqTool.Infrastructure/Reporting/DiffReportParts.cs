namespace ItrqTool.Infrastructure.Reporting;

/// <summary>
/// CSS and JavaScript the two question diff reports share: text and cell diffs, the notes above the tabs, and
/// the filters. A report page defines <c>REPORT_DATA</c>, <c>cellChangesOf(changedQuestion)</c> and
/// <c>cellsOf(question)</c> next to it.
/// </summary>
internal static class DiffReportParts
{
    public const string Css = """
/* Notes above the tabs */
.notes { margin-bottom: 16px; font-size: 13px; }
.notes:empty { display: none; }
.note-box { background: #fff; border: 1px solid #e2e8f0; border-left: 4px solid #6366f1; border-radius: 6px; padding: 10px 14px; margin-bottom: 8px; }
.note-box.note-uncovered { border-left-color: #94a3b8; }
.note-box h2 { font-size: 13px; font-weight: 600; margin-bottom: 4px; }
.note-box ul { margin-left: 18px; }

/* Filter by kind of change */
.kind-bar { display: flex; flex-wrap: wrap; gap: 6px; align-items: center; margin-bottom: 12px; font-size: 13px; color: #64748b; }
.kind-btn { border: 1px solid #cbd5e1; background: #fff; border-radius: 14px; padding: 4px 12px; font: inherit; color: #1e293b; cursor: pointer; }
.kind-btn:hover { border-color: #6366f1; }
.kind-btn[aria-pressed="true"] { background: #4f46e5; border-color: #4f46e5; color: #fff; }
.kind-btn:disabled { opacity: .45; cursor: default; }

/* Compared cells */
.cell-line { padding: 1px 0; font-size: 12px; }
.cell-coord { font-weight: 600; color: #6366f1; font-size: 11px; }
.cell-role { color: #64748b; font-size: 11px; }
.cell-dv { color: #6b21a8; font-size: 11px; }
.cell-cf { color: #9d174d; font-size: 11px; }
.cell-diff { width: 100%; border-collapse: collapse; margin: 2px 0; font-size: 12px; }
.cell-diff th { padding: 4px 8px; font-size: 10px; background: #f1f5f9; }
.cell-diff td { padding: 4px 8px; border-bottom: 1px solid #eef2f7; vertical-align: top; }
.badge-cells { background: #ede9fe; color: #5b21b6; }
.badge-expl  { background: #ffe4e6; color: #9f1239; }
.badge-sec   { background: #dbeafe; color: #1e40af; }
.sec-moved   { color: #1e40af; font-weight: 600; }
""";

    public const string Js = """
// ── Helpers ───────────────────────────────────────────────────────────────────
function escPlain(s) {
  if (s == null) return '';
  return s.replace(/&/g,'&amp;').replace(/</g,'&lt;').replace(/>/g,'&gt;');
}

function esc(s) {
  return s ? escPlain(s) : '<span class="em">—</span>';
}

// ── Text diff ─────────────────────────────────────────────────────────────────
function tokenize(text) { return text.split(/\s+/).filter(t => t.length > 0); }

function lcs(a, b) {
  const m = a.length, n = b.length;
  const dp = Array.from({length: m+1}, () => new Array(n+1).fill(0));
  for (let i = 1; i <= m; i++)
    for (let j = 1; j <= n; j++)
      dp[i][j] = a[i-1] === b[j-1] ? dp[i-1][j-1] + 1 : Math.max(dp[i-1][j], dp[i][j-1]);
  return dp;
}

function diff(oldTokens, newTokens) {
  const dp = lcs(oldTokens, newTokens);
  const result = {old: [], neu: []};
  let i = oldTokens.length, j = newTokens.length;
  while (i > 0 || j > 0) {
    if (i > 0 && j > 0 && oldTokens[i-1] === newTokens[j-1]) {
      result.old.unshift({type:'eq', text: oldTokens[i-1]});
      result.neu.unshift({type:'eq', text: newTokens[j-1]});
      i--; j--;
    } else if (j > 0 && (i === 0 || dp[i][j-1] >= dp[i-1][j])) {
      result.neu.unshift({type:'add', text: newTokens[j-1]});
      j--;
    } else {
      result.old.unshift({type:'del', text: oldTokens[i-1]});
      i--;
    }
  }
  return result;
}

// Characters nobody can see, made visible in a changed piece of text.
function showInvisible(s) {
  return s.replace(/ /g, '·').replace(/\u00a0/g, '⍽').replace(/\t/g, '⇥').replace(/\n/g, '↵')
    .replace(/[\u00ad\u1680\u2000-\u200f\u2028\u2029\u202f\u205f\u2060\u3000\ufeff]/g,
      c => '[U+' + c.charCodeAt(0).toString(16).toUpperCase().padStart(4, '0') + ']');
}

// Word by word. When the words are the same and only the spacing differs, the spaces are compared and shown.
function renderDiff(oldText, newText) {
  const o = (oldText || '').replace(/\r\n?/g, '\n');
  const n = (newText || '').replace(/\r\n?/g, '\n');
  let oldTok = tokenize(o), newTok = tokenize(n), separator = ' ';
  if (o !== n && oldTok.join(' ') === newTok.join(' ')) {
    oldTok = o.match(/\s+|\S+/g) || [];
    newTok = n.match(/\s+|\S+/g) || [];
    separator = '';
  }
  const d = diff(oldTok, newTok);
  const renderTokens = tokens =>
    tokens.map(t => {
      if (t.type === 'del') return '<span class="diff-del">' + escPlain(showInvisible(t.text)) + '</span>';
      if (t.type === 'add') return '<span class="diff-add">' + escPlain(showInvisible(t.text)) + '</span>';
      return escPlain(t.text);
    }).join(separator);
  return { oldHtml: renderTokens(d.old), newHtml: renderTokens(d.neu) };
}

function simClass(score) {
  if (score >= 0.80) return 'sim-green';
  if (score >= 0.60) return 'sim-amber';
  return 'sim-red';
}

function renderSimCell(score, secondBest) {
  const pct = Math.round(score * 100) + '%';
  const cls = simClass(score);
  let html = '<span class="sim-cell"><span class="sim-primary ' + cls + '">' + pct + '</span>';
  if (secondBest != null) {
    const secondPct = Math.round(secondBest * 100) + '%';
    html += '<span class="sim-secondary">' + secondPct + '</span>';
    if ((score - secondBest) < 0.10) {
      html += '<span class="badge badge-ambiguous">~</span>';
    }
  }
  html += '</span>';
  return html;
}

// ── Compared cells ────────────────────────────────────────────────────────────
function renderCellList(q) {
  const lines = cellsOf(q).map(c => {
    let s = '<div class="cell-line"><span class="cell-coord">' + escPlain(c.address) + '</span> ' +
      '<span class="cell-role">' + escPlain(c.role) + '</span> ' + escPlain(c.text);
    if (c.dvDisplay && c.dvDisplay !== '—') s += ' <span class="cell-dv">' + escPlain(c.dvDisplay) + '</span>';
    if (c.cfDisplay && c.cfDisplay !== '—') s += ' <span class="cell-cf">CF: ' + escPlain(c.cfDisplay) + '</span>';
    return s + '</div>';
  });
  return lines.length ? lines.join('') : '<span class="em">—</span>';
}

function renderCellChangeRow(ch) {
  const from = ch.previousAddress, to = ch.currentAddress;
  let coordCell = '<span class="cell-coord">' +
    escPlain(from != null && to != null && from !== to ? from + ' → ' + to : (to != null ? to : from)) +
    '</span> <span class="cell-role">' + escPlain(ch.role) + '</span>';
  let labelCell;
  if (ch.oldText == null) {
    coordCell += ' <span class="status-badge status-badge-added">new</span>';
    labelCell = ch.newText ? '<span class="diff-add">' + escPlain(ch.newText) + '</span>' : '<span class="em">blank</span>';
  } else if (ch.newText == null) {
    coordCell += ' <span class="status-badge status-badge-removed">gone</span>';
    labelCell = ch.oldText ? '<span class="diff-del">' + escPlain(ch.oldText) + '</span>' : '<span class="em">blank</span>';
  } else if (ch.textChanged) {
    const d = renderDiff(ch.oldText, ch.newText);
    labelCell = (d.oldHtml || '<span class="em">blank</span>') + ' → ' + (d.newHtml || '<span class="em">blank</span>');
  } else {
    labelCell = '<span class="cell-unchanged">' + escPlain(ch.oldText) + '</span>';
  }
  const dvCell = ch.dvChanged ? (esc(ch.oldDvDisplay) + ' → ' + esc(ch.newDvDisplay)) : '<span class="cell-unchanged">—</span>';
  const cfCell = ch.cfChanged ? (esc(ch.oldCfDisplay) + ' → ' + esc(ch.newCfDisplay)) : '<span class="cell-unchanged">—</span>';
  return '<tr><td>' + coordCell + '</td><td>' + labelCell + '</td><td>' + dvCell + '</td><td>' + cfCell + '</td></tr>';
}

function renderCellChanges(c) {
  const rows = cellChangesOf(c).map(renderCellChangeRow);
  if (!rows.length) return '<span class="cell-unchanged">no cell changes</span>';
  return '<table class="cell-diff"><thead><tr><th>Cell</th><th>Text (old → new)</th><th>DV</th><th>CF</th></tr></thead><tbody>' +
    rows.join('') + '</tbody></table>';
}

// ── Sections ──────────────────────────────────────────────────────────────────
// A name that is null in the data is the same in both years.
function renderHeaderName(oldName, newName, moved) {
  if (newName == null) return esc(oldName);
  return '<span' + (moved ? ' class="sec-moved"' : '') + '>' + esc(oldName) + ' → ' + esc(newName) + '</span>';
}

// ── Kinds of change: badges and filter ────────────────────────────────────────
const KINDS = [
  { key: 'text',    badge: 'T',  cls: 'badge-text',  label: 'Question text' },
  { key: 'number',  badge: '#',  cls: 'badge-num',   label: 'Number' },
  { key: 'expl',    badge: 'E',  cls: 'badge-expl',  label: 'Requested explanation' },
  { key: 'cell',    badge: 'C',  cls: 'badge-cells', label: 'Other cell text' },
  { key: 'dv',      badge: 'DV', cls: 'badge-dv',    label: 'Data validation' },
  { key: 'cf',      badge: 'CF', cls: 'badge-cf',    label: 'Conditional format' },
  { key: 'section', badge: 'S',  cls: 'badge-sec',   label: 'Moved to another section' }
];
const activeKinds = new Set();

function kindsOf(c) {
  const kinds = new Set();
  if (c.textChanged) kinds.add('text');
  if (c.numberChanged) kinds.add('number');
  if (c.explanationChanged) kinds.add('expl');
  if (c.sectionChanged || c.chapterChanged) kinds.add('section');
  const kindOfRole = { 'Question text': 'text', 'Number': 'number', 'Requested explanation': 'expl' };
  cellChangesOf(c).forEach(ch => {
    if (ch.textChanged) kinds.add(kindOfRole[ch.role] || 'cell');
    if (ch.dvChanged) kinds.add('dv');
    if (ch.cfChanged) kinds.add('cf');
  });
  return KINDS.filter(k => kinds.has(k.key));
}

function renderBadges(c) {
  return kindsOf(c).map(k => '<span class="badge ' + k.cls + '" title="' + k.label + '">' + k.badge + '</span>').join('')
    || '<span class="em">—</span>';
}

function renderKindBar() {
  const counts = {};
  REPORT_DATA.changed.forEach(c => kindsOf(c).forEach(k => { counts[k.key] = (counts[k.key] || 0) + 1; }));
  document.getElementById('kindBar').innerHTML = 'Show only: ' + KINDS.map(k =>
    '<button type="button" class="kind-btn" aria-pressed="false" data-kind="' + k.key + '"' +
    (counts[k.key] ? '' : ' disabled') + ' onclick="toggleKind(this)">' + k.label + ' (' + (counts[k.key] || 0) + ')</button>').join('') +
    '<span id="kindShown"></span>';
}

function toggleKind(button) {
  const kind = button.getAttribute('data-kind');
  const on = !activeKinds.has(kind);
  if (on) activeKinds.add(kind); else activeKinds.delete(kind);
  button.setAttribute('aria-pressed', on ? 'true' : 'false');
  applyFilter();
}

// ── Notes above the tabs ──────────────────────────────────────────────────────
function renderNotes() {
  const renames = REPORT_DATA.renames || [], notices = REPORT_DATA.notices || [];
  let html = '';
  if (renames.length)
    html += '<div class="note-box"><h2>Renamed</h2><ul>' + renames.map(r => {
      const d = renderDiff(r.oldName, r.newName);
      return '<li>' + escPlain(r.kind) + ': ' + (d.oldHtml || esc('')) + ' → ' + (d.newHtml || esc('')) +
        ' (' + r.questions + (r.questions === 1 ? ' question' : ' questions') + ')</li>';
    }).join('') + '</ul></div>';
  if (notices.length)
    html += '<div class="note-box note-uncovered"><h2>Not covered by this comparison</h2><ul>' +
      notices.map(n => '<li>' + escPlain(n) + '</li>').join('') + '</ul></div>';
  document.getElementById('notes').innerHTML = html;
}

// ── Search / filter ───────────────────────────────────────────────────────────
function applyFilter() {
  const q = (document.getElementById('searchInput').value || '').toLowerCase().trim();
  const tbodyId = {
    added:            'tbody-added',
    removed:          'tbody-removed',
    changed:          'tbody-changed',
    unchanged:        'tbody-unchanged',
    'current-sheet':  'tbody-current-sheet',
    'previous-sheet': 'tbody-previous-sheet'
  }[currentTab];
  const tbody = document.getElementById(tbodyId);
  if (!tbody) return;
  let shown = 0;
  Array.from(tbody.rows).forEach(row => {
    // Detail rows: visibility is managed in lockstep with their parent entry row.
    if (row.classList.contains('sheet-entry-detail')) return;
    // Colspan-only rows (separators, no-data placeholders): always visible.
    if (row.cells.length === 1 && row.cells[0].colSpan > 1) { row.style.display = ''; return; }
    // Regular data row: filter by concatenated text, and in the Changed tab by kind of change.
    const text = Array.from(row.cells).map(c => c.textContent).join(' ').toLowerCase();
    const kinds = (row.getAttribute('data-kinds') || '').split(' ');
    const visible = (!q || text.includes(q)) &&
      (currentTab !== 'changed' || !activeKinds.size || kinds.some(k => activeKinds.has(k)));
    row.style.display = visible ? '' : 'none';
    if (visible) shown++;
    // For sheet entry rows, sync the corresponding detail row.
    if (row.classList.contains('sheet-entry-row')) {
      const detailId = row.getAttribute('data-detail-id');
      if (detailId) {
        const detail = document.getElementById(detailId);
        if (detail) {
          detail.style.display = (!visible) ? 'none' : (row.classList.contains('expanded') ? '' : 'none');
        }
      }
    }
  });
  if (currentTab === 'changed')
    document.getElementById('kindShown').textContent =
      (q || activeKinds.size) ? shown + ' of ' + REPORT_DATA.changed.length + ' shown' : '';
}

function toggleDetail(rowId, detailId) {
  const row = document.getElementById(rowId);
  const detail = document.getElementById(detailId);
  if (!row || !detail) return;
  const expanded = row.classList.toggle('expanded');
  detail.style.display = expanded ? '' : 'none';
}
""";
}
