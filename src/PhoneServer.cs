using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using UiKit;

namespace GardenZukan
{
    /// <summary>
    /// スマホから話して登録するための小さな Web サーバー。
    /// 家の Wi-Fi の中だけで動く（このパソコンのアプリが起動している間）。アドレスには合言葉が入っていて、知らない人は使えない
    /// </summary>
    public class PhoneServer : IDisposable
    {
        TcpListener listener;
        volatile bool running;
        public readonly int Port;
        readonly string token;

        /// <summary>話した文から候補を作る（name, cultivar, genre, entry, dup）</summary>
        public Func<string, List<Dictionary<string, object>>> Preview;
        /// <summary>登録して、結果の文を返す</summary>
        public Func<List<Candidate>, string> Add;
        public Func<IList<string>> Genres;
        /// <summary>スマホから登録したとき（ほかのスレッドから呼ばれる）</summary>
        public event Action<string> Logged;

        public PhoneServer(int port, string token)
        {
            Port = port;
            this.token = token;
        }

        public void Start()
        {
            listener = new TcpListener(IPAddress.Any, Port);
            listener.Start();
            running = true;
            new Thread(Loop) { IsBackground = true, Name = "PhoneServer" }.Start();
        }

        public void Dispose()
        {
            running = false;
            try { listener?.Stop(); } catch { }
        }

        int active;
        const int MaxConnections = 64;
        /// <summary>話した文として受け付ける長さ（これより長い分は使わない）</summary>
        public const int MaxText = 2000;

        void Loop()
        {
            while (running)
            {
                TcpClient c;
                try { c = listener.AcceptTcpClient(); }
                catch { if (!running) return; Thread.Sleep(200); continue; }
                // 接続ごとに専用のスレッド（スマホのブラウザが先回りで開く空の接続に、ほかの要求を待たせない）
                if (Interlocked.Increment(ref active) > MaxConnections) { Interlocked.Decrement(ref active); try { c.Close(); } catch { } continue; }
                new Thread(() => { try { Handle(c); } finally { Interlocked.Decrement(ref active); } }) { IsBackground = true }.Start();
            }
        }

        // ------------------------------------------------------------ HTTP

        void Handle(TcpClient c)
        {
            using (c)
            {
                try
                {
                    c.ReceiveTimeout = 5000;    // 何も送ってこない接続は早めに切る
                    c.SendTimeout = 10000;
                    var stream = c.GetStream();
                    var remote = (c.Client.RemoteEndPoint as IPEndPoint)?.Address;
                    if (remote == null || !IsHomeNetwork(remote)) { Send(stream, 403, "text/plain", "forbidden"); return; }
                    if (!ReadRequest(stream, out var method, out var path, out var body)) return;
                    path = path.Split('?')[0];
                    var root = "/" + token;
                    if (method == "GET" && (path == root || path == root + "/"))
                        Send(stream, 200, "text/html", Page.Replace("__GENRES__", Json.Serialize(Genres().Cast<object>().ToList()).Replace("</", "<\\/")));
                    else if (method == "POST" && (path == root + "/parse" || path == root + "/add"))
                    {
                        object result;
                        try
                        {
                            result = path.EndsWith("/parse")
                                ? new Dictionary<string, object> { ["items"] = Preview(body.Length > MaxText ? body.Substring(0, MaxText) : body).Take(60).Cast<object>().ToList() }
                                : new Dictionary<string, object> { ["message"] = DoAdd(body) };
                        }
                        catch (Exception ex) { Send(stream, 400, "application/json", Json.Serialize(new Dictionary<string, object> { ["error"] = "うまく受け取れませんでした（" + ex.GetType().Name + "）" })); return; }
                        Send(stream, 200, "application/json", Json.Serialize(result));
                    }
                    else if (method == "GET" && path == root + "/icon.svg")
                        Send(stream, 200, "image/svg+xml", Icon);
                    else
                        Send(stream, 404, "text/plain; charset=utf-8", "アドレスが違います。パソコンのアプリの「スマホから話して登録」の QR コードを読み取ってください。");
                }
                catch (Exception) { }
            }
        }

        string DoAdd(string body)
        {
            var list = new List<Candidate>();
            if (Json.Parse(body) is Dictionary<string, object> d && d.TryGetValue("items", out var v) && v is List<object> items)
                foreach (var o in items.OfType<Dictionary<string, object>>())
                {
                    string S(string k) => o.TryGetValue(k, out var x) ? Convert.ToString(x)?.Trim() ?? "" : "";
                    var c = new Candidate
                    {
                        Name = S("name"), Cultivar = S("cultivar"), Genre = S("genre"),
                        Source = "手動", SourceDetail = "スマホで登録", Date = DateTime.Today.ToString("yyyy-MM-dd"), Checked = true,
                    };
                    if (c.Name.Length > 0 && c.Name.Length <= 60 && c.Cultivar.Length <= 60) list.Add(c);
                }
            if (list.Count == 0) return "登録する植物がありません（名前は 60 文字まで）";
            if (list.Count > 50) list = list.Take(50).ToList();
            var msg = Add(list);
            Logged?.Invoke(msg);
            return msg;
        }

        static bool ReadRequest(NetworkStream s, out string method, out string path, out string body)
        {
            method = path = body = "";
            var buf = new MemoryStream();
            var one = new byte[4096];
            var headerEnd = -1;
            while (headerEnd < 0)
            {
                var n = s.Read(one, 0, one.Length);
                if (n <= 0) return false;
                buf.Write(one, 0, n);
                if (buf.Length > 16 * 1024) return false;
                headerEnd = IndexOf(buf.GetBuffer(), (int)buf.Length, "\r\n\r\n");
            }
            var all = buf.ToArray();
            var head = Encoding.ASCII.GetString(all, 0, headerEnd);
            var lines = head.Split(new[] { "\r\n" }, StringSplitOptions.None);
            var first = lines[0].Split(' ');
            if (first.Length < 2) return false;
            method = first[0];
            path = Uri.UnescapeDataString(first[1]);
            var len = 0;
            foreach (var l in lines.Skip(1))
            {
                var m = Regex.Match(l, @"^content-length:\s*(\d+)", RegexOptions.IgnoreCase);
                if (m.Success) len = int.Parse(m.Groups[1].Value);
            }
            if (len > 64 * 1024) return false;
            var bodyBytes = new MemoryStream();
            bodyBytes.Write(all, headerEnd + 4, all.Length - headerEnd - 4);
            while (bodyBytes.Length < len)
            {
                var n = s.Read(one, 0, Math.Min(one.Length, len - (int)bodyBytes.Length));
                if (n <= 0) break;
                bodyBytes.Write(one, 0, n);
            }
            body = Encoding.UTF8.GetString(bodyBytes.ToArray());
            return true;
        }

        static int IndexOf(byte[] b, int len, string pat)
        {
            for (var i = 0; i + pat.Length <= len; i++)
            {
                var ok = true;
                for (var j = 0; j < pat.Length && ok; j++) ok = b[i + j] == pat[j];
                if (ok) return i;
            }
            return -1;
        }

        static void Send(Stream s, int code, string type, string text)
        {
            var body = Encoding.UTF8.GetBytes(text);
            if (!type.Contains("charset")) type += "; charset=utf-8";
            var status = code == 200 ? "OK" : code == 400 ? "Bad Request" : code == 403 ? "Forbidden" : "Not Found";
            var head = "HTTP/1.1 " + code + " " + status + "\r\nContent-Type: " + type + "\r\nContent-Length: " + body.Length +
                "\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nReferrer-Policy: no-referrer\r\nConnection: close\r\n\r\n";
            var h = Encoding.ASCII.GetBytes(head);
            s.Write(h, 0, h.Length);
            s.Write(body, 0, body.Length);
            s.Flush();
        }

        /// <summary>家の中のネットワーク（プライベートアドレス）からのアクセスか</summary>
        public static bool IsHomeNetwork(IPAddress a)
        {
            if (a.IsIPv4MappedToIPv6) a = a.MapToIPv4();
            if (IPAddress.IsLoopback(a)) return true;
            if (a.AddressFamily == AddressFamily.InterNetworkV6) return a.IsIPv6LinkLocal || a.IsIPv6SiteLocal || (a.GetAddressBytes()[0] & 0xFE) == 0xFC;
            var b = a.GetAddressBytes();
            return b[0] == 10 || b[0] == 192 && b[1] == 168 || b[0] == 172 && b[1] >= 16 && b[1] <= 31 || b[0] == 169 && b[1] == 254
                || b[0] == 100 && b[1] >= 64 && b[1] <= 127;   // Tailscale などの VPN（外出先から家のパソコンへ）
        }

        /// <summary>このパソコンの家の中のアドレス（Wi-Fi・有線のものを先に）</summary>
        public static List<string> LocalAddresses()
        {
            var list = new List<(string ip, int score)>();
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback || ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                    IPInterfaceProperties props;
                    try { props = ni.GetIPProperties(); } catch { continue; }
                    var hasGateway = false;
                    try { hasGateway = props.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)); } catch { }
                    var virt = Regex.IsMatch(ni.Description + " " + ni.Name, "virtual|vmware|hyper-v|vethernet|virtualbox|wsl|docker|vpn|tap|bluetooth", RegexOptions.IgnoreCase);
                    foreach (var ua in props.UnicastAddresses)
                    {
                        var a = ua.Address;
                        if (a.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(a) || a.ToString().StartsWith("169.254.")) continue;
                        var vpn = a.GetAddressBytes()[0] == 100;
                        list.Add((a.ToString(), (hasGateway ? 0 : 2) + (virt || vpn ? 4 : 0) + (ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ? 0 : 1) + (IsHomeNetwork(a) ? 0 : 20)));
                    }
                }
            }
            catch { }
            return list.OrderBy(x => x.score).Select(x => x.ip).Distinct().ToList();
        }

        public static string NewToken()
        {
            const string chars = "abcdefghijkmnpqrstuvwxyz23456789";
            var bytes = new byte[12];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(bytes);
            return new string(bytes.Select(b => chars[b % chars.Length]).ToArray());
        }

        // ------------------------------------------------------------ スマホのページ

        const string Icon = "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 64 64'><rect width='64' height='64' rx='14' fill='#2f6b45'/><path d='M32 50V28M32 36c-10 0-16-6-16-16 10 0 16 6 16 16zm0-4c0-10 6-16 16-16 0 10-6 16-16 16z' stroke='#e9f5ec' stroke-width='4' fill='none' stroke-linecap='round'/></svg>";

        const string Page = @"<!DOCTYPE html>
<html lang=""ja""><head><meta charset=""utf-8"">
<meta name=""viewport"" content=""width=device-width,initial-scale=1,viewport-fit=cover"">
<meta name=""theme-color"" content=""#1b2a20""><meta name=""apple-mobile-web-app-capable"" content=""yes"">
<meta name=""apple-mobile-web-app-title"" content=""話して登録"">
<link rel=""icon"" href=""icon.svg""><link rel=""apple-touch-icon"" href=""icon.svg"">
<title>話して登録 - ガーデニング図鑑</title>
<style>
:root{--bg:#141a16;--panel:#1d2620;--line:#2c3a30;--text:#e8efe9;--sub:#9fb2a4;--accent:#5fbf7f;--amber:#e0a84a;--dim:#6d7d71}
*{box-sizing:border-box}body{margin:0;background:var(--bg);color:var(--text);font:16px/1.5 system-ui,-apple-system,'Hiragino Sans','Noto Sans JP',sans-serif;padding:16px 14px calc(24px + env(safe-area-inset-bottom))}
h1{font-size:20px;margin:0 0 4px}p.note{color:var(--sub);font-size:13px;margin:0 0 12px}
textarea{width:100%;min-height:110px;font:18px/1.5 inherit;font-family:inherit;color:var(--text);background:var(--panel);border:1px solid var(--line);border-radius:12px;padding:12px;resize:vertical}
textarea:focus{outline:2px solid var(--accent);border-color:transparent}
.items{margin:12px 0;display:flex;flex-direction:column;gap:8px}
.item{background:var(--panel);border:1px solid var(--line);border-radius:12px;padding:10px;display:grid;grid-template-columns:32px 1fr;gap:6px 8px;align-items:center}
.item.off{opacity:.55}.item input[type=checkbox]{width:24px;height:24px;accent-color:var(--accent)}
.fields{display:grid;grid-template-columns:1fr 1fr;gap:6px}.fields input,.fields select{width:100%;font:15px inherit;font-family:inherit;color:var(--text);background:var(--bg);border:1px solid var(--line);border-radius:8px;padding:7px}
.fields select{grid-column:1/3}.entry{grid-column:2;font-size:13px;color:var(--accent)}.entry.none{color:var(--dim)}.entry.dup{color:var(--amber)}
button{position:sticky;bottom:calc(10px + env(safe-area-inset-bottom));box-shadow:0 4px 18px #0008;width:100%;font:bold 18px inherit;font-family:inherit;padding:14px;border:0;border-radius:12px;background:var(--accent);color:#0d1a12}
button:disabled{background:var(--line);color:var(--dim)}
.msg{margin:12px 0;padding:10px 12px;border-radius:10px;background:#21402c;color:#cfeed9;font-size:14px;display:none}.msg.err{background:#4a2323;color:#f3cccc}
.hist{margin-top:16px;color:var(--sub);font-size:13px}.hist div{padding:4px 0;border-top:1px solid var(--line)}
</style></head><body>
<h1>🌱 話して登録</h1>
<p class=""note"">入力欄をタップして、キーボードの <b>🎤 マイク</b>で「アジサイのアナベルと、バラのアイスバーグと、ミモザ」のように話してください。「と」「、」「それから」で区切ると、いくつでもまとめて登録できます。植物名・品種名・ジャンルは自動で入ります。</p>
<textarea id=""t"" maxlength=""2000"" placeholder=""ここをタップしてマイクで話す"" autofocus></textarea>
<div class=""items"" id=""items""></div>
<button id=""add"" disabled>登録する</button>
<div class=""msg"" id=""msg""></div>
<div class=""hist"" id=""hist""></div>
<script>
const base=location.pathname.replace(/\/$/,''),genres=__GENRES__;
const t=document.getElementById('t'),box=document.getElementById('items'),btn=document.getElementById('add'),msg=document.getElementById('msg'),hist=document.getElementById('hist');
let items=[],timer=null,seq=0;
function show(text,err){msg.textContent=text;msg.className='msg'+(err?' err':'');msg.style.display='block'}
const offline='パソコンのアプリにつながりません。パソコンでガーデニング図鑑が起動しているか、スマホが同じ Wi-Fi につながっているか確かめてください。';
t.addEventListener('input',()=>{clearTimeout(timer);timer=setTimeout(preview,450)});
async function preview(){
  const text=t.value.trim(),my=++seq;
  if(!text){items=[];render();return}
  try{const r=await fetch(base+'/parse',{method:'POST',body:text});const j=await r.json();if(my!==seq)return;if(j.error){show(j.error,true);return}items=j.items.map(x=>Object.assign(x,{on:!x.dup}));render()}
  catch(e){show(offline,true)}
}
function render(){
  box.innerHTML='';
  items.forEach(it=>{
    const d=document.createElement('div');d.className='item'+(it.on?'':' off');
    const cb=document.createElement('input');cb.type='checkbox';cb.checked=it.on;cb.onchange=()=>{it.on=cb.checked;d.classList.toggle('off',!it.on);count()};
    const f=document.createElement('div');f.className='fields';
    const n=document.createElement('input');n.value=it.name;n.placeholder='植物名';n.oninput=()=>it.name=n.value;
    const c=document.createElement('input');c.value=it.cultivar;c.placeholder='品種名';c.oninput=()=>it.cultivar=c.value;
    const g=document.createElement('select');genres.forEach(x=>{const o=document.createElement('option');o.textContent=x;o.selected=x===it.genre;g.appendChild(o)});g.onchange=()=>it.genre=g.value;
    f.append(n,c,g);
    const e=document.createElement('div');e.className='entry'+(it.dup?' dup':it.entry?'':' none');
    e.textContent=(it.dup?'登録済み・':'')+(it.entry?'図鑑: '+it.entry:'図鑑にありません（名前だけ登録します）');
    d.append(cb,f,document.createElement('span'),e);box.appendChild(d);
  });
  count();
}
function count(){const n=items.filter(x=>x.on&&x.name.trim()).length;btn.disabled=n===0;btn.textContent=n?n+' 件を登録する':'登録する'}
btn.onclick=async()=>{
  clearTimeout(timer);
  const list=items.filter(x=>x.on&&x.name.trim()).map(x=>({name:x.name,cultivar:x.cultivar,genre:x.genre}));
  if(!list.length)return;
  btn.disabled=true;
  try{
    const r=await fetch(base+'/add',{method:'POST',body:JSON.stringify({items:list})});const j=await r.json();
    if(j.error){show(j.error,true);btn.disabled=false;return}
    show('✓ '+j.message+'。続けて次を話せます。');
    const h=document.createElement('div');h.textContent=new Date().toLocaleTimeString('ja-JP',{hour:'2-digit',minute:'2-digit'})+'  '+list.map(x=>x.name+(x.cultivar?'「'+x.cultivar+'」':'')).join('、');hist.prepend(h);
    t.value='';items=[];render();t.focus();
  }catch(e){show(offline,true);btn.disabled=false}
};
</script></body></html>";
    }

    /// <summary>パソコン側の画面: 受け付けのオン・オフと、スマホで読み取る QR コード</summary>
    public class PhoneForm : Form
    {
        readonly Settings settings;
        readonly Func<string> start;
        readonly Action stop;
        readonly Func<PhoneServer> server;
        readonly CheckBox chkOn;
        readonly PictureBox pic;
        readonly ComboBox cmbIp;
        readonly TextBox txtUrl;
        readonly Label lblState;
        readonly ListBox log;
        PhoneServer hooked;

        /// <param name="start">受け付けを始める（だめなら理由の文を返す）</param>
        public PhoneForm(Settings settings, Func<string> start, Action stop, Func<PhoneServer> server)
        {
            this.settings = settings;
            this.start = start;
            this.stop = stop;
            this.server = server;
            Ui.Setup(this, "スマホから話して登録", new Size(620, 820));
            var p = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(16, 12, 16, 4) };
            var note = Ui.Note("スマホのブラウザで、話して植物を登録できます。スマホの QR コードの読み取り（カメラ）で下のコードを読むと、登録のページが開きます。\n" +
                "・スマホとこのパソコンが同じ Wi-Fi（家のネットワーク）につながっていて、このアプリが起動している間だけ使えます。\n" +
                "・ページを開いたら、キーボードのマイクで話します。ホーム画面に追加しておくと、次からすぐ開けます。\n" +
                "・初めて受け付けを始めるとき、Windows のファイアウォールの確認が出たら「プライベート ネットワーク」で許可してください。");
            note.MaximumSize = new Size(570, 0);
            p.Controls.Add(note);
            chkOn = new CheckBox { Text = "スマホからの登録を受け付ける（このアプリが起動している間）", AutoSize = true, Checked = settings.PhoneOn, Margin = new Padding(3, 8, 3, 6) };
            chkOn.CheckedChanged += (s, e) => Toggle();
            p.Controls.Add(chkOn);
            lblState = new Label { AutoSize = true, MaximumSize = new Size(570, 0), ForeColor = Theme.P.Sub, Margin = new Padding(3, 0, 3, 6) };
            p.Controls.Add(lblState);
            pic = new PictureBox { Size = new Size(260, 260), SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.White, Margin = new Padding(3, 4, 3, 6) };
            p.Controls.Add(pic);
            var row = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0) };
            row.Controls.Add(new Label { Text = "このパソコンのアドレス", AutoSize = true, ForeColor = Theme.P.Sub, Margin = new Padding(3, 7, 6, 3) });
            cmbIp = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 170 };
            cmbIp.SelectedIndexChanged += (s, e) => ShowUrl();
            row.Controls.Add(cmbIp);
            p.Controls.Add(row);
            txtUrl = new TextBox { ReadOnly = true, Width = 560, Font = Ui.F(10f), Margin = new Padding(3, 4, 3, 4) };
            p.Controls.Add(txtUrl);
            var btns = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 2, 0, 6) };
            var btnOpen = Ui.Button("このパソコンで開いてみる");
            btnOpen.Click += (s, e) => { if (txtUrl.Text != "") Ui.OpenUrl(txtUrl.Text.Replace(cmbIp.Text, "localhost")); };
            var btnNew = Ui.Button("アドレスを作り直す");
            btnNew.Click += (s, e) =>
            {
                if (MessageBox.Show(this, "アドレス（合言葉）を新しくします。スマホでは QR コードを読み直してください（ホーム画面に追加したものも作り直し）。", Text, MessageBoxButtons.OKCancel) != DialogResult.OK) return;
                settings.PhoneToken = PhoneServer.NewToken();
                settings.Save();
                if (settings.PhoneOn) { stop(); Toggle(); } else ShowUrl();
            };
            btns.Controls.Add(btnOpen);
            btns.Controls.Add(btnNew);
            p.Controls.Add(btns);
            p.Controls.Add(new Label { Text = "スマホから登録した植物", AutoSize = true, ForeColor = Theme.P.Sub, Margin = new Padding(3, 6, 3, 2) });
            log = new ListBox { Width = 560, Height = 110, IntegralHeight = false };
            p.Controls.Add(log);

            var close = Ui.Button("閉じる", true);
            close.DialogResult = DialogResult.Cancel;
            CancelButton = close;
            Controls.Add(p);
            Controls.Add(Ui.ButtonRow(close));

            foreach (var ip in PhoneServer.LocalAddresses()) cmbIp.Items.Add(ip);
            if (cmbIp.Items.Count > 0) cmbIp.SelectedIndex = 0;
            Hook();
            ShowState(null);
            FormClosed += (s, e) => { if (hooked != null) hooked.Logged -= OnLogged; };
        }

        void Toggle()
        {
            settings.PhoneOn = chkOn.Checked;
            settings.Save();
            string err = null;
            if (chkOn.Checked) err = start(); else stop();
            if (err != null)
            {
                settings.PhoneOn = false;
                settings.Save();
                chkOn.Checked = false;
            }
            Hook();
            ShowState(err);
        }

        void Hook()
        {
            if (hooked != null) hooked.Logged -= OnLogged;
            hooked = server();
            if (hooked != null) hooked.Logged += OnLogged;
        }

        void OnLogged(string msg)
        {
            if (IsDisposed || !IsHandleCreated) return;
            BeginInvoke((Action)(() => log.Items.Insert(0, DateTime.Now.ToString("HH:mm") + "  " + msg)));
        }

        void ShowState(string err)
        {
            if (err != null) lblState.Text = "受け付けを始められませんでした: " + err;
            else if (server() == null) lblState.Text = "受け付けていません。上のチェックを付けると QR コードが出ます。";
            else if (cmbIp.Items.Count == 0) lblState.Text = "このパソコンの家のネットワークのアドレスが見つかりません。Wi-Fi か有線につながっているか確かめてください。";
            else lblState.Text = "受け付けています（ポート " + server().Port + "）。スマホのカメラで QR コードを読み取ってください。";
            lblState.ForeColor = err != null ? Theme.P.Amber : server() != null ? Theme.P.Accent : Theme.P.Sub;
            ShowUrl();
        }

        void ShowUrl()
        {
            var on = server() != null && cmbIp.SelectedItem != null;
            txtUrl.Text = on ? "http://" + cmbIp.SelectedItem + ":" + server().Port + "/" + settings.PhoneToken : "";
            pic.Image?.Dispose();
            pic.Image = on ? Qr.Image(txtUrl.Text, 8) : null;
            pic.Visible = on;
        }
    }
}
