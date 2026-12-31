package jp.gardenzukan;

import android.Manifest;
import android.app.Activity;
import android.app.PendingIntent;
import android.content.ActivityNotFoundException;
import android.content.BroadcastReceiver;
import android.content.ClipData;
import android.content.Context;
import android.content.Intent;
import android.content.IntentFilter;
import android.content.pm.PackageInstaller;
import android.content.pm.PackageManager;
import android.graphics.Bitmap;
import android.graphics.BitmapFactory;
import android.graphics.Matrix;
import android.media.ExifInterface;
import android.net.ConnectivityManager;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.provider.MediaStore;
import android.provider.Settings;
import android.speech.RecognizerIntent;
import android.util.Base64;
import android.webkit.JavascriptInterface;
import android.webkit.PermissionRequest;
import android.webkit.ValueCallback;
import android.webkit.WebChromeClient;
import android.webkit.WebResourceRequest;
import android.webkit.WebResourceResponse;
import android.webkit.WebView;
import android.webkit.WebViewClient;

import androidx.core.content.ContextCompat;
import androidx.core.content.FileProvider;

import com.google.mlkit.vision.common.InputImage;
import com.google.mlkit.vision.text.TextRecognition;
import com.google.mlkit.vision.text.TextRecognizer;
import com.google.mlkit.vision.text.japanese.JapaneseTextRecognizerOptions;

import org.json.JSONArray;
import org.json.JSONObject;

import java.io.ByteArrayInputStream;
import java.io.ByteArrayOutputStream;
import java.io.File;
import java.io.FileInputStream;
import java.io.FileOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.net.HttpURLConnection;
import java.net.InetAddress;
import java.net.URL;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.StandardCopyOption;
import java.security.MessageDigest;
import java.util.ArrayList;
import java.util.List;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

/** 画面は assets の HTML。ここは保存・通信・カメラ・声・文字認識など、端末の機能だけを受け持つ */
public class MainActivity extends Activity {
    /** Android がアプリ内の表示用に取ってある名前（外にはつながらない） */
    static final String ORIGIN = "https://appassets.androidplatform.net/";
    static final int FILES = 1, SPEECH = 2, CAMERA = 3;
    static final String PHOTO = "[0-9A-Za-z_\\-]{1,64}/[0-9A-Za-z_\\-][0-9A-Za-z_\\-.]{0,89}", COVER = "[0-9A-Za-z_\\-]{1,64}";

    WebView web;
    final ExecutorService pool = Executors.newFixedThreadPool(4);
    ValueCallback<Uri[]> chooser;
    Uri shot;
    PermissionRequest live;         // 許可を待っている、画面の中のカメラ
    String speechId, pairing;
    TextRecognizer reader;

    @Override
    protected void onCreate(Bundle saved) {
        super.onCreate(saved);
        clean(new File(getCacheDir(), "shots"));
        apk(BuildConfig.VERSION_NAME).delete();     // 入れ終わった APK
        ContextCompat.registerReceiver(this, installed, new IntentFilter(INSTALLED), ContextCompat.RECEIVER_NOT_EXPORTED);
        web = new WebView(this);
        web.setBackgroundColor(getColor(R.color.back));
        web.getSettings().setJavaScriptEnabled(true);
        web.getSettings().setAllowFileAccess(false);
        web.getSettings().setAllowContentAccess(false);
        web.addJavascriptInterface(new Native(), "Native");
        web.setWebViewClient(new WebViewClient() {
            // 端末の機能を使えるのはアプリの画面だけ。ほかのページは開かない
            @Override public boolean shouldOverrideUrlLoading(WebView v, WebResourceRequest r) { return !r.getUrl().toString().startsWith(ORIGIN); }
            @Override public WebResourceResponse shouldInterceptRequest(WebView v, WebResourceRequest r) { return serve(r.getUrl()); }
        });
        web.setWebChromeClient(new WebChromeClient() {
            @Override public boolean onShowFileChooser(WebView v, ValueCallback<Uri[]> cb, FileChooserParams p) { return choose(cb, p); }
            /** 「同じ角度で撮る」のカメラ。アプリの画面からの、映像だけを許す */
            @Override public void onPermissionRequest(PermissionRequest r) {
                String[] w = r.getResources();
                if (!r.getOrigin().toString().startsWith(ORIGIN.substring(0, ORIGIN.length() - 1)) || w.length != 1 || !PermissionRequest.RESOURCE_VIDEO_CAPTURE.equals(w[0])) { r.deny(); return; }
                if (camera()) { r.grant(w); return; }
                if (live != null) live.deny();
                live = r; requestPermissions(new String[]{Manifest.permission.CAMERA}, CAMERA);
            }
            @Override public void onPermissionRequestCanceled(PermissionRequest r) { if (live == r) live = null; }
        });
        setContentView(web);
        pairing = pairUrl(getIntent());
        web.loadUrl(ORIGIN + "index.html");
    }

    @Override
    protected void onNewIntent(Intent i) {
        super.onNewIntent(i);
        String u = pairUrl(i);
        if (u != null) { pairing = u; js("if(window._ready){const u=Native.pairing();if(u)_pair(u)}"); }
    }

    static String pairUrl(Intent i) {
        Uri u = i == null || (i.getFlags() & Intent.FLAG_ACTIVITY_LAUNCHED_FROM_HISTORY) != 0 ? null : i.getData();
        return u != null && "gardenzukan".equals(u.getScheme()) ? u.getQueryParameter("u") : null;
    }

    @Override
    public void onBackPressed() {
        web.evaluateJavascript("!!(window._back&&_back())", r -> { if (!"true".equals(r)) moveTaskToBack(true); });
    }

    @Override
    protected void onDestroy() {
        unregisterReceiver(installed);
        web.destroy();
        pool.shutdown();
        if (reader != null) reader.close();
        super.onDestroy();
    }

    void js(String code) { runOnUiThread(() -> { if (!isDestroyed()) web.evaluateJavascript(code, null); }); }
    void done(String id, boolean ok, String value) { js("_done(" + JSONObject.quote(id) + "," + ok + "," + JSONObject.quote(value == null ? "" : value) + ")"); }

    // ------------------------------------------------------------ 画面と写真を WebView に渡す
    WebResourceResponse serve(Uri u) {
        String path = u.getPath() == null ? "" : u.getPath().replaceFirst("^/", "");
        try {
            if (!u.toString().startsWith(ORIGIN)) throw new IOException();
            if (path.startsWith("thumbs/")) return new WebResourceResponse("image/jpeg", null, new FileInputStream(thumb(path.substring(7))));
            if (path.startsWith("photos/") || path.startsWith("covers/")) return new WebResourceResponse("image/jpeg", null, new FileInputStream(local(path)));
            String type = path.endsWith(".html") ? "text/html" : path.endsWith(".js") ? "text/javascript" : path.endsWith(".css") ? "text/css" : "text/plain";
            return new WebResourceResponse(type, "utf-8", getAssets().open(path));
        } catch (IOException e) {
            return new WebResourceResponse("text/plain", "utf-8", 404, "Not Found", null, new ByteArrayInputStream(new byte[0]));
        }
    }

    /** photos/植物/名前.jpg・covers/植物 だけを、アプリの中のファイルにする */
    File local(String path) throws IOException {
        if (path.contains("..") || !(path.matches("photos/" + PHOTO) || path.matches("covers/" + COVER))) throw new IOException("ファイル名が正しくありません");
        return new File(getFilesDir(), path);
    }

    /** アルバム用の小さな写真。なければ作って、キャッシュに置く */
    File thumb(String rel) throws IOException {
        File src = local("photos/" + rel), f = new File(getCacheDir(), "thumbs/" + rel);
        if (!src.isFile()) throw new IOException("写真がありません");
        if (f.isFile() && f.lastModified() >= src.lastModified()) return f;
        BitmapFactory.Options o = new BitmapFactory.Options();
        o.inJustDecodeBounds = true;
        BitmapFactory.decodeFile(src.getPath(), o);
        int side = Math.min(o.outWidth, o.outHeight);
        if (side <= 0) throw new IOException("画像を読めませんでした");
        o.inJustDecodeBounds = false;
        o.inSampleSize = 1;
        while (side / (o.inSampleSize * 2) >= 320) o.inSampleSize *= 2;
        Bitmap b = BitmapFactory.decodeFile(src.getPath(), o);
        if (b == null) throw new IOException("画像を読めませんでした");
        // パソコンから来た写真は、向きが撮影情報にだけ入っていることがある
        int way = new ExifInterface(src.getPath()).getAttributeInt(ExifInterface.TAG_ORIENTATION, 1), turn = way == 3 ? 180 : way == 6 ? 90 : way == 8 ? 270 : 0;
        if (turn != 0) { Matrix m = new Matrix(); m.postRotate(turn); b = Bitmap.createBitmap(b, 0, 0, b.getWidth(), b.getHeight(), m, true); }
        ByteArrayOutputStream out = new ByteArrayOutputStream();
        b.compress(Bitmap.CompressFormat.JPEG, 80, out);
        write(f, out.toByteArray());
        return f;
    }

    /** 途中で止まっても壊れないように、別の名前で書いてから置き換える */
    static void write(File f, byte[] data) throws IOException {
        f.getParentFile().mkdirs();
        File tmp = File.createTempFile("write", ".tmp", f.getParentFile());
        try {
            try (FileOutputStream o = new FileOutputStream(tmp)) { o.write(data); o.getFD().sync(); }
            Files.move(tmp.toPath(), f.toPath(), StandardCopyOption.REPLACE_EXISTING, StandardCopyOption.ATOMIC_MOVE);
        } finally { tmp.delete(); }
    }

    static byte[] read(InputStream in, int max) throws IOException {
        ByteArrayOutputStream o = new ByteArrayOutputStream();
        byte[] b = new byte[65536];
        for (int n; (n = in.read(b)) > 0; ) { o.write(b, 0, n); if (o.size() > max) throw new IOException("データが大きすぎます"); }
        return o.toByteArray();
    }

    static void clean(File dir) { File[] l = dir.listFiles(); if (l != null) for (File f : l) f.delete(); }

    // ------------------------------------------------------------ 写真を撮る・選ぶ
    boolean camera() { return checkSelfPermission(Manifest.permission.CAMERA) == PackageManager.PERMISSION_GRANTED; }

    boolean choose(ValueCallback<Uri[]> cb, WebChromeClient.FileChooserParams p) {
        if (chooser != null) chooser.onReceiveValue(null);
        chooser = cb; shot = null;
        // カメラの許可を使うアプリは、カメラのアプリを開くときにも許可が要る
        if (p.isCaptureEnabled() && !camera()) requestPermissions(new String[]{Manifest.permission.CAMERA}, CAMERA);
        else pickFiles(p.isCaptureEnabled(), p.getMode() == WebChromeClient.FileChooserParams.MODE_OPEN_MULTIPLE);
        return true;
    }

    @Override
    public void onRequestPermissionsResult(int code, String[] names, int[] results) {
        super.onRequestPermissionsResult(code, names, results);
        if (code != CAMERA) return;
        boolean ok = camera();
        PermissionRequest r = live; live = null;
        if (r != null) { if (ok) r.grant(new String[]{PermissionRequest.RESOURCE_VIDEO_CAPTURE}); else r.deny(); return; }
        if (chooser == null) return;
        if (ok) { pickFiles(true, false); return; }
        chooser.onReceiveValue(null); chooser = null;
        js("show('カメラの許可がありません。スマホの設定で、このアプリの「カメラ」を許可してください',true)");
    }

    void pickFiles(boolean capture, boolean many) {
        try {
            Intent i;
            if (capture) {
                File f = new File(getCacheDir(), "shots/" + System.currentTimeMillis() + ".jpg");
                f.getParentFile().mkdirs();
                shot = FileProvider.getUriForFile(this, "jp.gardenzukan.files", f);
                i = new Intent(MediaStore.ACTION_IMAGE_CAPTURE).putExtra(MediaStore.EXTRA_OUTPUT, shot);
                i.setClipData(ClipData.newRawUri("", shot));
                i.addFlags(Intent.FLAG_GRANT_WRITE_URI_PERMISSION | Intent.FLAG_GRANT_READ_URI_PERMISSION);
            } else i = new Intent(Intent.ACTION_GET_CONTENT).addCategory(Intent.CATEGORY_OPENABLE).setType("image/*")
                    .putExtra(Intent.EXTRA_ALLOW_MULTIPLE, many);
            startActivityForResult(i, FILES);
        } catch (ActivityNotFoundException e) {
            chooser.onReceiveValue(null); chooser = null;
            js("show('カメラや写真のアプリが見つかりません',true)");
        }
    }

    @Override
    protected void onActivityResult(int code, int result, Intent data) {
        if (code == FILES && chooser != null) {
            List<Uri> l = new ArrayList<>();
            if (result == RESULT_OK) {
                if (shot != null) l.add(shot);
                else if (data != null && data.getClipData() != null) for (int i = 0; i < data.getClipData().getItemCount(); i++) l.add(data.getClipData().getItemAt(i).getUri());
                else if (data != null && data.getData() != null) l.add(data.getData());
            }
            chooser.onReceiveValue(l.isEmpty() ? null : l.toArray(new Uri[0]));
            chooser = null;
        }
        if (code == SPEECH && speechId != null) {
            List<String> r = result == RESULT_OK && data != null ? data.getStringArrayListExtra(RecognizerIntent.EXTRA_RESULTS) : null;
            done(speechId, true, r == null || r.isEmpty() ? "" : r.get(0));
            speechId = null;
        }
    }

    // ------------------------------------------------------------ パソコンとの通信
    /** 家のネットワークの中のパソコンだけに、つなぐ */
    static byte[] http(String method, String url, byte[] body) throws IOException {
        URL u = new URL(url);
        if (!"http".equals(u.getProtocol()) || !u.getHost().matches("[0-9.]{7,15}") || !home(InetAddress.getByName(u.getHost()))) throw new IOException("家のネットワークのアドレスではありません");
        HttpURLConnection c = (HttpURLConnection) u.openConnection();
        try {
            c.setRequestMethod(method);
            c.setInstanceFollowRedirects(false);
            c.setConnectTimeout(5000);
            c.setReadTimeout(60000);
            if (body != null) {
                c.setDoOutput(true);
                c.setFixedLengthStreamingMode(body.length);
                c.setRequestProperty("Content-Type", "application/octet-stream");
                try (OutputStream o = c.getOutputStream()) { o.write(body); }
            }
            int code = c.getResponseCode();
            if (code != 200) throw new IOException(code == 404 ? "見つかりません（パソコンのアプリが古いか、アドレスが変わっています）" : "パソコンの返事が正しくありません（" + code + "）");
            return read(c.getInputStream(), 64 << 20);
        } catch (java.net.SocketTimeoutException | java.net.ConnectException | java.net.NoRouteToHostException e) {
            throw new IOException("パソコンにつながりません。パソコンでガーデニング図鑑が起動しているか、同じ Wi-Fi かを確かめてください");
        } finally { c.disconnect(); }
    }

    static final String LATEST = "https://api.github.com/repos/oka3po/garden_zukan/releases/latest";

    /** 最新のリリースの情報（決まったアドレスだけ。こちらのデータは送らない） */
    static String latest() throws IOException {
        HttpURLConnection c = (HttpURLConnection) new URL(LATEST).openConnection();
        try {
            c.setConnectTimeout(10000);
            c.setReadTimeout(15000);
            c.setRequestProperty("Accept", "application/vnd.github+json");
            c.setRequestProperty("User-Agent", "GardenZukan");
            if (c.getResponseCode() != 200) throw new IOException("HTTP " + c.getResponseCode());
            return new String(read(c.getInputStream(), 1 << 20), StandardCharsets.UTF_8);
        } finally { c.disconnect(); }
    }

    static final String AI = "https://generativelanguage.googleapis.com/v1beta/models/";

    /** AI（Gemini）に質問を送る。「HTTP の番号」と改行のあとに返事の中身を返す */
    static String ai(String key, String model, byte[] body) throws IOException {
        if (!model.matches("[a-z0-9.-]{1,60}")) throw new IOException("モデルの名前が正しくありません");
        if (!key.matches("[!-~]{1,300}")) throw new IOException("キーが正しくありません");
        HttpURLConnection c = (HttpURLConnection) new URL(AI + model + ":generateContent").openConnection();
        try {
            c.setRequestMethod("POST");
            c.setConnectTimeout(15000);
            c.setReadTimeout(90000);
            c.setInstanceFollowRedirects(false);
            c.setDoOutput(true);
            c.setFixedLengthStreamingMode(body.length);
            c.setRequestProperty("Content-Type", "application/json; charset=utf-8");
            c.setRequestProperty("x-goog-api-key", key);
            try (OutputStream o = c.getOutputStream()) { o.write(body); }
            int code = c.getResponseCode();
            InputStream in = code < 400 ? c.getInputStream() : c.getErrorStream();
            return code + "\n" + (in == null ? "" : new String(read(in, 4 << 20), StandardCharsets.UTF_8));
        } finally { c.disconnect(); }
    }

    static boolean home(InetAddress a) {
        byte[] b = a.getAddress();
        return a.isSiteLocalAddress() || a.isLoopbackAddress() || b.length == 4 && (b[0] & 255) == 100 && (b[1] & 0xC0) == 64;
    }

    // ------------------------------------------------------------ アプリの更新
    static final String INSTALLED = "jp.gardenzukan.INSTALLED", APK = "https://github.com/oka3po/garden_zukan/releases/download/";
    final Handler ui = new Handler(Looper.getMainLooper());
    boolean front, quietFailed;
    String installId;

    File apk(String version) { return new File(getCacheDir(), "update/" + version + ".apk"); }

    static String sha256(File f) throws Exception {
        MessageDigest d = MessageDigest.getInstance("SHA-256");
        byte[] b = new byte[65536];
        try (InputStream in = new FileInputStream(f)) { for (int n; (n = in.read(b)) > 0; ) d.update(b, 0, n); }
        StringBuilder s = new StringBuilder();
        for (byte x : d.digest()) s.append(String.format("%02x", x));
        return s.toString();
    }

    /** 新しい版の APK を取っておく。中身が GitHub の記録（SHA-256）と違えば使わない */
    synchronized void fetch(String url, String sha, String version) throws Exception {
        if (!url.startsWith(APK) || !version.matches("[0-9.]{1,20}") || !sha.matches("[0-9a-f]{64}")) throw new IOException("更新の情報が正しくありません");
        File f = apk(version);
        if (f.exists() && sha.equals(sha256(f))) return;
        f.getParentFile().mkdirs();
        clean(f.getParentFile());
        File tmp = new File(f.getPath() + ".tmp");
        HttpURLConnection c = (HttpURLConnection) new URL(url).openConnection();
        try {
            c.setConnectTimeout(10000);
            c.setReadTimeout(30000);
            if (c.getResponseCode() != 200) throw new IOException("ダウンロードできませんでした（" + c.getResponseCode() + "）");
            long all = 0;
            byte[] b = new byte[65536];
            try (InputStream in = c.getInputStream(); FileOutputStream o = new FileOutputStream(tmp)) {
                for (int n; (n = in.read(b)) > 0; ) { o.write(b, 0, n); if ((all += n) > 200L << 20) throw new IOException("ファイルが大きすぎます"); }
            }
            if (!sha.equals(sha256(tmp))) throw new IOException("ダウンロードしたファイルが壊れています。もう一度試してください");
            if (!tmp.renameTo(f)) throw new IOException("保存できませんでした");
        } finally { c.disconnect(); tmp.delete(); }
    }

    /** 取っておいた APK で、このアプリを新しくする。署名の鍵や名前が違うもの・古い版は Android が断る */
    synchronized void install(String version) throws IOException {
        File f = apk(version);
        PackageInstaller p = getPackageManager().getPackageInstaller();
        for (PackageInstaller.SessionInfo s : p.getMySessions()) try { p.abandonSession(s.getSessionId()); } catch (Exception ignored) { }
        PackageInstaller.SessionParams q = new PackageInstaller.SessionParams(PackageInstaller.SessionParams.MODE_FULL_INSTALL);
        q.setAppPackageName(getPackageName());
        q.setSize(f.length());
        if (Build.VERSION.SDK_INT >= 31) q.setRequireUserAction(PackageInstaller.SessionParams.USER_ACTION_NOT_REQUIRED);
        try (PackageInstaller.Session s = p.openSession(p.createSession(q))) {
            try (OutputStream o = s.openWrite("app", 0, f.length())) { Files.copy(f.toPath(), o); s.fsync(o); }
            // 結果を書き込んでもらうので、変えられる形で渡す（送り先はこのアプリだけ）
            s.commit(PendingIntent.getBroadcast(this, 0, new Intent(INSTALLED).setPackage(getPackageName()),
                    PendingIntent.FLAG_UPDATE_CURRENT | (Build.VERSION.SDK_INT >= 31 ? PendingIntent.FLAG_MUTABLE : 0)).getIntentSender());
        }
    }

    final BroadcastReceiver installed = new BroadcastReceiver() {
        @Override public void onReceive(Context c, Intent i) {
            int status = i.getIntExtra(PackageInstaller.EXTRA_STATUS, PackageInstaller.STATUS_FAILURE);
            String id = installId;
            if (status == PackageInstaller.STATUS_PENDING_USER_ACTION) {
                Intent ask = i.getParcelableExtra(Intent.EXTRA_INTENT);
                // 閉じている間に確認が必要になったら、次に開いたときに「更新する」を押してもらう
                if (front && id != null && ask != null) startActivity(ask); else quietFailed = true;
                return;
            }
            installId = null;
            if (status == PackageInstaller.STATUS_SUCCESS) return;
            quietFailed = true;
            if (id != null) done(id, false, status == PackageInstaller.STATUS_FAILURE_ABORTED ? "更新をやめました" : status == PackageInstaller.STATUS_FAILURE_STORAGE ? "スマホの空き容量が足りません"
                    : "更新できませんでした（" + i.getStringExtra(PackageInstaller.EXTRA_STATUS_MESSAGE) + "）");
        }
    };

    @Override protected void onStart() { super.onStart(); front = true; ui.removeCallbacks(quiet); }
    @Override protected void onStop() { super.onStop(); front = false; ui.postDelayed(quiet, 1500); }

    /** 閉じている間に更新する。写真を撮っているとき・話しているとき・登録や編集の途中では行わない */
    final Runnable quiet = () -> {
        if (front || isDestroyed() || quietFailed || Build.VERSION.SDK_INT < 31 || chooser != null || speechId != null || installId != null || !getPackageManager().canRequestPackageInstalls()) return;
        web.evaluateJavascript("window._idle?_idle():''", v -> {
            String version = v == null ? "" : v.replace("\"", "");
            if (front || !version.matches("[0-9.]+") || !apk(version).exists()) return;
            pool.execute(() -> { try { if (!front) install(version); } catch (Exception e) { quietFailed = true; } });
        });
    };

    interface Job { String run() throws Exception; }

    void later(String id, Job job) {
        pool.execute(() -> {
            try { done(id, true, job.run()); }
            catch (Throwable e) { done(id, false, e.getMessage() == null ? e.getClass().getSimpleName() : e.getMessage()); }
        });
    }

    /** 画面（JavaScript）から使う機能 */
    public class Native {
        File db() { return new File(getFilesDir(), "garden.json"); }

        @JavascriptInterface public String load() throws IOException { return db().exists() ? new String(Files.readAllBytes(db().toPath()), StandardCharsets.UTF_8) : ""; }
        @JavascriptInterface public boolean save(String json) {
            try { write(db(), json.getBytes(StandardCharsets.UTF_8)); return true; } catch (Exception e) { android.util.Log.e("GardenZukan", "保存できません", e); return false; }
        }
        @JavascriptInterface public String files() throws Exception {
            JSONArray photos = new JSONArray(), covers = new JSONArray();
            File[] dirs = new File(getFilesDir(), "photos").listFiles(), cs = new File(getFilesDir(), "covers").listFiles();
            if (dirs != null) for (File d : dirs) { String[] l = d.list(); if (l != null) for (String f : l) if (!f.endsWith(".tmp")) photos.put(d.getName() + "/" + f); }
            if (cs != null) for (File f : cs) if (!f.getName().endsWith(".tmp")) covers.put(f.getName());
            return new JSONObject().put("photos", photos).put("covers", covers).toString();
        }
        @JavascriptInterface public boolean savePhoto(String rel, String base64) {
            try { write(local("photos/" + rel), Base64.decode(base64, Base64.DEFAULT)); return true; } catch (Exception e) { android.util.Log.e("GardenZukan", "保存できません", e); return false; }
        }
        @JavascriptInterface public void deletePhotos(String list) throws Exception {
            JSONArray a = new JSONArray(list);
            for (int i = 0; i < a.length(); i++) { local("photos/" + a.getString(i)).delete(); new File(getCacheDir(), "thumbs/" + a.getString(i)).delete(); }
        }
        @JavascriptInterface public String version() { return BuildConfig.VERSION_NAME; }
        /** つなぐ相手のアドレス（リンクから開いたとき。1 回だけ渡す） */
        @JavascriptInterface public String pairing() { String p = pairing; pairing = null; return p == null ? "" : p; }
        @JavascriptInterface public void browse(String url) {
            if (url.startsWith("https://")) try { startActivity(new Intent(Intent.ACTION_VIEW, Uri.parse(url))); } catch (ActivityNotFoundException ignored) { }
        }

        @JavascriptInterface public void http(String id, String method, String url, String body) {
            later(id, () -> new String(MainActivity.http(method, url, "POST".equals(method) ? body.getBytes(StandardCharsets.UTF_8) : null), StandardCharsets.UTF_8));
        }
        @JavascriptInterface public void ai(String id, String key, String model, String body) {
            later(id, () -> { try { return MainActivity.ai(key, model, body.getBytes(StandardCharsets.UTF_8)); } catch (java.net.UnknownHostException | java.net.SocketException | java.net.SocketTimeoutException | javax.net.ssl.SSLException e) { throw new IOException("Gemini につながりませんでした。インターネットの接続を確かめてください"); } });
        }
        @JavascriptInterface public void latest(String id) { later(id, MainActivity::latest); }
        /** このアプリからアプリを入れることが、許可されているか */
        @JavascriptInterface public boolean canInstall() { return getPackageManager().canRequestPackageInstalls(); }
        @JavascriptInterface public void allowInstall() {
            try { startActivity(new Intent(Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES, Uri.parse("package:" + getPackageName()))); }
            catch (ActivityNotFoundException e) { js("show('設定の画面を開けませんでした',true)"); }
        }
        /** 閉じている間に、操作なしで更新できるか（Android 12 以降） */
        @JavascriptInterface public boolean quietInstall() { return Build.VERSION.SDK_INT >= 31 && !quietFailed; }
        /** 通信量に限りのある回線（モバイル通信など）か */
        @JavascriptInterface public boolean metered() { return getSystemService(ConnectivityManager.class).isActiveNetworkMetered(); }
        @JavascriptInterface public void fetchUpdate(String id, String url, String sha, String version) { later(id, () -> { fetch(url, sha, version); return ""; }); }
        @JavascriptInterface public void install(String id, String version) {
            pool.execute(() -> { installId = id; try { MainActivity.this.install(version); } catch (Exception e) { installId = null; done(id, false, "更新できませんでした（" + e.getMessage() + "）"); } });
        }
        @JavascriptInterface public void upload(String id, String url, String rel) {
            later(id, () -> {
                String r = new String(MainActivity.http("POST", url, Files.readAllBytes(local("photos/" + rel).toPath())), StandardCharsets.UTF_8);
                String err = new JSONObject(r).optString("error");
                if (!err.isEmpty()) throw new IOException(err);
                return r;
            });
        }
        @JavascriptInterface public void download(String id, String url, String path) {
            later(id, () -> { write(local(path), MainActivity.http("GET", url, null)); return ""; });
        }

        /** 名札の文字を読む（スマホの中だけで行う） */
        @JavascriptInterface public void ocr(String id, String base64) {
            pool.execute(() -> {
                try {
                    byte[] b = Base64.decode(base64, Base64.DEFAULT);
                    Bitmap bmp = BitmapFactory.decodeByteArray(b, 0, b.length);
                    synchronized (MainActivity.this) { if (reader == null) reader = TextRecognition.getClient(new JapaneseTextRecognizerOptions.Builder().build()); }
                    reader.process(InputImage.fromBitmap(bmp, 0)).addOnSuccessListener(t -> done(id, true, t.getText())).addOnFailureListener(e -> done(id, false, "文字を読めませんでした"));
                } catch (Throwable e) { done(id, false, "文字を読めませんでした"); }
            });
        }
        @JavascriptInterface public void speech(String id, String prompt) {
            runOnUiThread(() -> {
                if (speechId != null) done(speechId, true, "");
                speechId = id;
                try {
                    startActivityForResult(new Intent(RecognizerIntent.ACTION_RECOGNIZE_SPEECH).putExtra(RecognizerIntent.EXTRA_LANGUAGE_MODEL, RecognizerIntent.LANGUAGE_MODEL_FREE_FORM)
                            .putExtra(RecognizerIntent.EXTRA_LANGUAGE, "ja-JP").putExtra(RecognizerIntent.EXTRA_PROMPT, prompt), SPEECH);
                } catch (ActivityNotFoundException e) { speechId = null; done(id, false, "このスマホには声の入力がありません。キーボードのマイクを使ってください"); }
            });
        }
    }
}
