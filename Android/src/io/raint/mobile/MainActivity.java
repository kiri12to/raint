package io.raint.mobile;

import android.app.Activity;
import android.content.Intent;
import android.content.SharedPreferences;
import android.graphics.Color;
import android.os.Build;
import android.os.Bundle;
import android.util.Base64;
import android.view.View;
import android.view.WindowInsets;
import android.view.WindowInsetsController;
import android.webkit.JavascriptInterface;
import android.webkit.WebResourceRequest;
import android.webkit.WebResourceResponse;
import android.webkit.WebView;
import android.webkit.WebViewClient;
import java.io.ByteArrayOutputStream;
import java.io.InputStream;
import java.io.OutputStream;
import java.nio.charset.StandardCharsets;
import java.util.Collections;
import java.util.concurrent.ConcurrentHashMap;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import javax.net.ssl.HttpsURLConnection;
import org.json.JSONObject;

public class MainActivity extends Activity {
    private static final int LIMIT = 80 * 1024 * 1024, CHUNK = 48 * 1024, OPEN = 41, SAVE = 42, SCAN = 43;
    private static final String HOST = "app.raint.local", ENTRY = "https://" + HOST + "/index.html";
    private final ExecutorService worker = Executors.newSingleThreadExecutor();
    private final ExecutorService updateWorker = Executors.newSingleThreadExecutor();
    private ReleaseUpdater updater;
    private final ConcurrentHashMap<String, ByteArrayOutputStream> uploads = new ConcurrentHashMap<>();
    private final ConcurrentHashMap<String, byte[]> downloads = new ConcurrentHashMap<>();
    private WebView web;
    private SharedPreferences pairing;
    private String fileJob;
    private String scanJob;

    @Override public void onCreate(Bundle state) {
        super.onCreate(state);
        pairing = getSharedPreferences("raint-pairing", MODE_PRIVATE);
        getWindow().setStatusBarColor(Color.rgb(16, 16, 19));
        getWindow().setNavigationBarColor(Color.rgb(16, 16, 19));
        if (Build.VERSION.SDK_INT >= 30) getWindow().setDecorFitsSystemWindows(false);
        web = new WebView(this);
        web.setBackgroundColor(Color.rgb(16, 16, 19));
        web.getSettings().setJavaScriptEnabled(true);
        web.getSettings().setDomStorageEnabled(true);
        web.getSettings().setAllowFileAccess(false);
        web.getSettings().setAllowContentAccess(false);
        web.getSettings().setSupportZoom(false);
        if ((getApplicationInfo().flags & android.content.pm.ApplicationInfo.FLAG_DEBUGGABLE) != 0)
            WebView.setWebContentsDebuggingEnabled(true);
        web.addJavascriptInterface(new Native(), "RaintNative");
        web.setWebViewClient(new WebViewClient() {
            @Override public boolean shouldOverrideUrlLoading(WebView v, WebResourceRequest r) {
                return !ENTRY.equals(r.getUrl().toString());
            }
            @Override public WebResourceResponse shouldInterceptRequest(WebView view, WebResourceRequest req) {
                if ("https".equals(req.getUrl().getScheme()) && HOST.equals(req.getUrl().getHost())) {
                    String path = req.getUrl().getPath();
                    String mime = null;
                    if ("/index.html".equals(path)) mime = "text/html";
                    else if ("/style.css".equals(path)) mime = "text/css";
                    else if ("/project.js".equals(path) || "/brushes.js".equals(path) || "/animation.js".equals(path) ||
                        "/timeline.js".equals(path) || "/paint.js".equals(path) || "/app.js".equals(path)) mime = "application/javascript";
                    else if ("/cat.jpg".equals(path)) mime = "image/jpeg";
                    if (mime != null) try {
                        return new WebResourceResponse(mime, "UTF-8", getAssets().open(path.substring(1)));
                    } catch (Exception ignored) {}
                }
                return new WebResourceResponse("text/plain","UTF-8",404,"Not Found",Collections.emptyMap(),null);
            }
        });
        setContentView(web);
        if (Build.VERSION.SDK_INT >= 30) {
            web.setOnApplyWindowInsetsListener((view, insets) -> {
                android.graphics.Insets safe = insets.getInsets(WindowInsets.Type.displayCutout());
                android.graphics.Insets keyboard = insets.getInsets(WindowInsets.Type.ime());
                view.setPadding(safe.left, safe.top, safe.right, Math.max(safe.bottom, keyboard.bottom));
                return WindowInsets.CONSUMED;
            });
        }
        web.post(this::hideSystemBars);
        web.loadUrl(ENTRY);
    }

    private void hideSystemBars() {
        if (Build.VERSION.SDK_INT >= 30) {
            WindowInsetsController controller = getWindow().getInsetsController();
            if (controller == null) return;
            controller.setSystemBarsBehavior(WindowInsetsController.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE);
            controller.hide(WindowInsets.Type.systemBars());
        } else {
            getWindow().getDecorView().setSystemUiVisibility(View.SYSTEM_UI_FLAG_FULLSCREEN |
                View.SYSTEM_UI_FLAG_HIDE_NAVIGATION | View.SYSTEM_UI_FLAG_IMMERSIVE_STICKY |
                View.SYSTEM_UI_FLAG_LAYOUT_FULLSCREEN | View.SYSTEM_UI_FLAG_LAYOUT_HIDE_NAVIGATION |
                View.SYSTEM_UI_FLAG_LAYOUT_STABLE);
        }
    }

    @Override public void onWindowFocusChanged(boolean focused) {
        super.onWindowFocusChanged(focused);
        if (focused) hideSystemBars();
    }

    @Override public void onBackPressed() { web.evaluateJavascript("window.raintBack()", null); }
    @Override protected void onDestroy() {
        updateWorker.shutdownNow();
        worker.shutdownNow();
        web.destroy();
        super.onDestroy();
    }

    private static byte[] read(InputStream in) throws Exception {
        ByteArrayOutputStream output = new ByteArrayOutputStream();
        byte[] bytes = new byte[CHUNK];
        for (int n; (n = in.read(bytes)) != -1;) {
            if (output.size() + n > LIMIT) throw new IllegalArgumentException("Painting is over 80 MB.");
            output.write(bytes, 0, n);
        }
        return output.toByteArray();
    }

    private void reply(String id, JSONObject out) {
        runOnUiThread(() -> {
            if (!isDestroyed()) web.evaluateJavascript("window.raintReply(" + JSONObject.quote(id) + "," + out + ")", null);
        });
    }

    private void fail(String id, String message) {
        JSONObject out = new JSONObject();
        try { out.put("error", message); } catch (Exception ignored) {}
        reply(id, out);
    }

    private void update(String id, String action) {
        updateWorker.execute(() -> {
            try {
                if (updater == null) updater = new ReleaseUpdater(this);
                switch (action) {
                    case "updateStatus": reply(id, updater.status()); break;
                    case "updateCheck": reply(id, updater.check()); break;
                    case "updateDownload": reply(id, updater.download(progress -> runOnUiThread(() -> {
                        if (!isDestroyed()) web.evaluateJavascript("window.raintUpdateProgress(" + progress + ")", null);
                    }))); break;
                    case "updateInstall":
                        Intent intent = updater.install();
                        runOnUiThread(() -> {
                            if (isDestroyed()) return;
                            try {
                                startActivity(intent);
                                reply(id, new JSONObject().put("permission", !Intent.ACTION_INSTALL_PACKAGE.equals(intent.getAction())));
                            } catch (Exception e) { fail(id, "Android could not open the update installer."); }
                        });
                        break;
                    default: fail(id, "Unknown update action.");
                }
            } catch (Exception e) { fail(id, e.getMessage() == null ? "Update failed. Try again." : e.getMessage()); }
        });
    }

    private void api(String id, JSONObject req) {
        worker.execute(() -> {
            try {
                String action = req.getString("action");
                JSONObject out = new JSONObject();
                String stored = pairing.getString("code", "");
                if (action.equals("status")) {
                    if (!stored.isEmpty()) out.put("peer", new Peer(stored).pin);
                } else if (action.equals("disconnect")) {
                    pairing.edit().remove("code").apply();
                } else {
                    String code = action.equals("pair") ? req.getString("code").trim() : stored;
                    Peer peer = new Peer(code);
                    String expected = req.optString("peer");
                    if (!expected.isEmpty() && !peer.pin.equals(expected)) throw new IllegalStateException("The paired PC changed.");
                    String method = action.equals("put") ? "PUT" : action.equals("delete") ? "DELETE" : action.equals("head") ? "HEAD" : "GET";
                    HttpsURLConnection c = peer.connect(req.optString("file"), method);
                    try {
                        if (req.has("revision"))
                            c.setRequestProperty("X-Raint-Revision", req.optString("revision"));
                        if (action.equals("put")) {
                            ByteArrayOutputStream bytes = uploads.remove(id);
                            if (bytes == null) throw new IllegalArgumentException("No painting data.");
                            c.setRequestProperty("Content-Type", "application/octet-stream");
                            c.setDoOutput(true);
                            c.setFixedLengthStreamingMode(bytes.size());
                            try (OutputStream sink = c.getOutputStream()) { bytes.writeTo(sink); }
                        }
                        int status = c.getResponseCode();
                        out.put("status", status);
                        out.put("protocol", c.getHeaderFieldInt("X-Raint-Sync", 1));
                        if (action.equals("head")) out.put("revision", c.getHeaderField("X-Raint-Revision"));
                        if (status == 200 && !action.equals("head")) {
                            try (InputStream input = c.getInputStream()) {
                                byte[] data = read(input);
                                if (action.equals("get")) {
                                    downloads.put(id, data);
                                    out.put("size", data.length);
                                    out.put("revision", c.getHeaderField("X-Raint-Revision"));
                                } else out.put("json", new String(data, StandardCharsets.UTF_8));
                            }
                            if (action.equals("pair")) {
                                pairing.edit().putString("code", code).apply();
                                out.put("peer", peer.pin);
                            }
                        }
                    } finally { c.disconnect(); }
                }
                reply(id, out);
            } catch (java.io.IOException e) {
                fail(id, "Could not reach or verify the PC. Check that Phone Sync is open and the devices are on the same network.");
            } catch (Exception e) {
                fail(id, e.getMessage() == null ? "Transfer failed." : e.getMessage());
            } finally { uploads.remove(id); }
        });
    }

    public final class Native {
        @JavascriptInterface public void leave() { runOnUiThread(() -> moveTaskToBack(true)); }
        @JavascriptInterface public boolean begin(String id) {
            return uploads.putIfAbsent(id, new ByteArrayOutputStream()) == null;
        }
        @JavascriptInterface public boolean append(String id, String encoded) {
            ByteArrayOutputStream bytes = uploads.get(id);
            if (bytes == null || encoded.length() > CHUNK * 2) return false;
            byte[] part = Base64.decode(encoded, Base64.NO_WRAP);
            if (bytes.size() + part.length > LIMIT) return false;
            bytes.write(part, 0, part.length);
            return true;
        }
        @JavascriptInterface public String chunk(String id, int part) {
            byte[] bytes = downloads.get(id);
            long offset = (long)part * CHUNK;
            if (bytes == null || offset < 0 || offset >= bytes.length) return "";
            return Base64.encodeToString(bytes, (int)offset, Math.min(CHUNK, bytes.length - (int)offset), Base64.NO_WRAP);
        }
        @JavascriptInterface public void clear(String id) { downloads.remove(id); uploads.remove(id); }
        @JavascriptInterface public void call(String id, String body) {
            try {
                JSONObject req = new JSONObject(body);
                switch (req.getString("action")) {
                    case "scan": scan(id); break;
                    case "import": case "export": pick(id, req); break;
                    case "pair": case "status": case "disconnect": case "list": case "get": case "head": case "put": case "delete": api(id, req); break;
                    case "updateStatus": case "updateCheck": case "updateDownload": case "updateInstall": update(id, req.getString("action")); break;
                    default: fail(id, "Unknown action.");
                }
            } catch (Exception e) { fail(id, "Invalid request."); }
        }
    }

    private void pick(String id, JSONObject req) {
        runOnUiThread(() -> {
            if (fileJob != null) { fail(id, "Close the open file picker first."); return; }
            boolean exporting = req.optString("action").equals("export");
            Intent intent = new Intent(exporting ? Intent.ACTION_CREATE_DOCUMENT : Intent.ACTION_OPEN_DOCUMENT);
            intent.addCategory(Intent.CATEGORY_OPENABLE);
            intent.setType(exporting ? req.optString("type", "application/octet-stream") : "*/*");
            if (exporting) intent.putExtra(Intent.EXTRA_TITLE, req.optString("name", "Painting.raint"));
            fileJob = id;
            try { startActivityForResult(intent, exporting ? SAVE : OPEN); }
            catch (Exception e) { fileJob = null; fail(id, "Android could not open the file picker."); }
        });
    }

    private void scan(String id) {
        runOnUiThread(() -> {
            if (scanJob != null) { fail(id, "Close the open scanner first."); return; }
            scanJob = id;
            try { startActivityForResult(new Intent(this, ScanActivity.class), SCAN); }
            catch (Exception e) { scanJob = null; fail(id, "The camera scanner could not open."); }
        });
    }

    @Override protected void onActivityResult(int request, int status, Intent intent) {
        super.onActivityResult(request,status,intent);
        if (request == SCAN) {
            String id = scanJob;
            scanJob = null;
            if (id == null) return;
            if (intent != null && intent.hasExtra("error")) { fail(id,intent.getStringExtra("error")); return; }
            JSONObject out = new JSONObject();
            try {
                if (status == RESULT_OK && intent != null) out.put("code",intent.getStringExtra("code"));
                reply(id,out);
            } catch (Exception e) { fail(id,"Could not read this pairing code."); }
            return;
        }
        String id = fileJob;
        fileJob = null;
        if (id == null) return;
        if (status != RESULT_OK || intent == null || intent.getData() == null) { reply(id, new JSONObject()); return; }
        worker.execute(() -> {
            try {
                JSONObject out = new JSONObject();
                if (request == OPEN) {
                    try (InputStream input = getContentResolver().openInputStream(intent.getData())) {
                        byte[] data = read(input);
                        downloads.put(id, data);
                        out.put("size", data.length);
                    }
                } else {
                    ByteArrayOutputStream source = uploads.remove(id);
                    if (source == null) throw new IllegalArgumentException("No painting data.");
                    try (OutputStream dest = getContentResolver().openOutputStream(intent.getData(), "wt")) { source.writeTo(dest); }
                }
                out.put("status", 200);
                reply(id, out);
            } catch (Exception e) { fail(id, "Could not read or save the file."); }
            finally { uploads.remove(id); }
        });
    }
}
