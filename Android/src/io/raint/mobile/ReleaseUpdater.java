package io.raint.mobile;

import android.app.Activity;
import android.content.Intent;
import android.content.pm.PackageInfo;
import android.content.pm.PackageManager;
import android.net.Uri;
import android.provider.Settings;
import android.util.Base64;
import org.json.JSONObject;

import javax.net.ssl.HttpsURLConnection;
import java.io.*;
import java.net.URL;
import java.nio.charset.StandardCharsets;
import java.security.KeyFactory;
import java.security.MessageDigest;
import java.security.interfaces.ECPublicKey;
import java.security.spec.X509EncodedKeySpec;
import java.util.Arrays;
import java.util.function.Consumer;

final class ReleaseUpdater {
    private static final String APK = "Raint-Android.apk";
    private static final String VERSION = "(0|[1-9][0-9]{0,3})\\.(0|[1-9][0-9]{0,3})\\.(0|[1-9][0-9]{0,3})";
    private final Activity app;
    private final File ready;
    private String repository = "";
    private ECPublicKey publicKey;
    private JSONObject release;

    ReleaseUpdater(Activity app) {
        this.app = app;
        ready = new File(app.getCacheDir(), "Raint-Update.apk");
        try (InputStream in = app.getAssets().open("raint-distribution.json")) {
            JSONObject config = new JSONObject(new String(read(in, 4096), StandardCharsets.UTF_8));
            String repo = config.getString("repository");
            if (!repo.matches("[A-Za-z0-9-]{1,39}/[A-Za-z0-9_.-]{1,100}")) return;
            byte[] key = Base64.decode(config.getString("publicKey"), Base64.DEFAULT);
            ECPublicKey candidate = (ECPublicKey) KeyFactory.getInstance("EC").generatePublic(new X509EncodedKeySpec(key));
            if (candidate.getParams().getCurve().getField().getFieldSize() == 256) {
                publicKey = candidate;
                repository = repo;
            }
        } catch (Exception ignored) { }
    }

    JSONObject status() throws Exception {
        return new JSONObject().put("enabled", !repository.isEmpty()).put("currentVersion", installed().versionName);
    }

    JSONObject check() throws Exception {
        release = null;
        if (repository.isEmpty()) return status();
        byte[] data = readAsset("latest/download/raint-update.json", 65536);
        byte[] signature = Base64.decode(readAsset("latest/download/raint-update.sig", 256), Base64.DEFAULT);
        java.security.Signature verifier = java.security.Signature.getInstance("SHA256withECDSA");
        verifier.initVerify(publicKey);
        verifier.update(data);
        if (!verifier.verify(signature)) throw new IOException("Raint could not verify this release.");
        JSONObject candidate = new JSONObject(new String(data, StandardCharsets.UTF_8));
        JSONObject asset = candidate.getJSONObject("android");
        if (candidate.getInt("schema") != 1 || !"stable".equals(candidate.getString("channel")) ||
                !candidate.getString("version").matches(VERSION) || !APK.equals(asset.getString("file")) ||
                asset.getLong("size") <= 0 || asset.getLong("size") > 300_000_000L ||
                !asset.getString("sha256").matches("[a-f0-9]{64}"))
            throw new IOException("This release has invalid metadata.");
        if (candidate.getInt("androidVersionCode") <= installed().versionCode) return status().put("available", false);
        release = candidate;
        return status().put("available", true).put("version", release.getString("version"))
                .put("notes", release.optString("notes")).put("size", asset.getLong("size"));
    }

    JSONObject download(Consumer<JSONObject> progress) throws Exception {
        JSONObject asset = selected();
        if (ready.isFile() && validFile(ready, asset)) {
            verifyPackage(ready);
            return new JSONObject().put("ready", true);
        }
        File partial = new File(app.getCacheDir(), "Raint-Update.part");
        long size = asset.getLong("size"), count = 0, started = System.nanoTime(), last = 0;
        HttpsURLConnection response = connect("download/v" + release.getString("version") + "/" + APK);
        try {
            try (InputStream in = response.getInputStream(); FileOutputStream out = new FileOutputStream(partial)) {
                byte[] buffer = new byte[64 * 1024];
                int length;
                while ((length = in.read(buffer)) != -1) {
                    count += length;
                    if (count > size || Thread.currentThread().isInterrupted()) throw new IOException("Download was interrupted or exceeded the signed size.");
                    out.write(buffer, 0, length);
                    long now = System.nanoTime();
                    if (count == size || now - last > 200_000_000L) {
                        progress.accept(new JSONObject().put("received", count).put("total", size)
                                .put("rate", (double) count * 1e9 / Math.max(1, now - started)));
                        last = now;
                    }
                }
            }
            if (!validFile(partial, asset)) throw new IOException("Download verification failed. Try again.");
            File temporaryApk = new File(app.getCacheDir(), "Raint-Verified.apk");
            java.nio.file.Files.move(partial.toPath(), temporaryApk.toPath(), java.nio.file.StandardCopyOption.REPLACE_EXISTING);
            try {
                verifyPackage(temporaryApk);
                java.nio.file.Files.move(temporaryApk.toPath(), ready.toPath(), java.nio.file.StandardCopyOption.REPLACE_EXISTING);
            } finally { temporaryApk.delete(); }
            return new JSONObject().put("ready", true);
        } finally { response.disconnect(); partial.delete(); }
    }

    Intent install() throws Exception {
        if (!validFile(ready, selected())) throw new IOException("Download and verify the update first.");
        verifyPackage(ready);
        if (!app.getPackageManager().canRequestPackageInstalls())
            return new Intent(Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES, Uri.parse("package:" + app.getPackageName()));
        return new Intent(Intent.ACTION_INSTALL_PACKAGE)
                .setData(Uri.parse("content://" + app.getPackageName() + ".updates/" + APK))
                .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION);
    }

    private JSONObject selected() throws Exception {
        if (release == null || release.getInt("androidVersionCode") <= installed().versionCode)
            throw new IOException("Check for an update first.");
        return release.getJSONObject("android");
    }

    private PackageInfo installed() throws Exception {
        return app.getPackageManager().getPackageInfo(app.getPackageName(), PackageManager.GET_SIGNATURES);
    }

    private void verifyPackage(File apk) throws Exception {
        PackageInfo current = installed();
        PackageInfo next = app.getPackageManager().getPackageArchiveInfo(apk.getPath(), PackageManager.GET_SIGNATURES);
        if (next == null || !current.packageName.equals(next.packageName) || next.versionCode != release.getInt("androidVersionCode") ||
                next.signatures == null || current.signatures == null || !Arrays.equals(next.signatures, current.signatures))
            throw new IOException("Android could not verify the Raint package or signing certificate.");
    }

    private static boolean validFile(File file, JSONObject asset) throws Exception {
        if (!file.isFile() || file.length() != asset.getLong("size")) return false;
        MessageDigest digest = MessageDigest.getInstance("SHA-256");
        try (InputStream in = new FileInputStream(file)) {
            byte[] buffer = new byte[64 * 1024];
            int length;
            while ((length = in.read(buffer)) != -1) digest.update(buffer, 0, length);
        }
        String hash = asset.getString("sha256");
        byte[] expected = new byte[32];
        for (int i = 0; i < expected.length; i++) expected[i] = (byte) Integer.parseInt(hash.substring(2*i, 2*i+2), 16);
        return MessageDigest.isEqual(digest.digest(), expected);
    }

    private byte[] readAsset(String route, int limit) throws Exception {
        HttpsURLConnection response = connect(route);
        try (InputStream in = response.getInputStream()) { return read(in, limit); }
        finally { response.disconnect(); }
    }

    private static byte[] read(InputStream in, int limit) throws IOException {
        ByteArrayOutputStream bytes = new ByteArrayOutputStream();
        byte[] buffer = new byte[4096];
        int length;
        while ((length = in.read(buffer)) != -1) {
            if (bytes.size() + length > limit) throw new IOException("Release metadata is too large.");
            bytes.write(buffer, 0, length);
        }
        return bytes.toByteArray();
    }

    private HttpsURLConnection connect(String route) throws Exception {
        URL url = new URL("https://github.com/" + repository + "/releases/" + route);
        for (int redirect = 0; redirect < 8; redirect++) {
            if (!"https".equals(url.getProtocol()) || (url.getPort() != -1 && url.getPort() != 443) || url.getUserInfo() != null ||
                    !Arrays.asList("github.com", "release-assets.githubusercontent.com", "objects.githubusercontent.com", "github-releases.githubusercontent.com").contains(url.getHost()))
                throw new IOException("Update redirected outside the approved GitHub download service.");
            HttpsURLConnection response = (HttpsURLConnection) url.openConnection();
            response.setConnectTimeout(15000);
            response.setReadTimeout(20000);
            response.setInstanceFollowRedirects(false);
            int status = response.getResponseCode();
            if (status == 200) return response;
            String destination = response.getHeaderField("Location");
            response.disconnect();
            if (status < 300 || status >= 400 || destination == null)
                throw new IOException("GitHub could not serve the update (HTTP " + status + "). Try again later.");
            url = new URL(url, destination);
        }
        throw new IOException("Too many redirects while contacting GitHub.");
    }
}
