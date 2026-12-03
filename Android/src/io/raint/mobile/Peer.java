package io.raint.mobile;

import java.net.URL;
import java.net.URLEncoder;
import java.security.MessageDigest;
import java.security.cert.CertificateException;
import java.security.cert.X509Certificate;
import javax.net.ssl.HttpsURLConnection;
import javax.net.ssl.SSLContext;
import javax.net.ssl.TrustManager;
import javax.net.ssl.X509TrustManager;

final class Peer {
    final String host, pin, token;
    final int port;

    Peer(String text) {
        String[] values = text.trim().split("\\|", -1);
        if (values.length != 5 || !values[0].equals("raint1") ||
            !values[1].matches("[0-9]{1,3}(\\.[0-9]{1,3}){3}") ||
            !values[2].matches("[0-9]{1,5}") ||
            !values[3].matches("[0-9a-f]{64}") || !values[4].matches("[0-9a-f]{64}"))
            throw new IllegalArgumentException("Paste the pairing code from Raint Phone Sync on Windows.");
        for (String part : values[1].split("\\.")) {
            if (Integer.parseInt(part) > 255) throw new IllegalArgumentException("Invalid PC address.");
        }
        host = values[1]; port = Integer.parseInt(values[2]); pin = values[3]; token = values[4];
        if (port < 1 || port > 65535) throw new IllegalArgumentException("Invalid PC port.");
    }

    HttpsURLConnection connect(String filename, String method) throws Exception {
        byte[] expected = new byte[32];
        for (int i = 0; i < expected.length; i++) expected[i] = (byte)Integer.parseInt(pin.substring(i * 2, i * 2 + 2), 16);
        SSLContext cipher = SSLContext.getInstance("TLS");
        cipher.init(null, new TrustManager[]{new X509TrustManager() {
            @Override public void checkClientTrusted(X509Certificate[] chain, String auth) throws CertificateException {
                throw new CertificateException("Client certificates are unsupported.");
            }
            @Override public void checkServerTrusted(X509Certificate[] chain, String auth) throws CertificateException {
                try {
                    if (chain == null || chain.length == 0 ||
                        !MessageDigest.isEqual(expected, MessageDigest.getInstance("SHA-256").digest(chain[0].getEncoded())))
                        throw new CertificateException("The PC certificate does not match the pairing code.");
                    chain[0].checkValidity();
                } catch (CertificateException e) { throw e; }
                catch (Exception e) { throw new CertificateException(e); }
            }
            @Override public X509Certificate[] getAcceptedIssuers() { return new X509Certificate[0]; }
        }}, null);
        String path = filename.isEmpty() ? "/v1/projects" : "/v1/project?file=" + URLEncoder.encode(filename, "UTF-8");
        HttpsURLConnection connection = (HttpsURLConnection)new URL("https", host, port, path).openConnection();
        connection.setSSLSocketFactory(cipher.getSocketFactory());
        connection.setHostnameVerifier((hostname, session) -> host.equals(hostname));
        connection.setRequestProperty("Authorization", "Bearer " + token);
        connection.setRequestMethod(method);
        connection.setInstanceFollowRedirects(false);
        connection.setConnectTimeout(3500);
        connection.setReadTimeout(20000);
        return connection;
    }
}
