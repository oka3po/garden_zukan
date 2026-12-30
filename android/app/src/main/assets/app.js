// 画面。データはアプリの中（plants・base・設定）に置き、家の Wi-Fi でパソコンと合わせる
'use strict';
const $ = id => document.getElementById(id);
/** 要素を作る: h('button.main', { onclick }, '文字', 子…) */
function h(tag, props, ...kids) {
  const [name, ...cls] = tag.split('.'), e = document.createElement(name);
  if (cls.length) e.className = cls.join(' ');
  if (props && (typeof props !== 'object' || props.nodeType || Array.isArray(props))) { kids.unshift(props); props = null; }
  for (const k in props || {}) if (k in e) e[k] = props[k]; else e.setAttribute(k, props[k]);
  e.append(...kids.flat().filter(x => x != null && x !== false && x !== ''));
  return e;
}
// ------------------------------------------------------------ 端末の機能（Java 側）
const calls = new Map(); let callNo = 0;
window._done = (id, ok, value) => { const c = calls.get(id); calls.delete(id); if (c) ok ? c[0](value) : c[1](new Error(value)); };
const ask = (name, ...args) => new Promise((ok, ng) => { const id = 'c' + (++callNo); calls.set(id, [ok, ng]); Native[name](id, ...args); });

// ------------------------------------------------------------ データ
let db = { plants: [], base: {}, pending: [], pc: null, genres: Core.GENRES, winterMin: -5, maps: [], last: '' };
let files = new Set(), covers = new Set(), broken = false;
const pad = n => String(n).padStart(2, '0');
const day = d => d.getFullYear() + '-' + pad(d.getMonth() + 1) + '-' + pad(d.getDate());
const today = () => day(new Date());
const byId = id => db.plants.find(p => p.id === id);
const title = p => p.name + (p.cultivar ? '「' + p.cultivar + '」' : '');
const hex = n => Array.from(crypto.getRandomValues(new Uint8Array(n / 2)), b => b.toString(16).padStart(2, '0')).join('');
function save() {
  try { if (!broken && Native.save(JSON.stringify(db))) return true; } catch { }
  show('保存できませんでした。スマホの空き容量を確かめてください', true); return false;
}
const newPlant = o => Object.assign({
  id: hex(32), name: '', cultivar: '', genre: '', catalog: '', source: '手動', sourceDetail: 'Android アプリ', shop: '', url: '', purchased: '', price: '', location: '', note: '', photos: [], heat: 0, cold: null,
  added: new Date().toISOString(), status: '', statusDate: '', statusNote: '', purchases: [], bloomPhotos: [], blooms: [], logs: [], mapX: -1, mapY: -1, mapId: '', mapSize: 1 }, o);
const lastLog = (p, kind) => (p.logs || []).filter(l => l.kind === kind).map(l => l.date).sort().pop() || '';
const place = p => p.location || (p.mapId && (db.maps.find(m => m.id === p.mapId) || {}).name) || '';
const heatOf = p => p.heat > 0 ? p.heat : (Core.entryOf(p) || {}).heat || 0;
const coldOf = p => { if (p.cold != null) return p.cold; const e = Core.entryOf(p); return e ? e.cold : null; };
const photoDay = rel => { const m = /(\d{4})(\d\d)(\d\d)_\d{6}[^/]*$/.exec(rel); return m ? m[1] + '-' + m[2] + '-' + m[3] : ''; };
function ago(d) {
  if (!d) return '';
  const n = Math.round((new Date(today()) - new Date(d)) / 864e5);
  return n === 0 ? '今日' : n === 1 ? '昨日' : n > 0 && n < 60 ? n + ' 日前' : d.replace(/-/g, '/');
}

let msgTimer = 0;
function show(text, err) { const m = $('msg'); m.textContent = text; m.className = err ? 'err' : ''; m.hidden = false; clearTimeout(msgTimer); msgTimer = setTimeout(() => m.hidden = true, err ? 7000 : 3000); }

// ------------------------------------------------------------ 写真
function shrink(file, max) {
  return new Promise((ok, ng) => {
    const u = URL.createObjectURL(file), img = new Image();
    img.onload = () => {
      const s = Math.min(1, max / Math.max(img.width, img.height)), c = document.createElement('canvas');
      c.width = Math.max(1, Math.round(img.width * s)); c.height = Math.max(1, Math.round(img.height * s));
      c.getContext('2d').drawImage(img, 0, 0, c.width, c.height); URL.revokeObjectURL(u);
      ok(c.toDataURL('image/jpeg', .85).split(',')[1]); c.width = c.height = 0;
    };
    img.onerror = () => { URL.revokeObjectURL(u); ng(new Error('画像を読めませんでした')); };
    img.src = u;
  });
}
/** 撮った日時（写真の撮影情報 → ファイルの日時） */
async function takenAt(file) {
  try {
    const s = new TextDecoder('latin1').decode(await file.slice(0, 131072).arrayBuffer());
    const all = s.match(/(20\d\d):(\d\d):(\d\d) (\d\d):(\d\d):(\d\d)\0/g);
    if (s.includes('Exif') && all) { const m = all.sort()[0].match(/\d+/g).map(Number), d = new Date(m[0], m[1] - 1, m[2], m[3], m[4], m[5]); if (d <= Date.now() + 864e5) return d; }
  } catch { }
  return new Date(file.lastModified || Date.now());
}
function keepPhoto(p, base64, when) {
  const rel = p.id + '/' + day(when).replace(/-/g, '') + '_' + pad(when.getHours()) + pad(when.getMinutes()) + pad(when.getSeconds()) + '_' + hex(6) + '.jpg';
  if (!Native.savePhoto(rel, base64)) throw new Error('写真を保存できませんでした。スマホの空き容量を確かめてください');
  files.add(rel); p.photos = [...p.photos, rel]; db.pending.push(rel);
}
const own = p => (p.photos || []).find(r => files.has(r));
const cover = p => own(p) ? 'photos/' + own(p) : covers.has(p.id) ? 'covers/' + p.id : '';
let onFiles = null;
function choose(id, fn) { onFiles = fn; $(id).value = ''; $(id).click(); }
$('shot').onchange = $('pick').onchange = e => { const f = [...e.target.files]; if (f.length && onFiles) onFiles(f); };

// ------------------------------------------------------------ 画面の切り替え
const TABS = [['list', '🌿', '植物'], ['add', '＋', '登録'], ['sync', '⇄', '同期']];
let tab = 'list', overs = [];
function go(t) { tab = t; overs = []; draw(); $('view').scrollTop = 0; }
function draw() {
  $('nav').replaceChildren(...TABS.map(([k, i, n]) => h('button', { className: k === tab ? 'on' : '', onclick: () => go(k) }, h('span', i), n)));
  $('view').replaceChildren(...{ list: listView, add: addView, sync: syncView }[tab]());
  drawOver();
}
function drawOver(keep) {
  const o = $('over'), top = overs[overs.length - 1], y = o.scrollTop;
  o.hidden = !top;
  o.replaceChildren(...top ? top() : []);
  o.scrollTop = keep ? y : 0;
}
function open(fn) { overs.push(fn); drawOver(); }
function back() { if (overs.length) { overs.pop(); overs.length ? drawOver() : draw(); return true; } if (tab !== 'list') { go('list'); return true; } return false; }
window._back = back;
const head = (text, ...right) => h('div.head', h('button', { onclick: back, 'aria-label': '戻る' }, '←'), h('b', text), ...right);

// ------------------------------------------------------------ 一覧
const filt = { q: '', kind: '', value: '', sort: '名前順' };
const SORTS = ['名前順', '水やりが古い順', '登録が新しい順', '場所順'];
const month = () => new Date().getMonth() + 1;
const risky = p => { const c = coldOf(p); return c != null && c > db.winterMin; };
const QUICK = [['bloom', '今月咲く', p => ((Core.entryOf(p) || {}).flowers || []).includes(month())], ['cold', '冬越しに注意', risky], ['heat', '夏越しに注意', p => heatOf(p) >= 1 && heatOf(p) <= 2], ['dry', '今日まだ水やりなし', p => lastLog(p, '水やり') !== today()], ['gone', '枯れた・手放した', null]];
function shown() {
  const q = Core.normalize(filt.q), quick = QUICK.find(x => x[0] === filt.kind);
  const list = db.plants.filter(p => (filt.kind === 'gone' ? !!p.status : !p.status || q) && (!quick || !quick[2] || quick[2](p)) &&
    (filt.kind !== 'genre' || p.genre === filt.value) && (filt.kind !== 'place' || place(p) === filt.value) &&
    (!q || Core.normalize([p.name, p.cultivar, p.genre, place(p), p.shop, p.note].join(' ')).includes(q)));
  const col = new Intl.Collator('ja').compare, name = (a, b) => col(a.name, b.name) || col(a.cultivar, b.cultivar);
  return list.sort({ '名前順': name, '水やりが古い順': (a, b) => col(lastLog(a, '水やり'), lastLog(b, '水やり')) || name(a, b), '登録が新しい順': (a, b) => new Date(b.added) - new Date(a.added), '場所順': (a, b) => col(place(a) || '\uffff', place(b) || '\uffff') || name(a, b) }[filt.sort]);
}
function counts(f) { const m = new Map(); for (const p of db.plants) if (!p.status && f(p)) m.set(f(p), (m.get(f(p)) || 0) + 1); return m; }
function listView() {
  if (!db.plants.length) return [h('div.empty', h('p', 'まだ植物がありません'), h('p.sub', 'パソコンのデータを受け取るか、ここで登録を始めてください。'),
    h('div.row.wrap', { style: 'justify-content:center;margin-top:16px' }, h('button.main', { onclick: () => go('sync') }, 'パソコンとつなぐ'), h('button', { onclick: () => go('add') }, '植物を登録')))];
  const rows = h('div'), info = h('div.row'), fill = () => {
    const list = shown(), todo = list.filter(p => !p.status && lastLog(p, '水やり') !== today());
    info.replaceChildren(h('span.sub.grow', list.length + ' 種類'), ...filt.kind === 'place' && todo.length > 1 ? [h('button', { onclick: () => { log(todo, '水やり'); draw(); } }, '💧 ' + todo.length + ' 件まとめて')] : []);
    rows.replaceChildren(...list.length ? list.map(row) : [h('div.empty', '当てはまる植物がありません')]);
  };
  const chip = (kind, value, label, n) => { const on = filt.kind === kind && filt.value === value; return h('button', { className: on ? 'on' : '', onclick: () => { filt.kind = on ? '' : kind; filt.value = on ? '' : value; draw(); } }, label, n ? h('small', n) : null); };
  const g = counts(p => p.genre), l = counts(place);
  fill();
  return [
    h('div.row', h('input.grow', { type: 'search', value: filt.q, placeholder: '名前・品種・場所・メモでさがす', 'aria-label': 'さがす', oninput: e => { filt.q = e.target.value; fill(); } }),
      h('select', { style: 'width:8.5em', 'aria-label': '並び順', onchange: e => { filt.sort = e.target.value; fill(); } }, SORTS.map(s => h('option', { selected: s === filt.sort }, s)))),
    h('div.chips', QUICK.map(x => chip(x[0], '', x[1]))),
    h('div.chips', db.genres.filter(x => g.has(x)).map(x => chip('genre', x, x, g.get(x)))),
    l.size ? h('div.chips', [...l].sort((a, b) => b[1] - a[1]).map(([x, n]) => chip('place', x, '📍' + x, n))) : '',
    info, rows].filter(Boolean);
}
function row(p) {
  const c = cover(p), w = lastLog(p, '水やり'), wet = w === today();
  return h('div.plant' + (p.status ? '.off' : ''), { onclick: () => open(() => detail(p.id)) },
    h('div.th', c ? h('img', { src: c, loading: 'lazy', alt: '' }) : '🌱'),
    h('div', h('div.nm', p.name, p.cultivar ? h('em', p.cultivar) : null), h('div.meta', [p.status, place(p), w ? '💧 ' + ago(w) : ''].filter(Boolean).join(' · '))),
    p.status ? h('span') : h('button.act' + (wet ? '.done' : ''), { 'aria-label': title(p) + ' に水やり', onclick: e => { e.stopPropagation(); log([p], '水やり'); e.currentTarget.closest('.plant').replaceWith(row(p)); } }, '💧'));
}
function log(list, kind) {
  let n = 0;
  for (const p of list) {
    if (kind === '咲いた') { if (!p.blooms.includes(today())) { p.blooms = [...p.blooms, today()].sort(); n++; } }
    else if (!p.logs.some(l => l.kind === kind && l.date === today())) { p.logs = [...p.logs, { date: today(), kind, note: '' }]; n++; }
  }
  if (!n) return show('今日の' + kind + 'は記録済みです');
  if (save()) show((list.length === 1 ? title(list[0]) : n + ' 件') + 'の' + (kind === '咲いた' ? '開花' : kind) + 'を記録しました');
}

// ------------------------------------------------------------ 詳細
function detail(id) {
  const p = byId(id);
  if (!p) return [head('植物が見つかりません'), h('p.sub', '同期でほかの植物とまとめられたか、パソコンで消されました。')];
  const e = Core.entryOf(p), care = Core.care[(e || p).genre] || Core.care[p.genre], m = month(), again = () => drawOver(true);
  const mine = new Set([...p.blooms, ...(p.bloomPhotos || []).map(photoDay)].filter(Boolean).map(d => +d.slice(5, 7)));
  const rel = Core.tasks.filter(t => (e && t.target === e.key || t.byGenre && t.target === p.genre) && (t.inFlower ? e && e.flowers.includes(m) : t.months.includes(m)));
  const dl = rows => h('dl', rows.filter(r => r[1]).flatMap(r => [h('dt', r[0]), h('dd', r[1])]));
  const cold = coldOf(p), heat = heatOf(p), pics = (p.photos || []).filter(r => files.has(r)), wait = (p.photos || []).length - pics.length;
  const act = (icon, label, kind, done) => h('button.grow' + (done ? '.act.done' : ''), { style: 'width:auto;font-size:15px;padding:9px 4px', onclick: () => { log([p], kind); again(); } }, icon + ' ' + label);
  const logs = [...p.logs.map(l => ({ d: l.date, t: l.kind + (l.note ? '　' + l.note : ''), del: () => p.logs = p.logs.filter(x => x !== l) })), ...p.blooms.map(b => ({ d: b, t: '✿ 咲いた', del: () => p.blooms = p.blooms.filter(x => x !== b) }))].sort((a, b) => a.d < b.d ? 1 : -1);
  return [head(p.name, h('button', { onclick: () => open(() => edit(id)) }, '編集')),
    h('h1', p.name, p.cultivar ? h('div', { style: 'font-weight:400' }, p.cultivar) : null),
    h('p.sub', [p.genre, place(p), p.status && p.status + (p.statusDate ? '（' + p.statusDate + '）' : '')].filter(Boolean).join(' · ')),
    pics.length ? h('div.photos', pics.map(r => h('img', { src: 'photos/' + r, loading: 'lazy', alt: photoDay(r) + ' の写真', onclick: () => open(() => photoView(id, r)) }))) : cover(p) ? h('div.photos', h('img', { src: cover(p), alt: '' })) : '',
    wait ? h('p.sub', 'まだ届いていない写真が ' + wait + ' 枚あります（同期すると届きます）') : '',
    h('div.row', { style: 'margin-top:12px' }, act('💧', '水やり', '水やり', lastLog(p, '水やり') === today()), act('🌱', '肥料', '肥料', lastLog(p, '肥料') === today()), act('✿', '咲いた', '咲いた', p.blooms.includes(today()))),
    h('div.row', { style: 'margin-top:8px' }, h('button.grow', { onclick: () => choose('shot', f => addPhotos(id, f)) }, '📷 写真を撮る'), h('button.grow', { onclick: () => choose('pick', f => addPhotos(id, f)) }, '🖼 写真から選ぶ')),
    rel.length ? h('div', h('h2', m + ' 月の作業'), rel.map(t => h('p', h('b', t.kind + '　'), t.text))) : '',
    h('h2', '花の時期'), h('div.months', Array.from({ length: 12 }, (_, i) => i + 1).map(i => h('i' + (e && e.flowers.includes(i) ? '.f' : '') + (i === m ? '.now' : ''), i + (mine.has(i) ? '✿' : '')))),
    mine.size ? h('p.sub', '✿ は自分の庭で咲いた月') : '',
    h('h2', '図鑑'), e ? '' : h('p.sub', 'この植物は図鑑にありません。'),
    risky(p) ? h('p.warn', '❄ お住まいの地域の最低気温（' + Core.temp(db.winterMin) + '）より寒さに弱い植物です。') : '',
    dl([['耐寒性', cold == null ? '' : Core.COLD[Core.coldLevel(cold)] + '（' + Core.temp(cold) + '）'], ['耐暑性', heat ? Core.HEAT[heat] : ''], ...e ? [['日当たり', e.sun], ['水やり', e.water], ['高さ', e.height], ['性質', e.kind], ['学名', e.scientific], ['科', e.family]] : []]),
    e && e.description ? h('p', e.description) : '', e && e.tips ? h('p', h('b', 'こつ　'), e.tips) : '',
    care ? h('details', h('summary', { style: 'padding:10px 0;color:var(--accent)' }, '育て方をくわしく'), dl([['植え付け', care.planting], ['水やり', care.water], ['肥料', care.fertilizer], ['剪定', care.pruning], ['病害虫', care.pests]])) : '',
    h('h2', 'わたしの記録'), dl([['購入', Sync.allPurchases(p).map(x => [x.date, x.shop, x.price].filter(Boolean).join('　')).filter(Boolean).join('\n')], ['メモ', p.note]]),
    logs.length ? h('div.logs', logs.slice(0, 60).map(l => h('div.row', h('span.sub', { style: 'width:6.2em' }, l.d.replace(/-/g, '/')), h('span.grow', l.t), h('button', { 'aria-label': 'この記録を消す', onclick: () => { if (confirm(l.d + ' の記録を消しますか？')) { l.del(); save(); again(); } } }, '✕')))) : h('p.sub', '水やりなどの記録はまだありません。'),
  ].filter(Boolean);
}
async function addPhotos(id, list) {
  let n = 0;
  try { for (const f of list) { const when = await takenAt(f), b = await shrink(f, 2400), p = byId(id); if (!p) break; keepPhoto(p, b, when); n++; } } catch (e) { show(e.message, true); }
  if (n && save()) { show('写真を ' + n + ' 枚入れました'); drawOver(true); }
}
function photoView(id, rel) {
  const p = byId(id); if (!p) return [head('写真')];
  const fix = fn => { fn(); save(); back(); };
  return [head(photoDay(rel).replace(/-/g, '/')), h('img', { src: 'photos/' + rel, style: 'width:100%;border-radius:12px', alt: '' }),
    h('div.row.wrap', { style: 'margin-top:12px' }, h('button', { onclick: () => fix(() => p.photos = [rel, ...p.photos.filter(x => x !== rel)]) }, '表紙にする'),
      h('button', { onclick: () => fix(() => p.bloomPhotos = p.bloomPhotos.includes(rel) ? p.bloomPhotos.filter(x => x !== rel) : [...p.bloomPhotos, rel]) }, p.bloomPhotos.includes(rel) ? '✿ 開花の印を外す' : '✿ 開花の写真にする'),
      h('button.danger', { onclick: () => { if (confirm('この写真を外しますか？')) fix(() => { p.photos = p.photos.filter(x => x !== rel); p.bloomPhotos = p.bloomPhotos.filter(x => x !== rel); db.pending = db.pending.filter(x => x !== rel); }); } }, '写真を外す'))];
}
function edit(id) {
  const p = byId(id); if (!p) return [head('編集')];
  const v = {}, was0 = Sync.clone(p), F = (k, label, props) => { const i = h('input', Object.assign({ value: p[k] || '' }, props)); v[k] = i; return h('label', h('span', label), i); };
  const gs = Core.distinct([...db.genres, p.genre].filter(Boolean)), area = h('textarea', { rows: 4, value: p.note || '' }); v.note = area;
  v.genre = h('select', gs.map(g => h('option', { selected: g === p.genre }, g))); v.status = h('select', ['', '枯れた', '手放した'].map(s => h('option', { value: s, selected: s === p.status }, s || '育てている')));
  return [head('編集', h('button', { style: 'color:var(--accent);font-weight:700', onclick: () => {
    if (!v.name.value.trim()) { show('植物名を入れてください', true); return v.name.focus(); }
    const was = p.status;
    for (const k in v) if ((was0[k] || '') !== v[k].value) p[k] = k === 'note' ? v[k].value : v[k].value.trim();
    if (p.status !== was) p.statusDate = p.status ? today() : '';
    if (save()) { show('保存しました'); back(); }
  } }, '保存')),
    F('name', '植物名'), F('cultivar', '品種名'), h('label', h('span', 'ジャンル'), v.genre), F('location', '植えている場所'),
    h('div.chips.wrap', [...counts(x => x.location)].sort((a, b) => b[1] - a[1]).slice(0, 8).map(([x]) => h('button', { onclick: () => v.location.value = x }, x))),
    F('purchased', '購入日', { type: 'date', value: p.purchased || '' }), F('shop', 'お店'), F('price', '価格'), h('label', h('span', '状態'), v.status), h('label', h('span', 'メモ'), area),
    h('p', { style: 'margin-top:28px' }, h('button.danger', { onclick: () => { if (confirm('「' + title(p) + '」を消しますか？ 次に同期すると、パソコンからも消えます。')) { db.plants = db.plants.filter(x => x.id !== id); save(); overs = []; draw(); show('消しました'); } } }, 'この植物を消す'))];
}

// ------------------------------------------------------------ 登録
let items = [], lastName = '', reading = false;
const queue = [], setup = { location: '', shop: '' };
function addView() {
  const hits = h('div.chips.wrap'), box = h('div'), btn = h('button.main', { onclick: commit }), foot = h('div.foot', btn);
  const word = h('input', { type: 'search', placeholder: '品種名や植物名（例: アイスバーグ）', 'aria-label': '品種名や植物名', maxLength: 60, autocomplete: 'off', oninput: () => {
    hits.replaceChildren(...Core.findCultivar(word.value, db.plants, db.genres, lastName).map(x => h('button', { onclick: () => {
      lastName = x.name; word.value = ''; hits.replaceChildren(); word.focus();
      if (items.some(i => i.name === x.name && i.cultivar === x.cultivar)) return show('もう下の一覧に入っています');
      push({ name: x.name, cultivar: x.cultivar, genre: x.genre, catalog: x.catalog });
    } }, x.name + (x.cultivar ? '「' + x.cultivar + '」' : ''), x.owned || x.guess ? h('small', x.owned ? '登録済み' : 'として') : null)));
  } });
  addView.count = () => {
    const n = items.filter(ready).length, w = items.filter(i => i.state === 'wait').length;
    foot.hidden = !items.length; btn.disabled = !n || w > 0; btn.textContent = w ? '読み取り中…（残り ' + w + ' 枚）' : n ? n + ' 件を登録する' : '登録する';
  };
  const push = o => { const it = Object.assign({ on: true, name: '', cultivar: '', genre: db.genres[db.genres.length - 1], catalog: '' }, o); items.push(it); box.append(itemView(it)); addView.count(); return it; };
  const tags = fs => { fs.forEach(f => queue.push(push({ file: f, url: URL.createObjectURL(f), state: 'wait' }))); show(fs.length > 1 ? fs.length + ' 枚を読んでいます…' : '読んでいます。続けて次の名札を撮れます'); work(); };
  box.append(...items.map(itemView)); addView.count();
  const common = (k, label, vals) => h('label', h('span', label), h('input', { value: setup[k], oninput: e => setup[k] = e.target.value, placeholder: vals.slice(0, 3).join('・') }));
  return [h('h1', '植物を登録'), word, hits,
    h('div.row', h('button.grow', { onclick: async () => {
      try { const text = await ask('speech'); if (!text) return; const got = Core.fromSpoken(text, db.genres); if (!got.length) return show('植物名を聞き取れませんでした: ' + text, true); got.forEach(c => push(Object.assign(c, { on: !dupOf(c) }))); show('「' + text + '」'); }
      catch (e) { show(e.message, true); }
    } }, '🎤 話す'), h('button.grow', { onclick: () => choose('shot', tags) }, '📷 名札を撮る')),
    h('button', { style: 'width:100%;margin-top:8px', onclick: () => choose('pick', tags) }, '🖼 名札の写真をまとめて選ぶ'),
    h('p.sub', '話すときは「アジサイのアナベルと、バラのアイスバーグ」のように、いくつでも続けられます。名札は 1 枚に 1 つ、大きく写してください。'),
    h('details', { open: !!(setup.location || setup.shop) }, h('summary', { style: 'padding:8px 0;color:var(--accent)' }, '場所とお店をまとめて入れる'), h('p.sub', 'これから登録する植物すべてに入ります。'), common('location', '植えている場所', [...counts(p => p.location).keys()]), common('shop', 'お店', [...counts(p => p.shop).keys()])),
    box, foot];
}
const ready = i => i.on && !i.state && i.name.trim() !== '';
const dupOf = i => i.name ? db.plants.find(p => Core.dupKey(p.name, p.cultivar) === Core.dupKey(i.name, i.cultivar)) : null;
function redraw(it) { if (it.el && it.el.isConnected) it.el.replaceWith(itemView(it)); if (tab === 'add') addView.count(); }
function itemView(it) {
  const have = dupOf(it), e = it.name ? Core.entryOf(it) : null, el = h('div.item' + (it.on ? '' : '.off')); it.el = el;
  const status = h('p.sub'), text = () => { const d = dupOf(it), x = it.name ? Core.entryOf(it) : null; status.className = d ? 'sub warn' : 'sub'; status.textContent = !it.name ? '植物名を入れてください' : (d ? '登録済み（' + (it.url ? '写真と' : '') + '購入の記録を追加）　' : '') + (x ? '図鑑: ' + x.name : '図鑑にありません'); };
  if (it.url) el.append(h('div.row', h('div.pic', h('img', { src: it.url, alt: '名札の写真' })), h('div.grow.sub', it.state === 'wait' ? '文字を読んでいます…' : it.state === 'err' ? '画像を読めませんでした' : it.lines && it.lines.length ? h('div.chips.wrap', { style: 'margin:0' }, it.lines.slice(0, 6).map(l => h('button', { onclick: () => { [it.name, it.cultivar] = Core.pickLine(l, it.name); it.catalog = ''; it.genre = Core.guessGenre(it.name + ' ' + it.cultivar, db.genres); it.on = true; redraw(it); } }, l))) : '文字を読めませんでした。植物名を入れてください')));
  const drop = h('button', { style: 'border:0;background:none;color:var(--sub)', 'aria-label': '一覧から外す', onclick: () => { items = items.filter(x => x !== it); if (it.url) URL.revokeObjectURL(it.url); el.remove(); addView.count(); } }, '✕');
  if (it.state) { el.append(it.state === 'err' ? drop : ''); return el; }
  const genre = h('select', { 'aria-label': 'ジャンル', onchange: x => it.genre = x.target.value }, db.genres.map(g => h('option', { selected: g === it.genre }, g)));
  const box = (k, label) => h('input', { value: it[k], placeholder: label, 'aria-label': label, oninput: x => { it[k] = x.target.value; it.catalog = ''; it.genre = Core.guessGenre(it.name + ' ' + it.cultivar, db.genres); genre.value = it.genre; text(); addView.count(); } });
  text();
  el.append(h('div.row', h('input', { type: 'checkbox', checked: it.on, 'aria-label': '登録する', onchange: x => { it.on = x.target.checked; el.classList.toggle('off', !it.on); addView.count(); } }), h('div.grow', status), drop), h('div.f', box('name', '植物名'), box('cultivar', '品種名'), genre));
  return el;
}
/** 名札を 1 枚ずつ、スマホの中で読む */
async function work() {
  if (reading) return; reading = true;
  while (queue.length) {
    const it = queue.shift();
    try {
      it.when = await takenAt(it.file); it.data = await shrink(it.file, 2400);
      let text = ''; try { text = await ask('ocr', it.data); } catch { }
      const t = Core.fromTag(text); Object.assign(it, { name: t.name, cultivar: t.cultivar, lines: t.lines, state: '', file: null });
      if (t.name) it.genre = Core.guessGenre(t.name + ' ' + t.cultivar, db.genres);
      const d = dupOf(it); if (d && Sync.hasPurchase(d, day(it.when), setup.shop)) it.on = false;
    } catch { it.state = 'err'; }
    redraw(it);
  }
  reading = false;
}
function commit() {
  const list = items.filter(ready), done = []; let made = 0, again = 0;
  try {
    for (const it of list) {
      const date = day(it.when || new Date()), shop = setup.shop.trim();
      let p = dupOf(it);
      if (p) { if (Sync.addPurchase(p, { date, shop, price: '', url: '', note: '' })) again++; }
      else { p = newPlant({ name: it.name.trim(), cultivar: it.cultivar.trim(), genre: it.genre, catalog: it.catalog, purchased: date, shop, location: setup.location.trim(), source: it.url ? '商品タグ' : '手動' }); db.plants.push(p); made++; }
      if (it.data) keepPhoto(p, it.data, it.when);
      done.push(it);
    }
  } catch (e) { show(e.message, true); }
  if (!save()) return;
  // 名前がまだの名札だけ残す
  items = items.filter(i => !done.includes(i) && i.on && (i.url || !i.name)); done.forEach(i => i.url && URL.revokeObjectURL(i.url));
  draw();
  show([made ? made + ' 件を登録しました' : '', again ? again + ' 件は登録済みの植物に購入の記録を足しました' : ''].filter(Boolean).join('。') || '登録済みの植物だけでした');
}

// ------------------------------------------------------------ 同期
let busy = '', progress = null;
const pcUrl = path => db.pc.url + path;
async function getJson(method, path, body) { const j = JSON.parse(await ask('http', method, pcUrl(path), body || '')); if (j.error) throw new Error(j.error); return j; }
function step(text, n, all) { busy = text; progress = all ? [n, all] : null; const e = $('step'); if (e) { e.replaceChildren(h('p', text), progress ? h('progress', { max: all, value: n }) : h('progress')); } }
async function pool(list, n, fn) { let i = 0, bad = 0; await Promise.all(Array.from({ length: n }, async () => { while (i < list.length) { const x = list[i++]; try { await fn(x); } catch { bad++; } } })); return bad; }
/** まとめた中身を入れる。開いている画面がそのまま使えるように、同じ植物は同じ物のまま中身だけ替える */
function keepObjects(next, renamed) {
  const was = new Map(db.plants.map(p => [renamed[p.id] || p.id, p]));
  db.plants = next.map(n => { const o = was.get(n.id); if (!o) return n; for (const k in o) if (!(k in n)) delete o[k]; return Object.assign(o, n); });
}
async function syncNow(allow) {
  if (busy || !db.pc) return;
  step('パソコンにつないでいます…'); draw();
  try {
    let refused = 1, sent = 0;
    for (let round = 0; round < 4 && refused; round++) {
      const state = await getJson('GET', '/sync/state');
      if (state.app !== 'GardenZukan' || state.api !== 1) throw new Error('パソコンのアプリを新しい版にしてください');
      const work = Sync.clone({ plants: db.plants, base: db.base }), r = Sync.pull(work, state, allow);
      if (r.stop) { db.stop = r.stop; break; }
      keepObjects(work.plants, r.renamed); db.base = work.base; db.genres = state.genres; db.winterMin = state.winterMin; db.maps = state.maps; db.pc.name = state.pc; db.stop = 0;
      if (!save()) break;
      // 写真を先に送る（パソコンの植物が、まだない写真を指さないように）
      const up = db.pending.filter(rel => files.has(rel)); let n = 0;
      for (const rel of up) { step('写真を送っています（' + (n + 1) + ' / ' + up.length + '）', n++, up.length); await ask('upload', pcUrl('/sync/photo?rel=' + rel), rel); db.pending = db.pending.filter(x => x !== rel); }
      refused = 0;
      if (r.changes.length) { step('変更を送っています（' + r.changes.length + ' 件）'); const a = await getJson('POST', '/sync/apply', JSON.stringify({ changes: r.changes })); refused = Sync.pushed(db, r.changes, a.ok); sent += Object.keys(a.ok).length; }
      if (!refused) db.last = new Date().toISOString();
      save();
    }
    if (db.stop) return;
    if (refused) throw new Error(refused + ' 件をパソコンに入れられませんでした。もう一度同期してください');
    const need = [...new Set(db.plants.flatMap(p => p.photos || []))].filter(rel => !files.has(rel)), none = db.plants.filter(p => !(p.photos || []).length && !covers.has(p.id)).map(p => p.id);
    let n = 0; const all = need.length + none.length, tick = () => step('写真を受け取っています（' + n + ' / ' + all + '）', n++, all);
    if (all) tick();
    const bad = await pool(need, 3, async rel => { try { await ask('download', pcUrl('/sync/photo?rel=' + rel), 'photos/' + rel); files.add(rel); } finally { tick(); } });
    await pool(none, 2, async id => { try { await ask('download', pcUrl('/sync/cover/' + id), 'covers/' + id); covers.add(id); } finally { tick(); } });
    // どの植物からも使われていない写真を片付ける（登録の途中で増えたものは残す）
    const used = new Set(db.plants.flatMap(p => p.photos || [])), old = [...files].filter(rel => !used.has(rel) && !db.pending.includes(rel));
    if (old.length) { Native.deletePhotos(JSON.stringify(old)); old.forEach(rel => files.delete(rel)); }
    show('同期しました' + (sent ? '（' + sent + ' 件を送りました）' : '') + (bad ? '。写真 ' + bad + ' 枚は受け取れませんでした' : ''));
  } catch (e) { show(e.message, true); }
  finally { busy = ''; progress = null; if (tab !== 'add' && !/INPUT|SELECT/.test((document.activeElement || {}).tagName)) { const y = $('view').scrollTop; $('view').replaceChildren(...tab === 'sync' ? syncView() : listView()); $('view').scrollTop = y; } }
}
function forget() { db.base = {}; db.pending = [...files].filter(r => /^[0-9a-f]{32}\/\d{8}_\d{6}(_[0-9a-z]{1,8})?\.jpg$/.test(r)); }
function pair(text, link) {
  const m = /https?:\/\/((?:\d{1,3}\.){3}\d{1,3}):(\d{2,5})\/([a-z0-9]{8,40})/.exec(text || '');
  if (!m || !homeAddress(m[1])) return show('パソコンの「スマホで使う」に出ているアドレスを入れてください', true);
  if (link && !(db.pc && db.pc.url === m[0]) && !confirm('このパソコンとつなぎますか？\n' + m[1] + '\n（植物のデータと写真をやりとりします）')) return;
  // 前と違うパソコンなら、比べる元をなくして、両方のものを残してまとめる
  if (db.pc && !db.pc.url.endsWith('/' + m[3])) forget();
  db.pc = { url: m[0].replace('https:', 'http:'), name: '' }; db.stop = 0; save(); go('sync'); syncNow();
}
const homeAddress = ip => { const [a, b] = ip.split('.').map(Number); return a === 10 || a === 127 || a === 192 && b === 168 || a === 172 && b >= 16 && b <= 31 || a === 100 && b >= 64 && b <= 127; };
window._pair = u => pair(u, true);
function syncView() {
  const wait = db.plants.filter(p => !db.base[p.id] || !Sync.eq(db.base[p.id].plant, p)).length + Object.keys(db.base).filter(id => !byId(id)).length;
  const url = h('input', { placeholder: 'http://192.168.1.5:8765/…', inputMode: 'url', 'aria-label': 'パソコンのアドレス', value: '' });
  const how = h('div', h('ol', { style: 'padding-left:1.4em' }, h('li', 'パソコンのガーデニング図鑑で「追加」→「スマホで使う」を開き、「受け付ける」にチェックを付けます。'), h('li', 'スマホのカメラで QR コードを読み取り、開いたページの一番下「Android アプリとつなぐ」を押します。')),
    h('p.sub', 'うまくいかないときは、パソコンに出ているアドレスをここに入れてください。'), h('div.row', url, h('button', { onclick: () => pair(url.value) }, 'つなぐ')));
  const out = [h('h1', 'パソコンと同期')];
  if (!db.pc) out.push(h('p', 'つなぐと、パソコンの植物・写真・記録をスマホで見られます。スマホで登録したものはパソコンに入ります。'), how);
  else {
    if (db.stop) out.push(h('div.item', h('p.warn', 'パソコンに、前はあった植物が ' + db.stop + ' 件ありません。'), h('p', '別のパソコンや空のデータにつないでいるなら、続けないでください。まだ何も変えていません。'), h('div.row.wrap', h('button.danger', { onclick: () => { if (confirm('スマホからも ' + db.stop + ' 件を消しますか？')) { db.stop = 0; syncNow(true); } } }, 'スマホからも消して続ける'), h('button', { onclick: () => { forget(); db.stop = 0; save(); syncNow(); } }, 'スマホの植物をパソコンに入れる'))));
    out.push(h('p', db.pc.name ? db.pc.name + ' とつないでいます。' : 'まだ一度も同期していません。'), h('p.sub', '最後の同期: ' + (db.last ? new Date(db.last).toLocaleString('ja-JP', { dateStyle: 'medium', timeStyle: 'short' }) : 'なし') + '　送っていない変更: ' + wait + ' 件'),
      h('div', { id: 'step' }), h('button.main', { style: 'width:100%;margin-top:8px', disabled: !!busy, onclick: () => syncNow() }, busy ? '同期しています…' : '今すぐ同期'),
      h('p.sub', 'パソコンでガーデニング図鑑が起動していて、同じ Wi-Fi にいるときに同期できます。アプリを開いたときにも自動で試します。'),
      h('details', h('summary', { style: 'padding:10px 0;color:var(--accent)' }, 'つなぎ直す（つながらなくなったとき）'), how));
  }
  out.push(h('h2', 'このアプリ'), h('p.sub', '版 ' + Native.version() + '　植物 ' + db.plants.length + ' 種類　写真 ' + files.size + ' 枚'), ...updateView());
  if (busy) setTimeout(() => busy && step(busy, ...progress || []));
  return out;
}

// ------------------------------------------------------------ 新しい版のお知らせ
const APK = 'https://github.com/oka3po/garden_zukan/releases/download/';
const newer = (a, b) => { const x = a.split('.').map(Number), y = b.split('.').map(Number); for (let i = 0; i < 3; i++) if (x[i] !== y[i]) return x[i] > y[i]; return false; };
/** 出ている新しい版（なければ null） */
const update = () => db.update && newer(db.update.version, Native.version()) ? db.update : null;
/** GitHub の最新のリリースから、版・APK の場所・変更点を取り出す（APK がまだ付いていなければ null） */
function readRelease(json) {
  const r = JSON.parse(json), m = /^v?(\d+\.\d+\.\d+)$/.exec(r.tag_name || ''), a = (r.assets || []).find(x => x.name === 'GardenZukan.apk');
  if (!m || !a || !String(a.browser_download_url).startsWith(APK)) return null;
  const notes = String(r.body || '').split('\n').filter(l => /^[-*] /.test(l)).map(l => l.slice(2).replace(/;\s*version [\d.]+/, '').replace(/\s*\(#\d+\)\s*$/, '').trim()).filter(Boolean).slice(0, 8);
  return { version: m[1], url: a.browser_download_url, sha: (/^sha256:([0-9a-f]{64})$/.exec(a.digest) || [])[1] || '', notes };
}
let checked = 0;
/** 開いたとき・戻ってきたときに確かめる（1 時間に 1 回まで。つながらないときは何も言わない）。asked: ボタンで確かめたとき */
async function checkUpdate(asked) {
  if (!asked && Date.now() - checked < 36e5) return;
  try {
    const r = readRelease(await ask('latest')); checked = Date.now();
    if (r && JSON.stringify(r) !== JSON.stringify(db.update)) { db.update = r; save(); }
    if (asked) { if (tab === 'sync') draw(); show(update() ? '新しい版 ' + update().version + ' があります' : '今の版が最新です'); }
  } catch (e) { if (asked) show('確かめられませんでした。インターネットにつながっているか見てください', true); }
  drawNews(); autoPrepare();
}
const auto = () => db.auto !== false;
let readyVer = '', getting = null, wanted = false;     // 取っておいた版、ダウンロード中か、許可のあとに続けるか
/** 新しい版をダウンロードして、入れる準備をする */
function prepare() {
  const u = update();
  return getting || (getting = (async () => {
    try { drawNews(); await ask('fetchUpdate', u.url, u.sha, u.version); readyVer = u.version; } finally { getting = null; redrawUpdate(); }
  })());
}
/** 自動で更新するとき: Wi-Fi なら先にダウンロードしておく。入れるのは、アプリを閉じたとき（Java 側） */
function autoPrepare() {
  const u = update();
  if (u && u.sha && readyVer !== u.version && auto() && Native.canInstall() && !Native.metered()) prepare().catch(() => { });
}
/** アプリを閉じたときに Java 側から呼ばれる。入れてよければ版を返す */
window._idle = () => readyVer && update() && readyVer === update().version && auto() && !busy && !reading && !items.length && !calls.size && !document.querySelector('#over textarea') ? readyVer : '';
async function getUpdate() {
  const u = update(); if (!u) return;
  if (!u.sha) { Native.browse(u.url); return show('ダウンロードが終わったら、GardenZukan.apk を開いて入れてください'); }
  if (!Native.canInstall()) {
    if (confirm('はじめに 1 回だけ、許可が必要です。\n次の画面で「ガーデニング図鑑」の「この提供元のアプリを許可」をオンにして、戻ってきてください。')) { wanted = true; Native.allowInstall(); }
    return;
  }
  if (items.length && !confirm('登録していない植物が ' + items.length + ' 件あります。更新すると消えます。続けますか？')) return;
  try {
    if (readyVer !== u.version) await prepare();
    show('更新しています。アプリが閉じたら、開き直してください'); await ask('install', u.version);
  } catch (e) { show(e.message, true); }
}
function redrawUpdate() { drawNews(); if (tab === 'sync' && !busy && !/INPUT/.test((document.activeElement || {}).tagName)) draw(); }
function drawNews() {
  const u = update(), n = $('news'), ok = u && readyVer === u.version; n.hidden = !u || db.skip === u.version; if (n.hidden) return;
  n.replaceChildren(h('span', getting ? '新しい版 ' + u.version + ' をダウンロードしています…' : '新しい版 ' + u.version + (ok ? auto() && Native.quietInstall() ? '（アプリを閉じると入ります）' : ' の準備ができました' : ' が出ました')),
    getting ? '' : h('button.main', { onclick: getUpdate }, '更新する'), h('button.x', { 'aria-label': 'このお知らせを閉じる', onclick: () => { db.skip = u.version; save(); drawNews(); } }, '✕'));
}
/** 「同期」の画面の、更新のところ */
function updateView() {
  const u = update();
  return [...u ? [h('div.item', h('b', '新しい版 ' + u.version + ' があります'), h('ul', { style: 'margin:6px 0;padding-left:1.3em' }, u.notes.map(t => h('li', t))), h('p.sub', 'データは残ります。'), h('button.main', { disabled: !!getting, onclick: getUpdate }, getting ? 'ダウンロードしています…' : '更新する'))] : [],
    h('label.row', h('input', { type: 'checkbox', checked: auto(), onchange: e => { db.auto = e.target.checked; save(); autoPrepare(); draw(); } }), h('b', '自動で更新する')),
    h('p.sub', !auto() ? '新しい版が出たら、お知らせだけします。' : Native.quietInstall() ? 'Wi-Fi のときにダウンロードしておき、アプリを閉じている間に入れます。' : 'Wi-Fi のときにダウンロードしておきます。このスマホでは、入れるときに確認の画面が出ます。'),
    auto() && !Native.canInstall() ? h('div.item', h('p.warn', '自動で更新するには、1 回だけ許可が必要です。'), h('p.sub', '次の画面で「この提供元のアプリを許可」をオンにして、戻ってきてください。'), h('button', { onclick: () => Native.allowInstall() }, '許可の画面を開く')) : '',
    h('button', { style: 'margin-top:8px', onclick: () => checkUpdate(true) }, '新しい版を確かめる')].filter(Boolean);
}
document.addEventListener('visibilitychange', () => {
  if (document.hidden || !window._ready) return;
  checkUpdate(); redrawUpdate();
  if (wanted && Native.canInstall()) { wanted = false; getUpdate(); } else { wanted = false; autoPrepare(); }
});

// ------------------------------------------------------------ はじまり
(async () => {
  const [a, b] = await Promise.all(['data/catalog.txt', 'data/cultivars.txt'].map(u => fetch(u).then(r => r.text())));
  Core.load(a, b);
  try { const t = Native.load(); if (t) Object.assign(db, JSON.parse(t)); }
  catch { broken = true; }
  const f = JSON.parse(Native.files()); files = new Set(f.photos); covers = new Set(f.covers);
  draw();
  if (broken) show('データを読めませんでした。上書きしないように、保存を止めています。', true);
  if (db.ver !== Native.version()) { if (db.ver) show(Native.version() + ' に更新しました'); db.ver = Native.version(); save(); }
  window._ready = true; drawNews(); checkUpdate(); const p = Native.pairing(); if (p) pair(p, true); else if (db.pc && !db.stop) quiet();
})();
/** 開いたときの自動の同期（家にいなければ、何も言わずにやめる） */
async function quiet() { try { await ask('http', 'GET', pcUrl('/icon.svg'), ''); } catch { return; } syncNow(); }
