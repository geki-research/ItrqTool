using System.Globalization;
using System.Text;
using System.Text.Json;
using ItrqTool.Domain.Reporting;

namespace ItrqTool.Infrastructure.Reporting;

/// <summary>
/// Renders an identity check report (this year's empty template vs last year's) to one self-contained
/// HTML page: count cards, a filter, and tabs for flagged ids, unchanged ids, new and retired ids, and
/// unusable ids. Flagged entries show both wordings with word-level differences. The page is rendered in
/// JS from the embedded report JSON. The CSS/JS scaffold is this writer's own copy of the diff writers'
/// (duplicate-and-defer, see the diff-task-conventions skill).
/// </summary>
public sealed class HtmlIdentityCheckReportWriter : IHtmlIdentityCheckReportWriter
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public void WriteReport(HtmlIdentityCheckReportData data, string filePath)
    {
        var dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            Directory.CreateDirectory(dir);

        // The default encoder escapes <, > and &, so the JSON cannot close the script element.
        var json = JsonSerializer.Serialize(data, JsonOpts);
        File.WriteAllText(filePath, BuildHtml(data, json), Encoding.UTF8);
    }

    private static string BuildHtml(HtmlIdentityCheckReportData data, string embeddedJson)
    {
        var title = HtmlEncode(data.Title);
        var current = HtmlEncode(Path.GetFileName(data.CurrentWorkbookPath));
        var previous = HtmlEncode(Path.GetFileName(data.PreviousWorkbookPath));
        var generated = HtmlEncode(data.GeneratedAt.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture));
        var threshold = data.LookalikeThreshold.ToString("0.00", CultureInfo.InvariantCulture);

        return $$"""
<!DOCTYPE html>
<html lang="en">
<head>
<meta charset="UTF-8"/>
<meta name="viewport" content="width=device-width, initial-scale=1.0"/>
<title>{{title}}</title>
<style>
*, *::before, *::after { box-sizing: border-box; margin: 0; padding: 0; }
body { font-family: -apple-system, BlinkMacSystemFont, "Segoe UI", sans-serif; font-size: 14px; color: #1e293b; background: #f8fafc; padding: 24px; }
h1 { font-size: 22px; font-weight: 700; margin-bottom: 4px; }
.meta { color: #64748b; font-size: 13px; margin-bottom: 6px; }
.meta span { display: block; }
.problems { margin: 16px 0; padding: 12px 16px; border-radius: 8px; background: #fef2f2; border: 1px solid #fecaca; color: #991b1b; }
.problems h2 { font-size: 14px; margin-bottom: 6px; }
.problems li { margin-left: 18px; margin-top: 4px; }
.cards { display: flex; gap: 12px; margin: 20px 0; flex-wrap: wrap; }
.card { flex: 1; min-width: 120px; padding: 12px 16px; border-radius: 8px; border-left: 4px solid; background: #fff; box-shadow: 0 1px 3px rgba(0,0,0,.08); }
.card .count { font-size: 26px; font-weight: 700; line-height: 1; }
.card .label { font-size: 11px; color: #64748b; margin-top: 4px; text-transform: uppercase; letter-spacing: .04em; }
.card-conflict { border-color: #dc2626; } .card-conflict .count { color: #dc2626; }
.card-lookalike { border-color: #ea580c; } .card-lookalike .count { color: #ea580c; }
.card-changed { border-color: #d97706; } .card-changed .count { color: #d97706; }
.card-unusable { border-color: #7c3aed; } .card-unusable .count { color: #7c3aed; }
.card-quiet { border-color: #9ca3af; background: #f3f4f6; } .card-quiet .count { color: #374151; }
.search-bar { margin-bottom: 12px; }
.search-bar input { width: 100%; max-width: 400px; padding: 8px 12px; border: 1px solid #cbd5e1; border-radius: 6px; font-size: 14px; font-family: inherit; outline: none; }
.search-bar input:focus { border-color: #6366f1; box-shadow: 0 0 0 3px rgba(99,102,241,.15); }
.tabs { display: flex; gap: 4px; border-bottom: 2px solid #e2e8f0; margin-bottom: 16px; flex-wrap: wrap; }
.tab-btn { padding: 8px 16px; border: none; background: none; font-family: inherit; font-size: 14px; cursor: pointer; color: #64748b; border-bottom: 2px solid transparent; margin-bottom: -2px; }
.tab-btn:hover { color: #1e293b; }
.tab-btn.active { color: #4f46e5; border-bottom-color: #4f46e5; font-weight: 600; }
.tab-panel { display: none; }
.tab-panel.active { display: block; }
.entry { background: #fff; border-radius: 8px; box-shadow: 0 1px 3px rgba(0,0,0,.08); padding: 14px 16px; margin-bottom: 12px; border-left: 4px solid #d97706; }
.entry.kind-conflict { border-left-color: #dc2626; }
.entry.kind-new-id-lookalike { border-left-color: #ea580c; }
.entry-head { display: flex; gap: 8px; align-items: baseline; flex-wrap: wrap; margin-bottom: 6px; }
.entry-id { font-family: monospace; font-weight: 700; font-size: 14px; }
.entry-where { color: #64748b; font-size: 12px; }
.entry-summary { margin-bottom: 8px; }
.badge { display: inline-block; padding: 2px 8px; border-radius: 10px; font-size: 11px; font-weight: 600; text-transform: uppercase; letter-spacing: .03em; }
.badge-conflict { background: #fee2e2; color: #991b1b; }
.badge-new-id-lookalike { background: #ffedd5; color: #9a3412; }
.badge-wording-changed { background: #fef3c7; color: #92400e; }
.badge-level { background: #e0e7ff; color: #3730a3; }
.note { display: inline-block; padding: 2px 8px; margin: 0 4px 6px 0; border-radius: 4px; font-size: 12px; background: #f1f5f9; color: #334155; }
.compare { display: grid; grid-template-columns: repeat(auto-fit, minmax(260px, 1fr)); gap: 10px; }
.side { border: 1px solid #e2e8f0; border-radius: 6px; padding: 8px 10px; }
.side-label { font-size: 11px; font-weight: 600; color: #64748b; text-transform: uppercase; letter-spacing: .04em; margin-bottom: 4px; }
.side-text { white-space: pre-wrap; }
.side-detail { margin-top: 6px; padding-top: 6px; border-top: 1px dashed #e2e8f0; font-size: 12px; color: #475569; white-space: pre-wrap; }
.sim { font-weight: 600; }
.sim-green { color: #16a34a; } .sim-amber { color: #d97706; } .sim-red { color: #dc2626; }
.diff-del { background: #fee2e2; color: #991b1b; text-decoration: line-through; border-radius: 2px; padding: 0 2px; }
.diff-add { background: #dcfce7; color: #166534; border-radius: 2px; padding: 0 2px; }
.tbl-wrap { overflow-x: auto; background: #fff; border-radius: 8px; box-shadow: 0 1px 3px rgba(0,0,0,.08); margin-bottom: 20px; }
table { width: 100%; border-collapse: collapse; }
th { padding: 9px 12px; text-align: left; font-size: 12px; font-weight: 600; color: #475569; text-transform: uppercase; letter-spacing: .04em; border-bottom: 2px solid #e2e8f0; background: #f1f5f9; white-space: nowrap; }
td { padding: 8px 12px; border-bottom: 1px solid #e2e8f0; vertical-align: top; }
td.mono { font-family: monospace; white-space: nowrap; }
h3 { font-size: 15px; margin: 8px 0 8px; }
.no-data { color: #94a3b8; font-style: italic; padding: 16px 0; }
.em { color: #94a3b8; }
</style>
</head>
<body>
<h1>{{title}}</h1>
<div class="meta">
  <span>This year: {{current}} ({{HtmlEncode(data.CurrentStructure)}})</span>
  <span>Last year: {{previous}} ({{HtmlEncode(data.PreviousStructure)}})</span>
  <span>Lookalike threshold: {{threshold}}</span>
  <span>Generated: {{generated}}</span>
</div>
<div id="problems"></div>
<div class="cards" id="cards"></div>
<div class="search-bar"><input type="text" id="searchInput" placeholder="Filter by id, number, section or wording…" oninput="applyFilter()"/></div>
<div class="tabs" id="tabs"></div>
<div id="tab-flagged" class="tab-panel active"></div>
<div id="tab-unchanged" class="tab-panel"></div>
<div id="tab-newretired" class="tab-panel"></div>
<div id="tab-unusable" class="tab-panel"></div>
<script>
const REPORT_DATA = {{embeddedJson}};

function escPlain(s) {
  if (s == null) return '';
  return String(s).replace(/&/g,'&amp;').replace(/</g,'&lt;').replace(/>/g,'&gt;').replace(/"/g,'&quot;');
}
function esc(s) { return (s == null || s === '') ? '<span class="em">—</span>' : escPlain(s); }

// ── Word-level diff ──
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
      result.neu.unshift({type:'add', text: newTokens[j-1]}); j--;
    } else {
      result.old.unshift({type:'del', text: oldTokens[i-1]}); i--;
    }
  }
  return result;
}
function renderDiff(oldText, newText) {
  const d = diff(tokenize(oldText || ''), tokenize(newText || ''));
  const render = tokens => tokens.map(t => {
    const s = escPlain(t.text);
    if (t.type === 'del') return '<span class="diff-del">' + s + '</span>';
    if (t.type === 'add') return '<span class="diff-add">' + s + '</span>';
    return s;
  }).join(' ');
  return { oldHtml: render(d.old), newHtml: render(d.neu) };
}
function simHtml(score) {
  if (score == null) return '';
  const cls = score >= 0.80 ? 'sim-green' : score >= 0.60 ? 'sim-amber' : 'sim-red';
  const p = score * 100;
  const pct = (p < 100 && Math.round(p) >= 100) ? p.toFixed(1) : String(Math.round(p));   // never 100 % below 1
  return ' <span class="sim ' + cls + '">' + pct + '% similar</span>';
}

// ── Labels ──
const KIND_LABEL = {
  'conflict': 'Conflict', 'new-id-lookalike': 'New id, known wording', 'wording-changed': 'Wording changed',
  'not-comparable': 'Not comparable', 'new-id': 'New id', 'unchanged': 'Unchanged'
};
function where(item) {
  const parts = ['row ' + item.row];
  if (item.number) parts.push('no. ' + escPlain(item.number));
  if (item.section) parts.push(escPlain(item.section));
  return parts.join(' · ');
}
function levelBadge(e) {
  return e.level === 'answer'
    ? '<span class="badge badge-level">Answer of ' + escPlain(e.questionId) + '</span>' : '';
}
function side(label, item, html, score, detailHtml) {
  return '<div class="side"><div class="side-label">' + label + (item ? ' — ' + escPlain(item.id) + ', ' + where(item) : '') +
    simHtml(score) + '</div><div class="side-text">' + html + '</div>' +
    (detailHtml ? '<div class="side-detail">' + detailHtml + '</div>' : '') + '</div>';
}

// ── Flagged tab ──
function renderEntry(e) {
  let html = '<div class="entry kind-' + e.kind + '" data-filter="' + escPlain(filterText(e)) + '">';
  html += '<div class="entry-head"><span class="badge badge-' + e.kind + '">' + KIND_LABEL[e.kind] + '</span>' + levelBadge(e) +
          '<span class="entry-id">' + escPlain(e.current.id) + '</span><span class="entry-where">' + where(e.current) + '</span></div>';
  html += '<div class="entry-summary">' + escPlain(e.summary) + '</div>';
  e.notes.forEach(n => { html += '<span class="note">' + escPlain(n) + '</span>'; });
  html += '<div class="compare">';
  // Detail (GD: the answers' requested types) is diffed like the wording, against the same partner.
  const detail = (older, newer) => (older && older.detail != null && newer.detail != null) ? renderDiff(older.detail, newer.detail)
    : { oldHtml: older && older.detail ? escPlain(older.detail) : '', newHtml: newer.detail ? escPlain(newer.detail) : '' };
  if (e.sameId) {
    const d = renderDiff(e.sameId.wording, e.current.wording), dd = detail(e.sameId, e.current);
    html += side('Last year, same id', e.sameId, d.oldHtml, null, dd.oldHtml);
    html += side('This year', e.current, d.newHtml, e.sameIdScore, dd.newHtml);
  } else {
    html += side('This year', e.current, escPlain(e.current.wording), null, detail(null, e.current).newHtml);
  }
  e.candidates.forEach(c => {
    const d = renderDiff(c.wording, e.current.wording), dd = detail(c, e.current);
    html += side('Last year, matching wording', c, d.oldHtml, e.candidateScore, dd.oldHtml);
  });
  html += '</div></div>';
  return html;
}
function filterText(e) {
  const items = [e.current, e.sameId, e.closest].concat(e.candidates).filter(x => x);
  return items.map(i => [i.id, i.number, i.section, i.wording, i.detail || ''].join(' ')).join(' ') + ' ' + (e.questionId || '') + ' ' + e.summary;
}

// ── Tables ──
function table(headers, rows, emptyText) {
  if (rows.length === 0) return '<p class="no-data">' + emptyText + '</p>';
  return '<div class="tbl-wrap"><table><thead><tr>' + headers.map(h => '<th>' + h + '</th>').join('') +
    '</tr></thead><tbody>' + rows.join('') + '</tbody></table></div>';
}
function row(cells, filter) {
  return '<tr data-filter="' + escPlain(filter) + '">' + cells.join('') + '</tr>';
}
function idCell(level, questionId, id) {
  return '<td class="mono">' + (level === 'answer' ? escPlain(questionId) + ' › ' : '') + esc(id) + '</td>';
}

function render() {
  const d = REPORT_DATA;
  if (d.structureProblems.length > 0) {
    document.getElementById('problems').innerHTML = '<div class="problems"><h2>' +
      (d.halted ? 'The comparison stopped: the sheets do not match their structure files' : 'Structure problems') +
      '</h2><ul>' + d.structureProblems.map(p => '<li>' + escPlain(p) + '</li>').join('') + '</ul></div>';
  }

  const flagged = d.entries.filter(e => e.flagged);
  const count = k => d.entries.filter(e => e.kind === k).length;
  const cards = [
    ['card-conflict', count('conflict'), 'Conflicts'],
    ['card-lookalike', count('new-id-lookalike'), 'New id, known wording'],
    ['card-changed', count('wording-changed'), 'Wording changed'],
    ['card-unusable', d.unusable.length + count('not-comparable'), 'Unusable ids'],
    ['card-quiet', count('unchanged'), 'Unchanged'],
    ['card-quiet', count('new-id'), 'New ids'],
    ['card-quiet', d.retired.length, 'Retired ids'],
  ];
  document.getElementById('cards').innerHTML = cards.map(c =>
    '<div class="card ' + c[0] + '"><div class="count">' + c[1] + '</div><div class="label">' + c[2] + '</div></div>').join('');

  const tabs = [
    ['flagged', 'Flagged (' + flagged.length + ')'],
    ['unchanged', 'Unchanged (' + count('unchanged') + ')'],
    ['newretired', 'New and retired ids (' + (count('new-id') + d.retired.length) + ')'],
    ['unusable', 'Unusable ids (' + (d.unusable.length + count('not-comparable')) + ')'],
  ];
  document.getElementById('tabs').innerHTML = tabs.map((t, i) =>
    '<button class="tab-btn' + (i === 0 ? ' active' : '') + '" data-tab="' + t[0] + '" onclick="showTab(\'' + t[0] + '\')">' + t[1] + '</button>').join('');

  document.getElementById('tab-flagged').innerHTML = flagged.length === 0
    ? '<p class="no-data">' + (d.halted ? 'Not compared.' : 'No id needs review.') + '</p>'
    : flagged.map(renderEntry).join('');

  const unchanged = d.entries.filter(e => e.kind === 'unchanged').map(e => row([
    idCell(e.level, e.questionId, e.current.id), '<td>' + e.current.row + '</td>', '<td>' + esc(e.current.number) + '</td>',
    '<td>' + esc(e.current.section) + '</td>', '<td class="side-text">' + esc(e.current.wording) + '</td>'], filterText(e)));
  document.getElementById('tab-unchanged').innerHTML =
    table(['Id', 'Row', 'No.', 'Section', 'Wording'], unchanged, 'No unchanged ids.');

  const newIds = d.entries.filter(e => e.kind === 'new-id').map(e => row([
    idCell(e.level, e.questionId, e.current.id), '<td>' + e.current.row + '</td>', '<td class="side-text">' + esc(e.current.wording) + '</td>',
    '<td>' + (e.closest ? '<span class="mono">' + escPlain(e.closest.id) + '</span>' + simHtml(e.closestScore) + '<br>' + escPlain(e.closest.wording) : '<span class="em">—</span>') + '</td>'],
    filterText(e)));
  const retired = d.retired.map(r => row([
    idCell(r.level, r.questionId, r.previous.id), '<td>' + r.previous.row + '</td>', '<td class="side-text">' + esc(r.previous.wording) + '</td>',
    '<td>' + (r.claimedBy.length ? r.claimedBy.map(escPlain).join(', ') : '<span class="em">—</span>') + '</td>'],
    [r.previous.id, r.previous.wording, r.questionId || ''].join(' ')));
  document.getElementById('tab-newretired').innerHTML =
    '<h3>New ids this year</h3>' + table(['Id', 'Row', 'Wording', 'Closest question last year'], newIds, 'No new ids.') +
    '<h3>Retired ids (last year only)</h3>' + table(['Id', 'Row last year', 'Wording', 'Wording now used by'], retired, 'No retired ids.');

  const unusable = d.unusable.map(u => row([
    idCell(u.level, u.questionId, u.id), '<td>' + escPlain(u.template) + '</td>', '<td>' + u.row + '</td>', '<td>' + escPlain(u.reason) + '</td>'],
    [u.id || '', u.reason, u.questionId || ''].join(' ')))
    .concat(d.entries.filter(e => e.kind === 'not-comparable').map(e => row([
      idCell(e.level, e.questionId, e.current.id), '<td>this year</td>', '<td>' + e.current.row + '</td>', '<td>' + escPlain(e.summary) + '</td>'],
      filterText(e))));
  document.getElementById('tab-unusable').innerHTML =
    table(['Id', 'Template', 'Row', 'Reason'], unusable, 'All ids are usable.');
}

function showTab(name) {
  document.querySelectorAll('.tab-panel').forEach(p => p.classList.remove('active'));
  document.querySelectorAll('.tab-btn').forEach(b => b.classList.toggle('active', b.dataset.tab === name));
  document.getElementById('tab-' + name).classList.add('active');
  applyFilter();
}
function applyFilter() {
  const q = document.getElementById('searchInput').value.toLowerCase();
  document.querySelectorAll('[data-filter]').forEach(el => {
    el.style.display = (!q || el.dataset.filter.toLowerCase().includes(q)) ? '' : 'none';
  });
}

render();
</script>
</body>
</html>
""";
    }

    private static string HtmlEncode(string s) =>
        s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
}
