// 図鑑の照合と、植物名・品種名の読み取り（Windows 版の Catalog.cs・Extract.cs・CultivarSearch.cs と同じ結果になるようにする）
(function (root) {
  'use strict';
  const HIRA = '\\u3040-\\u309F', KATA = '\\u30A0-\\u30FF', KANJI = '\\u4E00-\\u9FFF';
  const nfkc = s => (s || '').normalize('NFKC');
  const esc = s => s.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
  const distinct = a => [...new Set(a)];
  function trimChars(s, chars) {
    const c = new Set(chars); let i = 0, j = s.length;
    while (i < j && c.has(s[i])) i++;
    while (j > i && c.has(s[j - 1])) j--;
    return s.slice(i, j);
  }
  const by = (...keys) => (a, b) => { for (const k of keys) { const x = k(a), y = k(b); if (x < y) return -1; if (x > y) return 1; } return 0; };

  // ------------------------------------------------------------ 図鑑
  const entries = [], byKey = new Map(), care = {}, tasks = [], cultivars = [];

  function normalize(s) {
    s = nfkc(s).toLowerCase();
    let r = '';
    for (let c of s) {
      if (c >= 'ぁ' && c <= 'ゖ') c = String.fromCharCode(c.charCodeAt(0) + 0x60);
      if (/\s/.test(c) || '・･-‐=＝.\'’“”"'.includes(c)) continue;
      r += c === 'ヴ' ? 'ブ' : c;
    }
    return r;
  }
  const loose = s => normalize(s).replace(/ブァ/g, 'バ').replace(/ブィ/g, 'ビ').replace(/ブェ/g, 'ベ').replace(/ブォ/g, 'ボ').replace(/[ーッ]/g, '');
  const monthsOf = s => s.split(',').map(x => parseInt(x.trim(), 10)).filter(m => m >= 1 && m <= 12);

  function load(catalogText, cultivarText) {
    for (const raw of catalogText.split('\n')) {
      const line = raw.replace(/\r$/, '');
      if (!line || line[0] === '#') continue;
      const f = line.split('|');
      if (line[0] === '!') {
        if (f.length < 4) continue;
        const target = f[0].slice(1);
        tasks.push({ target, kind: f[2], text: f[3], inFlower: f[1].trim() === '花', months: monthsOf(f[1]), byGenre: target in care });
        continue;
      }
      if (line[0] === '@') {
        if (f.length >= 6) care[f[0].slice(1)] = { planting: f[1], water: f[2], fertilizer: f[3], pruning: f[4], pests: f[5] };
        continue;
      }
      if (f.length < 16) continue;
      const cold = parseFloat(f[8]);
      const e = {
        key: f[0], name: f[1], genre: f[2], aliases: f[3].split(',').map(a => a.trim()).filter(Boolean),
        scientific: f[4], family: f[5], kind: f[6], heat: parseInt(f[7], 10) || 0, cold: isNaN(cold) ? null : cold,
        sun: f[9], water: f[10], flowers: monthsOf(f[11]), height: f[12], wiki: f[13], description: f[14], tips: f[15],
      };
      const names = [e.name], paren = e.name.indexOf('（');
      if (paren > 0) {
        names.push(e.name.slice(0, paren));
        const inner = e.name.slice(paren + 1).replace(/）+$/, '');
        if (inner.length >= 3 && !inner.includes('系') && !inner.includes('など')) names.push(inner);
      }
      names.push(...e.aliases);
      e.terms = distinct(names.map(normalize).filter(t => t.length >= 2));
      e.termSet = new Set(e.terms);
      entries.push(e); byKey.set(e.key, e);
    }
    for (const raw of cultivarText.split('\n')) {
      const line = raw.replace(/\r$/, '');
      if (!line || line[0] === '#') continue;
      const f = line.split('|');
      if (f.length < 3) continue;
      for (const c of f[2].split(',').map(x => x.trim()).filter(Boolean)) cultivars.push({ key: f[0], name: f[1], cultivar: c, norm: loose(c) });
    }
  }
  const get = key => byKey.get(key) || null;

  const matchCache = new Map();
  function match(text) {
    const n = normalize(text);
    if (n.length < 2) return null;
    if (matchCache.has(n)) return matchCache.get(n);
    let best = null, len = 0;
    for (const e of entries) for (const t of e.terms) if (t.length > len && n.includes(t)) { best = e; len = t.length; }
    if (best && best.genre === 'バラ' && best.key !== 'climbrose' && best.key !== 'banksia' && n.includes('ツル')) best = get('climbrose') || best;
    if (matchCache.size > 5000) matchCache.clear();
    matchCache.set(n, best);
    return best;
  }
  const isTermOf = n => entries.some(e => e.termSet.has(n));

  function namePrefix(text) {
    if (!text || text.length < 4) return 0;
    const whole = normalize(text);
    let longest = 0;
    for (const e of entries) for (const t of e.terms) if (t.length > longest && whole.includes(t)) longest = t.length;
    for (let k = text.length - 2; k >= 2; k--) {
      const head = normalize(text.slice(0, k));
      if (head.length < 2 || !isTermOf(head)) continue;
      if (head.length < longest && !isTermOf(normalize(text.slice(k)))) continue;
      return k;
    }
    return 0;
  }

  // 図鑑にない植物のジャンルを言葉から推し量る（上から順に調べる）
  const GENRE_WORDS = [
    ['バラ', ['バラ', '薔薇', 'ローズ', 'rose']],
    ['クレマチス', ['クレマチス', 'clematis', 'テッセン', '鉄線']],
    ['オージープランツ', ['オージー', 'オーストラリア', 'ネイティブプランツ', 'ニュージーランド', '南アフリカ', '南ア原産', 'グレビレア', 'バンクシア', 'ユーカリ', 'アカシア', 'ミモザ', 'リューカデンドロン', 'プロテア', 'ワラタ', 'ハケア', 'ドリアンドラ', 'イソポゴン', 'ペトロフィレ', 'ブラキカム', 'アデナンソス', 'ディアネラ', 'ロマンドラ']],
    ['果樹', ['果樹', 'ベリー', '柑橘', 'レモン', 'ミカン', 'オレンジ', 'ブドウ', 'リンゴ', 'ナシ', 'モモ', 'スモモ', 'プルーン', 'アンズ', 'サクランボ', 'キウイ', 'ザクロ', 'ビワ', 'グミ', 'アケビ', 'ムベ', 'マルベリー', 'クワ', 'ポポー', 'アボカド', 'マンゴー']],
    ['多肉・サボテン', ['多肉', 'サボテン', 'エケベリア', 'セダム', 'ハオルチア', 'アガベ', 'カランコエ', 'グラプトペタルム', 'クラッスラ', 'センペルビウム']],
    ['観葉植物', ['観葉', 'フィロデンドロン', 'アンスリウム', 'ドラセナ', 'サンスベリア', 'シェフレラ', 'アグラオネマ', 'カラテア', 'ビカクシダ', 'コウモリラン', 'ストレリチア']],
    ['球根', ['球根', 'チューリップ', 'スイセン', 'ユリ', 'グラジオラス', 'アマリリス', 'スノードロップ', 'シラー', 'イフェイオン', 'フリージア', 'カラー', 'ネリネ', 'リコリス', 'ヒガンバナ']],
    ['ハーブ・野菜', ['ハーブ', '野菜', 'ミント', 'セージ', 'タイム', 'バジル', 'パセリ', 'ディル', 'フェンネル', 'レモンバーム', 'カモミール', 'チャイブ', 'イチゴ', '苺']],
    ['グラス・シダ', ['グラス', 'シダ', 'スゲ', 'ススキ', 'ミスキャンサス', 'フェスツカ', 'ルズラ', 'オカメヅタ']],
    ['つる植物', ['つる性', 'ツル性', '蔓', 'カズラ', 'ジャスミン']],
    ['一年草', ['一年草', '花苗', 'ポット苗', 'ペチュニア', 'ビオラ', 'パンジー', 'ジニア', 'コスモス', 'ヒマワリ', 'アリッサム', 'ロベリア', 'ネメシア', 'キンギョソウ', 'ストック', 'プリムラ', 'ノースポール', 'シクラメン']],
    ['宿根草', ['宿根', '多年草', 'ペレニアル', 'セダム', 'ゲウム', 'アスター', 'ガイラルディア', 'コレオプシス', 'アキレア', 'ヤロウ', 'スカビオサ', 'カンパニュラ', 'ルピナス', 'デルフィニウム', 'アカンサス', 'モナルダ', 'アガスターシェ', 'ヘレニウム', 'ミヤコワスレ', 'ホトトギス', 'シラン', 'ツワブキ', 'ヤブラン', 'クリスマスローズ']],
    ['樹木', ['樹木', '苗木', 'シンボルツリー', '庭木', '高木', '低木', '株立', '生垣', '生け垣', 'の木', 'ノキ', 'ツリー', 'カエデ', 'モミジ', 'ツツジ', 'サツキ', 'シャクナゲ', 'マユミ', 'ニシキギ', 'ヒメシャラ', 'シラカバ', 'ジューンベリー', 'シャリンバイ', 'トキワマンサク', 'マンサク', 'ロウバイ', 'ミツマタ', 'ビバーナム', 'ガマズミ', 'アベリア', 'コニファー', 'ヒバ', 'ツゲ', 'ボックスウッド', 'マホニア', 'ヒペリカム', 'クチナシ', 'ハナカイドウ', 'ブッドレア']],
  ];
  function guessGenre(text, genres) {
    const e = match(text);
    if (e && genres.includes(e.genre)) return e.genre;
    const n = normalize(text);
    for (const [genre, words] of GENRE_WORDS) if (genres.includes(genre) && words.some(w => n.includes(normalize(w)))) return genre;
    return genres.includes('その他') ? 'その他' : genres[genres.length - 1] || '';
  }
  function plantScore(text) {
    const n = normalize(text);
    let s = 0;
    if (match(text)) s += 3;
    if (GENRE_WORDS.some(([, ws]) => ws.some(w => w.length >= 3 && n.includes(normalize(w))))) s++;
    for (const w of ['苗', '鉢', 'ポット', '号', '球根', '株', '挿し木', '接ぎ木', '品種', '宿根', '多年草', '花木', '樹高', '苗木', '大苗', '新苗', '開花', '種子', 'タネ']) if (n.includes(normalize(w))) s++;
    return s;
  }

  // ------------------------------------------------------------ 商品名などから植物名と品種名
  const SKIP_WORDS = ['合計', '小計', '送料', '手数料', '支払', 'ポイント', 'クーポン', '割引', '税込', '消費税', '請求', 'お届け先', '配送先', '住所', '〒', '電話', 'TEL', 'メール', 'http', 'www.', '注文番号', '受注番号', '注文日', 'ご注文日', '発送日', 'お届け予定', '配達', 'お問い合わせ', 'ログイン', '会員', '店舗', 'ショップ', '株式会社', '有限会社', '営業日', 'キャンセル', '返品', '決済', 'カード', '振込', '代引', '領収', 'ありがとう', 'お客様', '様', '数量', '個数', '単価', '価格', '金額', '配送方法', '宅配', 'ヤマト', '佐川', 'ゆうパック'];
  const DESCRIPTORS = ['四季咲き性', '四季咲き', '一季咲き', '返り咲き', '繰り返し咲き', '二季咲き', '秋咲き', '春咲き', '冬咲き', '早咲き', '遅咲き', '極大輪', '大輪', '中大輪', '中輪', '小輪', '極小輪', '房咲き', '一重咲き', '半八重咲き', '八重咲き', '万重咲き', 'カップ咲き', 'ロゼット咲き', '剣弁高芯咲き', '強香', '中香', '微香', '芳香', '香りが良い', '良い香り', '香り', '新品種', '人気品種', '定番品種', '希少品種', '珍しい', 'レア', '品種', '春苗', '秋苗', '冬苗', '国産', '輸入', '耐病性', '強健', '丈夫', '育てやすい', '初心者向け', 'おすすめ', '常緑', '半常緑', '落葉', '耐寒性', '耐暑性', '宿根草', '多年草', '一年草', '花苗', 'シンボルツリー', '庭木', '生垣', 'グランドカバー', 'グラウンドカバー'];
  const TYPE_WORDS = ['つるバラ', 'ツルバラ', 'つる性', '木立性', '木立バラ', '半つる性', '半つる', 'シュラブローズ', 'シュラブ', 'イングリッシュローズ', 'デビッドオースチン', 'デビッド・オースチン', 'オースチン', 'オールドローズ', 'ミニバラ', 'フロリバンダ', 'ハイブリッドティー', 'ランブラー', 'クライミング', '新枝咲き', '旧枝咲き', '新旧両枝咲き', 'テキセンシス系', 'インテグリフォリア系', 'ビチセラ系', 'ヴィチセラ系', 'パテンス系', 'フロリダ系', 'モンタナ系', 'アーマンディー系', 'ジャックマニー系'];
  const SITE_WORDS = "(Wikipedia|ウィキペディア|LOVEGREEN|ラブグリーン|GardenStory|ガーデンストーリー|趣味の園芸|NHK|みんなの花図鑑|花図鑑|植物図鑑|ヤサシイエンゲイ|やさしい園芸|BOTANICA|ボタニカ|HORTI|ホルティ|GreenSnap|グリーンスナップ|AGRI PICK|タキイ|サカタ|楽天ブログ|Yahoo!知恵袋|note|ブログ|Instagram|YouTube|PlantiaQ&A|Plantia|プランティア|garden-vision|おぎはら植物園|図鑑|通販|公式)";
  const SIZE_RE = /\(?\s*(\d+(\.\d+)?\s*(号|寸|cm|センチ|L|リットル|mm|m)\s*(鉢|ポット|スリット鉢|ロング|ロングポット)?|樹高\s*[\d.~〜\-]+\s*(cm|m)?(前後|程度|位)?|\d+年生|大苗|新苗|中苗|開花株|開花苗|ポット苗|鉢植え|鉢苗|苗木|苗|1株|\d+株|\d+球|\d+本|\d+個|\d+鉢|\d+粒|セット|根巻き|株立ち?|単木|単幹|接ぎ木|挿し木|実生|プラ鉢|素焼き鉢|鉢|ポット)\s*\)?/gi;
  function cleanPageTitle(s) {
    if (!s || !s.trim()) return s || '';
    let t = s.trim();
    const bar = t.search(/[|｜]/);
    if (bar > 0) t = t.slice(0, bar).trim();
    t = t.replace(new RegExp('\\s+[-–—/／]\\s+.*' + SITE_WORDS + '.*$', 'gi'), '').trim();
    t = t.replace(/\s*[-–—]\s*(Wikipedia|ウィキペディア)\s*$/gi, '').trim();
    t = t.replace(/\s*の\s*(育て方|育てかた|栽培方法|栽培|育成|管理方法|管理|お手入れ|手入れ|剪定方法|剪定|植え替え|植え付け|増やし方|殖やし方|挿し木|種類|品種一覧|品種|特徴|花言葉|基本情報|魅力|写真|画像|図鑑|通販|販売|苗|楽しみ方|育て方のコツ)([・、と&＆\s]|[!！?？]|$).*$/g, '').trim();
    t = t.replace(/\s*(とは|について|って何|ってどんな)([\s!！?？。、].*|$)$/g, '').trim();
    t = t.replace(/^(【[^】]*】|\[[^\]]*\])\s*/g, '').trim();
    t = t.replace(/[(（][^)）]*$/g, '').trim();
    t = trimChars(t, ' 　・-|｜:：~〜～');
    return t === '' ? s.trim() : t;
  }
  function cleanTitle(s) {
    if (!s) return '';
    s = cleanPageTitle(nfkc(s));
    s = s.replace(/^(【楽天市場】|楽天市場[:：]|Amazon(\.co\.jp)?\s*[:：]|amazon\.co\.jp[:：]|Yahoo!ショッピング[:：]?)\s*/gi, '');
    s = s.replace(/\s*[|｜:：\-–—]\s*(楽天市場|Amazon.*|Yahoo!ショッピング|ヤフーショッピング|PayPayモール|メルカリ|Creema|minne|楽天|通販|オンラインショップ|公式.*)\s*$/gi, '');
    s = s.replace(/\s*[:：]\s*(ホーム＆キッチン|花・ガーデン・DIY|ガーデニング|DIY・工具・ガーデン)\s*$/g, '');
    s = s.replace(/【[^】]*】|\[[^\]]*\]|≪[^≫]*≫|《[^》]*》|★+|☆+|◆|◇|■|□|●|○|♪/g, ' ');
    s = s.replace(/[¥￥]\s*[\d,]+円?|[\d,]+\s*円(\s*\(税込\))?|(x|×|✕)\s*\d+\s*(個|点|本|鉢)?$|数量\s*[:：]?\s*\d+/g, ' ');
    s = s.replace(/(送料無料|送料込み?|ポイント\d+倍|あす楽|即日発送|期間限定|数量限定|限定品|SALE|セール|お買い得|おすすめ|オススメ|人気|新入荷|再入荷|予約|ギフト|プレゼント|母の日|父の日|敬老の日|誕生日)/gi, ' ');
    return trimChars(s.replace(/\s+/g, ' '), ' ・/-,、。|');
  }
  const removers = new Map();
  function removeWords(s, words) {
    if (!removers.has(words)) removers.set(words, [...words].sort((a, b) => b.length - a.length).map(w =>
      /^[ァ-ヶー・]+$/.test(w) ? new RegExp('(?<![ァ-ヶー・])' + esc(w) + '(?![ァ-ヶー])', 'g') : new RegExp(esc(w), 'g')));
    for (const re of removers.get(words)) s = s.replace(re, ' ');
    return s;
  }
  function tidy(s) {
    s = trimChars(s.replace(/\s+/g, ' '), ' ・/-,、。(（:：~〜|｜_+&');
    while (/[)）]$/.test(s)) {
      if ((s.match(/[(（]/g) || []).length >= (s.match(/[)）]/g) || []).length) break;
      s = s.slice(0, -1).trimEnd();
    }
    return s;
  }
  const base = e => e.name.split('（')[0];
  function cleanCultivar(cultivar, plantName) {
    if (!cultivar || !cultivar.trim()) return '';
    let s = cleanTitle(cultivar);
    const outside = tidy(s.replace(/[(（][^()（）]*[)）]/g, ' '));
    if (outside !== '') s = outside;
    s = s.replace(/[「」『』'‘’"“”〈〉<>]/g, ' ');
    s = s.replace(SIZE_RE, ' ');
    s = removeWords(s, DESCRIPTORS);
    s = removeWords(s, TYPE_WORDS);
    s = s.replace(/(19|20)\d\d\s*年(産|春|秋|度)?/g, ' ');
    if (plantName) { const n = plantName.trim(); if (n.length >= 2) s = s.split(n).join(' '); }
    const head = s.trim().split(' ');
    if (head.length >= 2) {
      const e = match(head[0]), h = normalize(head[0]);
      if (e && !normalize(head.slice(1).join('')).includes(h)) {
        const itself = e.aliases.some(a => normalize(a) === h) && base(e) !== head[0] && h.length > 4;
        if (!itself) s = head.slice(1).join(' ');
      }
    }
    s = tidy(s);
    if (s.length === 0 || s.length < 2 && !new RegExp('^[' + KANJI + ']$').test(s)) return '';
    const ns = normalize(s);
    if (plantName) {
      const pe = match(plantName);
      if (ns === normalize(plantName) || pe && ns === normalize(base(pe))) return '';
    } else if (entries.some(x => normalize(base(x)) === ns)) return '';
    if (/^[\d\s.,]+$/.test(s)) return '';
    return s.length > 40 ? s.slice(0, 40).trim() : s;
  }
  function splitName(title) {
    let s = cleanTitle(title), cultivar = '';
    const q = /[「『'‘""“]([^」』'’""”]{2,30})[」』'’""”]/.exec(s);
    if (q) { cultivar = q[1].trim(); s = (s.slice(0, q.index) + ' ' + s.slice(q.index + q[0].length)).trim(); }
    s = s.replace(SIZE_RE, ' ');
    s = removeWords(s, DESCRIPTORS);
    s = s.replace(/[(（][A-Za-z0-9 .,'&\-]*[)）]/g, ' ').replace(/[()（）]\s*[()（）]/g, ' ');
    s = tidy(s);
    if (s.length === 0) return [tidy(cleanTitle(title)), cleanCultivar(cultivar)];
    if (cultivar === '') {
      const p = s.split(' ');
      if (p.length >= 2 && match(p[0])) return [p[0], cleanCultivar(p.slice(1).join(' '), p[0])];
    }
    if (s.length > 40) s = s.slice(0, 40).trim();
    return [s, cleanCultivar(cultivar, s)];
  }

  // ------------------------------------------------------------ 話して登録
  const plainName = e => normalize(e.name.replace(/（.*?）|\(.*?\)/g, ''));
  function isPlantName(w) {
    const n = normalize(w);
    if (n.length < 2) return false;
    return entries.some(e => { const name = plainName(e); return name === n || e.termSet.has(n) && (name.endsWith(n) || name.startsWith(n)); });
  }
  const isTerm = w => !!match(w) && isPlantName(w);
  const isHira = c => c >= 'ぁ' && c <= 'ゖ';

  function addSpoken(list, piece) {
    let t = piece.replace(/\s+/g, ' ').trim();
    t = t.replace(new RegExp('(?<=[^' + HIRA + '])[をもはがねとや]$'), '').trim();
    t = trimChars(t, '「」"\' ・');
    const d = t.replace(/\s*(苗木|苗|木|鉢植え|寄せ植え|鉢|株|ポット苗|ポット)$/, '').trim();
    if (d.length >= 2) t = d;
    if (t.length < 2) return;
    const words = t.split(' ');
    let cur = [words[0]];
    for (const w of words.slice(1)) {
      let split = false;
      if (isPlantName(w)) {
        const joined = cur.join('') + w, je = match(joined);
        const same = je && je.termSet.has(normalize(joined));
        const ce = match(cur.join(' ')), we = match(w);
        split = !same && (cur.length >= 2 || ce && we && ce !== we);
      }
      if (split) { list.push(cur.join(' ')); cur = []; }
      cur.push(w);
    }
    list.push(cur.join(' '));
  }
  function splitSpoken(text) {
    const list = [];
    if (!text || !text.trim()) return list;
    let s = nfkc(text);
    s = s.replace(/(えーっと|えーと|えっと|ええと|えー|あのー|うーん|うんと)/g, '、');
    s = s.replace(/[をもは]?\s*(登録|追加|入れ|いれ)(して|する|したい|しといて|しておいて|お願い|て)?(ください|下さい|ほしい|欲しい|ね|くれる|もらえる|します|お願いします)?[。.!！?？]?/g, '、');
    s = s.replace(/(お願いします|お願い|ください|下さい|ですね|でした|です)/g, '、');
    s = s.replace(/(それから|それと|あとは|そして|さらに|および|及び|ならびに|または|あるいは|あと)/g, '、');
    s = s.replace(/(\d+|[一二三四五六七八九十]|ひと|ふた|みっ|よっ)\s*(つ|株|鉢|本|個|ポット|苗|球)/g, ' ');
    s = s.replace(/品種(名)?\s*(は|が|の)?/g, ' ');
    s = s.replace(new RegExp('(?<=[^' + HIRA + '\\s、])の(?=[^' + HIRA + '\\s、])', 'g'), ' ');
    for (const part of s.split(/[、,，。.\n\r;；/／]+/)) {
      const start = list.length, tok = part.split(/([とや])/);
      let cur = tok[0];
      for (let i = 1; i + 1 < tok.length; i += 2) {
        const next = tok[i + 1], l = cur.trimEnd(), r = next.trimStart();
        const kana = l && r && isHira(l[l.length - 1]) && isHira(r[0]);
        const split = l.trim().length >= 2 && r.trim().length >= 2 && (!kana || match(l) || match(r) || l.trim().length >= 3 && r.trim().length >= 3);
        if (split) { addSpoken(list, cur); cur = next; } else cur += tok[i] + next;
      }
      addSpoken(list, cur);
      if (start > 0 && list.length > start) {
        const a = list[start - 1], b = list[start];
        if (!a.includes(' ') && !b.includes(' ') && isTerm(a) && !isTerm(b) && match(a) === match(b)) { list[start - 1] = a + ' ' + b; list.splice(start, 1); }
      }
    }
    return list;
  }
  function fromSpoken(text, genres) {
    const list = [];
    for (const piece of splitSpoken(text)) {
      let [name, cultivar] = splitName(piece);
      if (cultivar === '' && !name.includes(' ')) {
        const k = namePrefix(name);
        if (k > 0) { cultivar = cleanCultivar(name.slice(k).trim(), name.slice(0, k)); name = name.slice(0, k); }
      }
      if (name) list.push({ name, cultivar, genre: guessGenre(name + ' ' + cultivar, genres) });
    }
    return list;
  }

  // ------------------------------------------------------------ 商品タグ
  const CJK = HIRA + KATA + KANJI + 'ー・';
  const joinCjk = s => s.replace(new RegExp('(?<=[' + CJK + '])\\s+(?=[' + CJK + '])', 'g'), '');
  const skip = l => SKIP_WORDS.some(w => l.includes(w));
  function tagLines(text) {
    const lines = distinct((text || '').replace(/\r/g, '').split('\n').map(l => joinCjk(nfkc(l)).trim()).filter(l => l.length >= 2 && !/^[^\p{L}\p{Mn}\p{Pc}]+$/u.test(l)));
    const score = new Map(lines.map(l => [l, plantScore(l) * 10 + (/[ァ-ヶー]{3,}/.test(l) ? 5 : 0) - (skip(l) ? 20 : 0) - Math.max(0, l.length - 25)]));
    return lines.sort((a, b) => score.get(b) - score.get(a));
  }
  function inLines(lines, plantName) {
    const entry = plantName ? match(plantName) : null;
    for (const l of lines) {
      const n = loose(l);
      if (entry) {
        const hit = cultivars.filter(x => (x.name === plantName || x.key === entry.key) && (x.norm === n || x.norm.length >= 4 && n.includes(x.norm))).sort((a, b) => b.norm.length - a.norm.length)[0];
        if (hit) return hit;
      } else if (n.length >= 3) {
        const same = cultivars.filter(x => x.norm === n);
        if (same.length && distinct(same.map(x => x.name)).length === 1) return same[0];
      }
    }
    return null;
  }
  const KANA_NAME = /^[ァ-ヶー・\s]{3,24}$/;
  function fromTag(text) {
    const tag = { name: '', cultivar: '', lines: tagLines(text).filter(l => l.length <= 40 && new RegExp('[' + HIRA + KATA + KANJI + 'A-Za-z]{2,}').test(l)).slice(0, 12) };
    if (!tag.lines.length) return tag;
    const usable = tag.lines.filter(l => !skip(l)), plain = usable.find(isPlantName);
    for (const l of usable) {
      let [n, c] = splitName(l);
      if (c === '') { const k = namePrefix(n); if (k > 0 && KANA_NAME.test(n.slice(k))) { c = cleanCultivar(n.slice(k), n.slice(0, k)); n = n.slice(0, k); } }
      if (c !== '' && match(n) && n.length <= 20) { tag.name = n; tag.cultivar = c; return tag; }
    }
    const known = inLines(usable, plain);
    if (known) { tag.name = plain || known.name; tag.cultivar = known.cultivar; return tag; }
    if (plain) {
      tag.name = plain;
      const order = (text || '').replace(/\r/g, '').split('\n').map(l => joinCjk(nfkc(l)).trim()).filter(Boolean), i = order.indexOf(plain);
      const next = i >= 0 ? order[i + 1] || '' : '';
      if (KANA_NAME.test(next) && !match(next) && usable.includes(next)) tag.cultivar = cleanCultivar(next, plain);
      return tag;
    }
    const first = usable.find(l => plantScore(l) >= 3);
    if (first) [tag.name, tag.cultivar] = splitName(first);
    return tag;
  }
  function pickLine(line, now) {
    const t = fromTag(line);
    if (t.cultivar || t.name && isPlantName(t.name)) return [t.name, t.cultivar];
    const [name, cultivar] = splitName(line);
    return cultivar === '' && now && isPlantName(now) ? [now, name] : [name, cultivar];
  }

  // ------------------------------------------------------------ 品種名から候補
  const COMMON = ['バラ', 'クレマチス', 'アジサイ', 'クリスマスローズ', 'ギボウシ', 'ヒューケラ', 'チューリップ', 'ダリア'];
  function nearlySame(a, b) {
    if (Math.abs(a.length - b.length) > 1) return false;
    let i = 0;
    while (i < a.length && i < b.length && a[i] === b[i]) i++;
    return a.slice(a.length >= b.length ? i + 1 : i) === b.slice(b.length >= a.length ? i + 1 : i);
  }
  function rank(q, t) {
    if (t === q) return 0;
    if (t.startsWith(q)) return 1;
    if (q.length >= 2 && t.includes(q)) return 2;
    return q.length >= 5 && nearlySame(q, t) ? 3 : -1;
  }
  const dupKey = (name, cultivar) => normalize(name) + '|' + normalize(cultivar);
  const entryOf = p => p.catalog === '-' ? null : p.catalog ? get(p.catalog) : match((p.name || '') + ' ' + (p.cultivar || ''));

  function findCultivar(text, plants, genres, prefer, max) {
    const typed = trimChars((text || '').trim(), '「」\'"、。').trim(), q = loose(typed);
    if (!q) return [];
    let found = [];
    const seen = new Set(), id = (n, c) => normalize(n) + '|' + loose(c);
    for (const p of plants) {
      if (!p.cultivar) continue;
      const r = rank(q, loose(p.cultivar)), k = id(p.name, p.cultivar);
      if (r < 0 || seen.has(k)) continue;
      seen.add(k);
      found.push({ hit: { name: p.name, cultivar: p.cultivar, genre: p.genre, catalog: p.catalog || '', owned: true }, r });
    }
    const ownedEntries = new Set(found.map(f => { const e = entryOf(f.hit); return e ? e.key + '|' + loose(f.hit.cultivar) : ''; }));
    for (const it of cultivars) {
      const r = rank(q, it.norm), k = id(it.name, it.cultivar);
      if (r < 0 || ownedEntries.has(it.key + '|' + it.norm) || seen.has(k)) continue;
      seen.add(k);
      const g = (get(it.key) || {}).genre || '', full = it.name + ' ' + it.cultivar, m = match(full);
      found.push({ hit: { name: it.name, cultivar: it.cultivar, genre: genres.includes(g) ? g : guessGenre(full, genres), catalog: m && m.key === it.key ? '' : it.key }, r });
    }
    if (found.some(f => f.r < 3)) found = found.filter(f => f.r < 3);
    const result = found.sort(by(f => f.r, f => f.hit.name === prefer ? 0 : 1, f => f.hit.cultivar.length)).map(f => f.hit).slice(0, max || 12);
    const spoken = fromSpoken(typed, genres), me = match(typed);
    const isPlant = me && me.termSet.has(normalize(typed)) && !cultivars.some(x => x.norm === q);
    if (spoken.length === 1 && (spoken[0].cultivar || isPlant)) {
      const c = spoken[0];
      if (!result.some(h => id(h.name, h.cultivar) === id(c.name, c.cultivar)))
        result.unshift({ name: c.name, cultivar: c.cultivar, genre: c.genre, catalog: '', owned: plants.some(p => dupKey(p.name, p.cultivar) === dupKey(c.name, c.cultivar)) });
      return result;
    }
    if (typed.length >= 2 && !found.some(f => f.r === 0)) {
      const counts = new Map();
      for (const p of plants) if (!p.status && p.cultivar) counts.set(p.name, (counts.get(p.name) || 0) + 1);
      const mine = [...counts].sort((a, b) => b[1] - a[1]).map(x => x[0]);
      for (const n of distinct([prefer || '', ...mine, ...COMMON].filter(Boolean)).slice(0, 8)) {
        const e = match(n), auto = match(n + ' ' + typed), o = plants.find(p => p.name === n && genres.includes(p.genre));
        result.push({ name: n, cultivar: typed, guess: true, genre: o ? o.genre : guessGenre(n, genres), catalog: e && e !== auto && e.genre !== (auto || {}).genre ? e.key : '' });
      }
    }
    return result;
  }

  const HEAT = ['不明', '弱い', 'やや弱い', '普通', 'やや強い', '強い'];
  const coldLevel = c => c == null ? 0 : c <= -10 ? 4 : c <= -3 ? 3 : c <= 3 ? 2 : 1;
  const COLD = ['不明', '弱い', 'やや弱い', 'やや強い', '強い'];
  const temp = c => (c > 0 ? '+' : '') + c + '℃';

  root.Core = {
    load, entries, care, tasks, cultivars, get, normalize, loose, match, namePrefix, guessGenre, plantScore, splitName, splitSpoken, fromSpoken, fromTag, pickLine,
    findCultivar, isPlantName, dupKey, entryOf, HEAT, COLD, coldLevel, temp, distinct, by,
    GENRES: ['樹木', '果樹', 'バラ', 'クレマチス', 'オージープランツ', '宿根草', '一年草', '球根', '多肉・サボテン', '観葉植物', 'ハーブ・野菜', 'グラス・シダ', 'つる植物', 'その他'],
  };
})(typeof window === 'undefined' ? globalThis : window);
