// 同期のまとめ方の確かめ: node android/test/sync.test.js
const fs = require('fs'), path = require('path'), assert = require('assert'), R = path.join(__dirname, '../..');
require(R + '/android/app/src/main/assets/core.js'); require(R + '/android/app/src/main/assets/sync.js');
Core.load(fs.readFileSync(R + '/data/catalog.txt', 'utf8'), fs.readFileSync(R + '/data/cultivars.txt', 'utf8'));
const P = (id, o) => Object.assign({ id, name: '植物' + id, cultivar: '', note: '', photos: [], logs: [], blooms: [], purchases: [], bloomPhotos: [], purchased: '', shop: '', price: '', url: '', status: '', statusDate: '' }, o);
const log = d => ({ date: d, kind: '水やり', note: '' });
let n = 0; const t = (name, f) => { f(); n++; console.log('OK  ', name); };
// パソコンの代わり
class Pc { constructor(ps) { this.m = new Map(ps.map(p => [p.id, Sync.clone(p)])); }
  rev(p) { return JSON.stringify(p); }
  state() { return { plants: [...this.m.values()].map(p => ({ rev: this.rev(p), plant: Sync.clone(p) })) }; }
  apply(ch) { const ok = {}; for (const c of ch) { const h = this.m.get(c.id); if ((h ? this.rev(h) : '') !== c.rev) continue; if (c.plant) this.m.set(c.id, Sync.clone(c.plant)); else this.m.delete(c.id); ok[c.id] = c.plant ? this.rev(c.plant) : ''; } return ok; } }
const sync = (db, pc, lostAck) => { const r = Sync.pull(db, pc.state()); if (r.stop) return r; const ok = pc.apply(r.changes); if (!lostAck) Sync.pushed(db, r.changes, ok); return r; };
const DB = () => ({ plants: [], base: {} }), get = (db, id) => db.plants.find(p => p.id === id);
const same = (db, pc) => assert.deepStrictEqual(db.plants.map(p => JSON.stringify(Object.entries(p).sort())).sort(), [...pc.m.values()].map(p => JSON.stringify(Object.entries(p).sort())).sort());

t('最初の同期で全部届く', () => { const db = DB(), pc = new Pc([P('a'), P('b')]); assert.equal(sync(db, pc).changes.length, 0); same(db, pc); });
t('両方で同じ植物を変えても、どちらの記録も残る', () => { const db = DB(), pc = new Pc([P('a', { logs: [log('1')], photos: ['x'] })]); sync(db, pc);
  Object.assign(get(db, 'a'), { logs: [log('1'), log('2')], photos: ['x', 'p'], location: '玄関' }); Object.assign(pc.m.get('a'), { logs: [log('1'), log('3')], photos: ['x', 'c'], shop: '花屋' });
  sync(db, pc); const a = pc.m.get('a'); assert.deepStrictEqual(a.logs.map(x => x.date).sort(), ['1', '2', '3']); assert.deepStrictEqual(a.photos.slice().sort(), ['c', 'p', 'x']); assert.equal(a.location + a.shop, '玄関花屋'); same(db, pc); });
t('メモを両方で書いたら、両方残す', () => { const db = DB(), pc = new Pc([P('a')]); sync(db, pc); get(db, 'a').note = 'スマホ'; pc.m.get('a').note = 'パソコン'; sync(db, pc); assert.equal(pc.m.get('a').note, 'パソコン\nスマホ'); });
t('スマホで消した記録は戻らず、パソコンで足した記録は残る', () => { const db = DB(), pc = new Pc([P('a', { logs: [log('1'), log('2')] })]); sync(db, pc); get(db, 'a').logs = [log('2')]; pc.m.get('a').logs.push(log('3')); sync(db, pc); assert.deepStrictEqual(pc.m.get('a').logs.map(x => x.date), ['2', '3']); });
t('返事が届かなくても、二重にならない', () => { const db = DB(), pc = new Pc([P('a', { logs: [log('1')] })]); sync(db, pc); get(db, 'a').logs.push(log('2')); db.plants.push(P('n')); sync(db, pc, true); sync(db, pc); assert.equal(pc.m.get('a').logs.length, 2); assert.equal(pc.m.size, 2); same(db, pc); });
t('消したものは相手でも消える', () => { const db = DB(), pc = new Pc([P('a'), P('b'), P('c')]); sync(db, pc); db.plants = db.plants.filter(p => p.id !== 'a'); pc.m.delete('b'); sync(db, pc); assert.deepStrictEqual([...pc.m.keys()], ['c']); same(db, pc); });
t('片方で消し、片方で変えたら、残す', () => { const db = DB(), pc = new Pc([P('a'), P('b')]); sync(db, pc); db.plants = db.plants.filter(p => p.id !== 'a'); pc.m.get('a').note = '変えた'; get(db, 'b').note = '変えた'; pc.m.delete('b'); sync(db, pc); assert.equal(pc.m.size, 2); same(db, pc); });
t('空のパソコンにつないでも、スマホの植物は消えない', () => { const db = DB(), pc = new Pc([1, 2, 3, 4, 5].map(i => P('' + i))); sync(db, pc); assert.equal(sync(db, new Pc([])).stop, 5); assert.equal(db.plants.length, 5); });
t('同じ植物を両方で登録していたら 1 つにする', () => { const db = DB(), pc = new Pc([P('a', { name: 'バラ', cultivar: 'カクテル', purchased: '2024-01-01', shop: 'A' })]); db.plants.push(P('z', { name: 'バラ', cultivar: 'カクテル', purchased: '2025-05-05', photos: ['z/1'], logs: [log('9')] })); const r = sync(db, pc);
  assert.equal(pc.m.size, 1); const a = pc.m.get('a'); assert.equal(r.renamed.z, 'a'); assert.deepStrictEqual([a.purchased, a.purchases[0].date, a.photos[0], a.logs[0].date], ['2024-01-01', '2025-05-05', 'z/1', '9']); same(db, pc); });
t('送る直前にパソコンで変わったら断られ、次でまとまる', () => { const db = DB(), pc = new Pc([P('a')]); sync(db, pc); get(db, 'a').logs.push(log('1')); const r = Sync.pull(db, pc.state()); pc.m.get('a').logs.push(log('2')); assert.equal(Sync.pushed(db, r.changes, pc.apply(r.changes)), 1); sync(db, pc); assert.equal(pc.m.get('a').logs.length, 2); same(db, pc); });
t('比べる元がなくても、空で上書きせず両方残す', () => { const m = Sync.merge3(null, P('a', { shop: '', location: '玄関', logs: [log('1')] }), P('a', { shop: '花屋', status: '枯れた', statusDate: '2025-01-01', logs: [log('2')] })); assert.equal(m.shop + m.location + m.status + m.statusDate + m.logs.length, '花屋玄関枯れた2025-01-012'); });
t('でたらめに変えて 400 回合わせても、足した記録はなくならず、最後は同じになる', () => { let s = 7; const rnd = k => (s = (s * 1103515245 + 12345) % 2147483648) % k; let i = 0;
  const pc = new Pc([P('a'), P('b'), P('c')]), dbs = [DB(), DB()], want = new Set(); dbs.forEach(d => sync(d, pc));
  for (let r = 0; r < 400; r++) { const who = rnd(3), list = who === 2 ? [...pc.m.values()] : dbs[who].plants; const p = list[rnd(list.length)]; const l = log('L' + (++i)); p.logs = [...p.logs, l]; want.add(l.date); if (rnd(4) === 0) p.location = '' + r; if (rnd(9) === 0) list === dbs[who]?.plants && list.push(P('n' + r)); if (rnd(3) === 0) sync(dbs[rnd(2)], pc, rnd(5) === 0); }
  for (let k = 0; k < 3; k++) dbs.forEach(d => sync(d, pc)); const got = [...pc.m.values()].flatMap(p => p.logs.map(l => l.date)); assert.equal(got.length, want.size); assert.equal(new Set(got).size, want.size); dbs.forEach(d => same(d, pc)); });
console.log(n + ' 件すべて OK');
