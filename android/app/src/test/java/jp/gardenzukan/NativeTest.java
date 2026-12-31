package jp.gardenzukan;

import static org.junit.Assert.*;

import android.content.Intent;
import android.net.Uri;
import android.util.Base64;

import org.json.JSONObject;
import org.junit.Before;
import org.junit.Test;
import org.junit.runner.RunWith;
import org.robolectric.Robolectric;
import org.robolectric.RobolectricTestRunner;
import org.robolectric.annotation.Config;

import java.io.File;
import java.net.InetAddress;
import java.net.ServerSocket;
import java.net.Socket;
import java.nio.charset.StandardCharsets;

/** 端末の機能（保存・写真・通信）を、本物の Java のコードで確かめる */
@RunWith(RobolectricTestRunner.class)
@Config(sdk = 34)
public class NativeTest {
    MainActivity a;
    MainActivity.Native n;
    static final String REL = "0123456789abcdef0123456789abcdef/20250101_120000_ab12cd.jpg";

    @Before public void start() {
        a = Robolectric.buildActivity(MainActivity.class, new Intent(Intent.ACTION_VIEW, Uri.parse("gardenzukan://pair?u=http%3A%2F%2F192.168.1.5%3A8765%2Fabcdefgh1234"))).create().get();
        n = a.new Native();
    }

    @Test public void saveAndLoad() throws Exception {
        assertEquals("", n.load());
        assertTrue(n.save("{\"a\":\"薔薇\"}"));
        assertTrue(n.save("{\"a\":\"バラ\"}"));
        assertEquals("{\"a\":\"バラ\"}", n.load());
        for (String f : a.getFilesDir().list()) assertFalse(f, f.endsWith(".tmp"));
    }

    @Test public void photos() throws Exception {
        assertEquals("{\"photos\":[],\"covers\":[]}", n.files());
        assertTrue(n.savePhoto(REL, Base64.encodeToString(new byte[]{1, 2, 3}, Base64.NO_WRAP)));
        assertEquals(REL, new JSONObject(n.files()).getJSONArray("photos").getString(0));
        assertEquals(200, status("photos/" + REL));
        assertEquals(404, status("photos/x/none.jpg"));
        assertFalse(n.savePhoto("../garden.json", ""));
        n.deletePhotos("[\"" + REL + "\"]");
        assertEquals(0, new JSONObject(n.files()).getJSONArray("photos").length());
    }
    int status(String path) { int s = a.serve(Uri.parse(MainActivity.ORIGIN + path)).getStatusCode(); return s == 404 ? 404 : 200; }

    @Test public void assetsAndPairing() {
        for (String f : new String[]{"index.html", "app.js", "photos.js", "data/catalog.txt", "data/cultivars.txt", "data/ai.txt"}) assertEquals(f, 200, status(f));
        assertEquals("http://192.168.1.5:8765/abcdefgh1234", n.pairing());
        assertEquals("", n.pairing());
        assertFalse(n.version().isEmpty());
    }

    @Test public void http() throws Exception {
        InetAddress me = InetAddress.getByName("127.0.0.1");
        ServerSocket s = new ServerSocket(0, 10, me);
        Thread t = new Thread(() -> { while (true) try (Socket c = s.accept()) { reply(c); } catch (Exception e) { if (s.isClosed()) return; } });
        t.setDaemon(true); t.start();
        String u = "http://" + me.getHostAddress() + ":" + s.getLocalPort();
        try {
            assertEquals("POST:水やり", new String(MainActivity.http("POST", u + "/echo", "水やり".getBytes(StandardCharsets.UTF_8)), StandardCharsets.UTF_8));
            assertEquals("GET:", new String(MainActivity.http("GET", u + "/echo", null), StandardCharsets.UTF_8));
            // 受け取ったものを、写真の置き場所に書けるか（download と同じ手順）
            File f = a.local("covers/0123");
            MainActivity.write(f, MainActivity.http("GET", u + "/echo", null));
            assertEquals(4, f.length());
            assertThrows(java.io.IOException.class, () -> MainActivity.http("GET", u + "/none", null));
        } finally { s.close(); }
        assertThrows(java.io.IOException.class, () -> MainActivity.http("GET", "http://8.8.8.8/x", null));
    }

    @Test public void thumbs() throws Exception {
        java.io.ByteArrayOutputStream o = new java.io.ByteArrayOutputStream();
        android.graphics.Bitmap.createBitmap(2000, 1000, android.graphics.Bitmap.Config.ARGB_8888).compress(android.graphics.Bitmap.CompressFormat.JPEG, 90, o);
        assertEquals(404, status("thumbs/" + REL));
        assertTrue(n.savePhoto(REL, Base64.encodeToString(o.toByteArray(), Base64.NO_WRAP)));
        assertEquals(200, status("thumbs/" + REL));
        assertTrue(new File(a.getCacheDir(), "thumbs/" + REL).isFile());
        android.graphics.Bitmap b = android.graphics.BitmapFactory.decodeFile(new File(a.getCacheDir(), "thumbs/" + REL).getPath());
        assertEquals("1000x500", b.getWidth() + "x" + b.getHeight());
        assertEquals(404, status("thumbs/../garden.json"));
        n.deletePhotos("[\"" + REL + "\"]");
        assertEquals(404, status("thumbs/" + REL));
        assertFalse(new File(a.getCacheDir(), "thumbs/" + REL).exists());
    }

    @Test public void cameraPermission() {
        org.robolectric.shadows.ShadowActivity s = org.robolectric.Shadows.shadowOf(a);
        android.webkit.WebChromeClient.FileChooserParams p = new android.webkit.WebChromeClient.FileChooserParams() {
            public int getMode() { return MODE_OPEN; } public String[] getAcceptTypes() { return new String[0]; } public boolean isCaptureEnabled() { return true; }
            public CharSequence getTitle() { return ""; } public String getFilenameHint() { return null; } public Intent createIntent() { return null; } };
        boolean[] got = new boolean[1];
        // 許可がないうちは、カメラを開かずに聞く。断られたら、写真なしで終わる
        a.choose(x -> got[0] = x == null, p);
        for (Intent i; (i = s.getNextStartedActivity()) != null; ) assertNotEquals(android.provider.MediaStore.ACTION_IMAGE_CAPTURE, i.getAction());
        a.onRequestPermissionsResult(MainActivity.CAMERA, new String[0], new int[0]);
        assertTrue(got[0]);
        // 聞いて許可されたら、そのままカメラを開く
        a = Robolectric.buildActivity(MainActivity.class).create().get(); s = org.robolectric.Shadows.shadowOf(a);
        a.choose(x -> { }, p);
        s.grantPermissions(android.Manifest.permission.CAMERA);
        a.onRequestPermissionsResult(MainActivity.CAMERA, new String[0], new int[0]);
        Intent i = s.getNextStartedActivity();
        while (i != null && !android.provider.MediaStore.ACTION_IMAGE_CAPTURE.equals(i.getAction())) i = s.getNextStartedActivity();
        assertNotNull(i);
    }

    @Test public void aiKey() {
        assertTrue(MainActivity.AI.startsWith("https://generativelanguage.googleapis.com/"));
        // 改行などの入ったキーは、送る前に断る
        for (String k : new String[]{"", "a b", "a\r\nX: y", "キー"}) assertThrows(java.io.IOException.class, () -> MainActivity.ai(k, "gemini-flash-latest", new byte[0]));
        assertThrows(java.io.IOException.class, () -> MainActivity.ai("k", "../x", new byte[0]));
    }

    @Test public void update() throws Exception {
        String sha = "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", url = MainActivity.APK + "v9.9.9/GardenZukan.apk";
        assertThrows(java.io.IOException.class, () -> a.fetch("https://example.com/a.apk", sha, "9.9.9"));
        assertThrows(java.io.IOException.class, () -> a.fetch(url, "", "9.9.9"));
        assertThrows(java.io.IOException.class, () -> a.fetch(url, sha, "../x"));
        // もう取ってあって中身が合っていれば、ダウンロードしない
        File f = a.apk("9.9.9");
        MainActivity.write(f, "abc".getBytes(StandardCharsets.UTF_8));
        assertEquals(sha, MainActivity.sha256(f));
        a.fetch(url, sha, "9.9.9");
        a.install("9.9.9");
        android.content.pm.PackageInstaller.SessionInfo s = a.getPackageManager().getPackageInstaller().getMySessions().get(0);
        assertEquals("jp.gardenzukan", s.getAppPackageName());
    }

    /** /echo には「方法:本文」を返し、ほかは 404 */
    static void reply(Socket c) throws Exception {
        StringBuilder h = new StringBuilder();
        while (h.indexOf("\r\n\r\n") < 0) { int x = c.getInputStream().read(); if (x < 0) return; h.append((char) x); }
        java.util.regex.Matcher m = java.util.regex.Pattern.compile("(?i)content-length: *(\\d+)").matcher(h);
        byte[] body = new byte[m.find() ? Integer.parseInt(m.group(1)) : 0];
        new java.io.DataInputStream(c.getInputStream()).readFully(body);
        String[] line = h.toString().split(" ");
        byte[] out = (line[0] + ":" + new String(body, StandardCharsets.UTF_8)).getBytes(StandardCharsets.UTF_8);
        c.getOutputStream().write(("HTTP/1.1 " + (line[1].equals("/echo") ? "200 OK" : "404 Not Found") + "\r\nContent-Length: " + out.length + "\r\nConnection: close\r\n\r\n").getBytes(StandardCharsets.US_ASCII));
        c.getOutputStream().write(out);
    }
}
