package jp.gardenzukan;

import android.app.Activity;
import android.content.ActivityNotFoundException;
import android.content.ClipData;
import android.content.Intent;
import android.graphics.Bitmap;
import android.graphics.BitmapFactory;
import android.net.Uri;
import android.os.Bundle;
import android.provider.MediaStore;
import android.speech.RecognizerIntent;
import android.util.Base64;
import android.webkit.JavascriptInterface;
import android.webkit.ValueCallback;
import android.webkit.WebChromeClient;
import android.webkit.WebResourceRequest;
import android.webkit.WebResourceResponse;
import android.webkit.WebView;
import android.webkit.WebViewClient;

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
import java.util.ArrayList;
import java.util.List;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

/** 画面は assets の HTML。ここは保存・通信・カメラ・声・文字認識など、端末の機能だけを受け持つ */
public class MainActivity extends Activity {
    /** Android がアプリ内の表示用に取ってある名前（外にはつながらない） */
    static final String ORIGIN = "https://appassets.androidplatform.net/";
    static final int FILES = 1, SPEECH = 2;
    static final String PHOTO = "[0-9A-Za-z_\\-]{1,64}/[0-9A-Za-z_\\-][0-9A-Za-z_\\-.]{0,89}", COVER = "[0-9A-Za-z_\\-]{1,64}";

    WebView web;
    final ExecutorService pool = Executors.newFixedThreadPool(4);
    ValueCallback<Uri[]> chooser;
    Uri shot;
    String speechId, pairing;
    TextRecognizer reader;

    @Override
    protected void onCreate(Bundle saved) {
        super.onCreate(saved);
        clean(new File(getCacheDir(), "shots"));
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
    boolean choose(ValueCallback<Uri[]> cb, WebChromeClient.FileChooserParams p) {
        if (chooser != null) chooser.onReceiveValue(null);
        chooser = cb; shot = null;
        try {
            Intent i;
            if (p.isCaptureEnabled()) {
                File f = new File(getCacheDir(), "shots/" + System.currentTimeMillis() + ".jpg");
                f.getParentFile().mkdirs();
                shot = FileProvider.getUriForFile(this, "jp.gardenzukan.files", f);
                i = new Intent(MediaStore.ACTION_IMAGE_CAPTURE).putExtra(MediaStore.EXTRA_OUTPUT, shot);
                i.setClipData(ClipData.newRawUri("", shot));
                i.addFlags(Intent.FLAG_GRANT_WRITE_URI_PERMISSION | Intent.FLAG_GRANT_READ_URI_PERMISSION);
            } else i = new Intent(Intent.ACTION_GET_CONTENT).addCategory(Intent.CATEGORY_OPENABLE).setType("image/*")
                    .putExtra(Intent.EXTRA_ALLOW_MULTIPLE, p.getMode() == WebChromeClient.FileChooserParams.MODE_OPEN_MULTIPLE);
            startActivityForResult(i, FILES);
        } catch (ActivityNotFoundException e) {
            chooser = null; cb.onReceiveValue(null);
            js("show('カメラや写真のアプリが見つかりません',true)");
        }
        return true;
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

    static boolean home(InetAddress a) {
        byte[] b = a.getAddress();
        return a.isSiteLocalAddress() || a.isLoopbackAddress() || b.length == 4 && (b[0] & 255) == 100 && (b[1] & 0xC0) == 64;
    }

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
            for (int i = 0; i < a.length(); i++) local("photos/" + a.getString(i)).delete();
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
        @JavascriptInterface public void latest(String id) { later(id, MainActivity::latest); }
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
        @JavascriptInterface public void speech(String id) {
            runOnUiThread(() -> {
                if (speechId != null) done(speechId, true, "");
                speechId = id;
                try {
                    startActivityForResult(new Intent(RecognizerIntent.ACTION_RECOGNIZE_SPEECH).putExtra(RecognizerIntent.EXTRA_LANGUAGE_MODEL, RecognizerIntent.LANGUAGE_MODEL_FREE_FORM)
                            .putExtra(RecognizerIntent.EXTRA_LANGUAGE, "ja-JP").putExtra(RecognizerIntent.EXTRA_PROMPT, "植物名と品種名を話してください"), SPEECH);
                } catch (ActivityNotFoundException e) { speechId = null; done(id, false, "このスマホには声の入力がありません。キーボードのマイクを使ってください"); }
            });
        }
    }
}
