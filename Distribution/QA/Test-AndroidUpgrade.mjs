import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { readFile } from 'node:fs/promises';

const [oldApk, newApk, pairFile] = process.argv.slice(2);
const namespace = 'io.raint.mobile.studio.qa';
const port = 43825;
const versionCode = () => adb('shell', 'dumpsys', 'package', namespace).match(/versionCode=(\d+)/)?.[1];
const pause = ms => new Promise(resolve => setTimeout(resolve, ms));
function adb(...args) {
    const result = spawnSync('adb', args, { encoding: 'utf8', timeout: 45000, windowsHide: true });
    if (result.status !== 0) throw new Error(result.stderr || result.stdout || result.error);
    return result.stdout.trim();
}
async function inspect(fn, value) {
    adb('shell', 'am', 'start', '-n', `${namespace}/io.raint.mobile.MainActivity`);
    for (let attempt = 0; attempt < 35; attempt++) {
        await pause(300);
        const listing = adb('shell', 'cat', '/proc/net/unix');
        const pid = adb('shell', 'pidof', namespace);
        if (!listing.includes(`@webview_devtools_remote_${pid}`)) continue;
        adb('forward', `tcp:${port}`, `localabstract:webview_devtools_remote_${pid}`);
        const targets = await (await fetch(`http://127.0.0.1:${port}/json`)).json();
        const tab = targets.find(item => item.url === 'https://app.raint.local/index.html');
        if (!tab) continue;
        const url = new URL(tab.webSocketDebuggerUrl);
        url.host = `127.0.0.1:${port}`;
        const socket = new WebSocket(url);
        try {
            return await new Promise((resolve, reject) => {
                const timer = setTimeout(() => reject(new Error('The Android app did not finish loading.')), 9000);
                socket.addEventListener('error', () => { clearTimeout(timer); reject(new Error('Could not open the Android WebView.')); });
                socket.addEventListener('open', () => socket.send(JSON.stringify({ id: 2, method: 'Runtime.enable', params: {} })));
                const evaluate = () => socket.send(JSON.stringify({ id: 1, method: 'Runtime.evaluate', params: {
                    expression: `(${fn.toString()})(${JSON.stringify(value)})`, returnByValue: true, awaitPromise: true
                } }));
                socket.addEventListener('message', ({ data }) => {
                    const message = JSON.parse(data);
                    if (message.id === 2 && !message.error) { evaluate(); return; }
                    if (message.id !== 1) return;
                    clearTimeout(timer);
                    if (message.error) reject(new Error(message.error.message));
                    else if (message.result.exceptionDetails) reject(new Error(message.result.exceptionDetails.exception?.description ?? message.result.exceptionDetails.text));
                    else resolve(message.result.result.value);
                });
            });
        } finally { socket.close(); }
    }
    throw new Error('Could not attach to the QA app.');
}

assert.ok(oldApk && newApk, 'Pass same-signer old and new QA APKs.');
try {
    adb('install', '-r', '-d', oldApk);
    const before = versionCode();
    assert.ok(before === '2' || before === '3', 'Use a pre-release QA APK with version code 2 or 3.');
    const pairing = pairFile ? (await readFile(pairFile, 'utf8')).trim() : '';
    let paired;
    let original;
    if (pairing) {
        paired = await inspect(async code => {
            while (typeof call !== 'function') await new Promise(r => setTimeout(r, 100));
            const result = await call('pair', { code });
            return result.status === 200 && !!result.peer;
        }, pairing);
        assert.ok(paired, 'The earlier version should pair with the isolated Windows relay.');
        original = await inspect(async () => {
            const fetched = await call('get', { file: 'Desktop-Fixture.raint' });
            const project = await readPainting(fetched.blob);
            return { width: project.width, height: project.height, layers: project.layers.length };
        }, null);
    }
    await inspect(async () => {
        while (typeof keep !== 'function' || typeof savePrefs !== 'function') await new Promise(r => setTimeout(r, 100));
        const project = newPainting('Upgrade artwork', 48, 64, true);
        await keep({ id: 'qa-upgrade', title: 'Upgrade artwork', file: 'Upgrade artwork.raint', blob: await writePainting(project), updated: Date.now() });
        prefs.custom = prefs.custom.filter(brush => brush.id !== 'qa-upgrade-brush');
        prefs.custom.push({ ...brushes[0], id: 'qa-upgrade-brush', name: 'Upgrade brush', custom: true });
        savePrefs();
        return true;
    }, null);
    // Give Chromium time to flush Local Storage before Android replaces the app.
    await pause(6000);
    adb('shell', 'am', 'force-stop', namespace);
    assert.match(adb('install', '-r', newApk), /Success/);
    assert.equal(versionCode(), '4');
    const actual = await inspect(async () => {
        while (typeof local !== 'function' || typeof call !== 'function') await new Promise(r => setTimeout(r, 100));
        const row = await local('qa-upgrade');
        return { title: row.title, bytes: row.blob.size, brush: prefs.custom.some(brush => brush.id === 'qa-upgrade-brush'),
            updaterEnabled: (await call('updateStatus')).enabled };
    }, null);
    assert.equal(actual.title, 'Upgrade artwork');
    assert.ok(actual.bytes > 0, 'The editable painting archive should survive.');
    assert.ok(actual.brush, 'The custom brush should survive.');
    assert.equal(actual.updaterEnabled, false);
    console.log(`PASS Galaxy QA APK updated in place from code ${before} to 4. IndexedDB artwork and custom brush survived.`);
    if (paired) {
        const sync = await inspect(async () => {
            const current = await call('status');
            if (!current.peer) throw new Error('The pairing was lost.');
            const file = 'Desktop-Fixture.raint';
            const fetched = await call('get', { file, peer: current.peer });
            const project = await readPainting(fetched.blob);
            const saved = await call('put', { file, revision: fetched.revision, peer: current.peer }, await writePainting(project));
            return { width: project.width, height: project.height, layers: project.layers.length, status: saved.status };
        }, null);
        assert.deepEqual(sync, { ...original, status: 200 });
        console.log('PASS Stored pairing survived and the upgraded Android app loaded and saved the editable PC test project.');
    }
} finally {
    try { adb('forward', '--remove', `tcp:${port}`); } catch { }
}
