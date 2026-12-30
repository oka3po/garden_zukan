// パソコンとの同期。前に合わせたときの中身（base）と比べて、両方の変更を生かしてまとめる
(function (root) {
  'use strict';
  const LISTS = ['photos', 'bloomPhotos', 'blooms', 'logs', 'purchases'];
  const GROUPS = [['status', 'statusDate', 'statusNote'], ['mapX', 'mapY', 'mapId', 'mapSize']];
  const clone = x => JSON.parse(JSON.stringify(x));
  const sorted = x => Array.isArray(x) ? x.map(sorted) : x && typeof x === 'object' ? Object.fromEntries(Object.keys(x).sort().map(k => [k, sorted(x[k])])) : x === undefined ? null : x;
  const key = x => JSON.stringify(sorted(x));
  const eq = (a, b) => key(a) === key(b);
  const blank = x => x == null || x === '' || x === 0 || x === -1 || Array.isArray(x) && !x.length;

  function mergeList(b, p, c) {
    const B = new Set((b || []).map(key)), P = new Set((p || []).map(key)), C = new Set((c || []).map(key));
    const kept = (c || []).filter(x => !(B.has(key(x)) && !P.has(key(x))));          // スマホで消したものを除く
    return kept.concat((p || []).filter(x => !B.has(key(x)) && !C.has(key(x))));      // スマホで足したものを加える
  }
  function mergeNote(p, c) {
    if (!p || (c || '').includes(p)) return c || '';
    return !c || p.includes(c) ? p : c + '\n' + p;
  }
  /** b: 前に合わせたとき（なければ null）、p: スマホの今、c: パソコンの今 */
  function merge3(b, p, c) {
    const out = {}, B = b || {};
    for (const k of new Set([...Object.keys(c), ...Object.keys(p)])) {
      if (eq(p[k], B[k])) out[k] = c[k];
      else if (eq(c[k], B[k])) out[k] = p[k];
      else if (LISTS.includes(k)) out[k] = mergeList(B[k], p[k], c[k]);
      else out[k] = k === 'note' ? mergeNote(p[k], c[k]) : !b && blank(p[k]) ? c[k] : p[k];     // 比べる元がないときは、空で上書きしない
      if (out[k] === undefined) delete out[k];
    }
    // 状態と日付などは、ばらばらに混ざらないように片方のものを使う
    for (const g of GROUPS) {
      const pick = o => g.map(k => o[k]);
      const from = eq(pick(p), pick(B)) || !b && blank(p[g[0]]) ? c : p;
      for (const k of g) if (from[k] !== undefined) out[k] = from[k];
    }
    return clone(out);
  }
  /** スマホで登録した植物が、パソコンにも同じ名前・品種であったとき（1 つにする） */
  function adopt(p, c) {
    const out = clone(c);
    for (const k of Object.keys(p)) if (!LISTS.includes(k) && k !== 'note' && k !== 'id' && k !== 'added' && !GROUPS.some(g => g.includes(k)) && (out[k] === '' || out[k] == null)) out[k] = p[k];
    out.purchased = c.purchased; out.shop = c.shop; out.price = c.price; out.url = c.url;
    for (const k of LISTS) out[k] = mergeList(null, p[k], c[k]);
    out.note = mergeNote(p.note, c.note);
    addPurchase(out, { date: p.purchased || '', shop: p.shop || '', price: p.price || '', url: p.url || '', note: '' });
    return out;
  }
  const samePurchase = (x, date, shop) => (x.date || '') === (date || '') && Core.normalize(x.shop) === Core.normalize(shop);
  const allPurchases = p => [{ date: p.purchased || '', shop: p.shop || '', price: p.price || '', url: p.url || '' }, ...(p.purchases || [])];
  const hasPurchase = (p, date, shop) => allPurchases(p).some(x => samePurchase(x, date, shop));
  /** もう一度買った記録を足す（最初の購入の記録が空ならそこに入れる）。足したら true */
  function addPurchase(p, x) {
    if (!x.date && !x.shop && !x.price) return false;
    if (!p.purchased && !p.shop && !p.price && !(p.purchases || []).length) { p.purchased = x.date; p.shop = x.shop; p.price = x.price; if (!p.url) p.url = x.url; return true; }
    if (hasPurchase(p, x.date, x.shop)) return false;
    p.purchases = [...(p.purchases || []), x].sort(Core.by(y => y.date || '9999'));
    return true;
  }

  /** パソコンの今（state）を取り込む。db.plants・db.base を書き換え、送る変更を返す。allowMissing: パソコンで大量に消えていても進める */
  function pull(db, state, allowMissing) {
    const pc = new Map(state.plants.map(x => [x.plant.id, x])), mine = new Map(db.plants.map(p => [p.id, p]));
    const known = Object.keys(db.base), gone = known.filter(id => !pc.has(id));
    // 別のパソコンや空のデータにつないだとき、スマホの植物を消してしまわない
    if (!allowMissing && gone.length > 3 && gone.length > known.length * 0.3) return { stop: gone.length };
    const next = [], used = new Set(), base = {}, deletes = [], renamed = {};
    const fresh = new Map();
    for (const p of db.plants) if (!db.base[p.id] && !pc.has(p.id)) fresh.set(Core.dupKey(p.name, p.cultivar), p);
    for (const { rev, plant: c } of state.plants) {
      const b = db.base[c.id], p = mine.get(c.id);
      base[c.id] = { rev, plant: c };
      if (p) { next.push(merge3(b ? b.plant : null, p, c)); used.add(p.id); }
      else if (b && b.rev === rev) deletes.push({ id: c.id, rev, plant: null });   // スマホで消した（パソコンで変わっていなければ消す）
      else {
        const f = b ? null : fresh.get(Core.dupKey(c.name, c.cultivar));
        if (f && !used.has(f.id)) { next.push(adopt(f, c)); used.add(f.id); renamed[f.id] = c.id; }
        else next.push(clone(c));
      }
    }
    for (const p of db.plants) {
      if (used.has(p.id) || pc.has(p.id)) continue;
      const b = db.base[p.id];
      if (!b || !eq(b.plant, p)) next.push(p);     // スマホで増えた、またはパソコンで消したがスマホで変えた（残す）
    }
    db.plants = next; db.base = base;
    const changes = next.filter(p => !base[p.id] || !eq(base[p.id].plant, p)).map(p => ({ id: p.id, rev: base[p.id] ? base[p.id].rev : '', plant: clone(p) }));
    return { changes: changes.concat(deletes), renamed };
  }
  /** 送った変更のうち、受け付けられたものを「合わせた中身」にする。断られた数を返す */
  function pushed(db, changes, ok) {
    let refused = 0;
    for (const c of changes) {
      if (!(c.id in ok)) { refused++; continue; }
      if (c.plant) db.base[c.id] = { rev: ok[c.id], plant: c.plant }; else delete db.base[c.id];
    }
    return refused;
  }
  root.Sync = { merge3, adopt, pull, pushed, eq, clone, addPurchase, hasPurchase, allPurchases };
})(typeof window === 'undefined' ? globalThis : window);
