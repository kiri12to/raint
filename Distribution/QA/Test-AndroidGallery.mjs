import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { readFile } from 'node:fs/promises';

const [apk, pairingFile] = process.argv.slice(2);
const namespace = 'io.raint.mobile.studio.qa';
const port = 43826;
const pause = ms => new Promise(resolve => setTimeout(resolve, ms));
function adb(...args) {
    const command = spawnSync('adb', args, { encoding: 'utf8', windowsHide: true, timeout: 45000 });
    if (command.status !== 0) throw new Error(command.stderr || command.stdout || command.error);
    return command.stdout.trim();
}

async function connect() {
    adb('shell', 'am', 'start', '-n', `${namespace}/io.raint.mobile.MainActivity`);
    for (let i = 0; i < 30; i++) {
        await pause(300);
        const pid = adb('shell', 'pidof', namespace);
        if (!pid || !adb('shell', 'cat', '/proc/net/unix').includes(`@webview_devtools_remote_${pid}`)) continue;
        adb('forward', `tcp:${port}`, `localabstract:webview_devtools_remote_${pid}`);
        const targets = await (await fetch(`http://127.0.0.1:${port}/json`)).json();
        const page = targets.find(target => target.url === 'https://app.raint.local/index.html');
        if (!page) continue;
        return new WebSocket(page.webSocketDebuggerUrl.replace(/127\.0\.0\.1:\d+|localhost:\d+/, `127.0.0.1:${port}`));
    }
    throw new Error('Could not open the QA gallery.');
}

assert.ok(apk, 'Pass the debug QA APK.');
adb('install', '-r', apk);
let socket;
try {
    socket = await connect();
    await new Promise((resolve, reject) => {
        socket.addEventListener('open', resolve, { once: true });
        socket.addEventListener('error', reject, { once: true });
    });
    const pending = new Map();
    let sequence = 0;
    socket.addEventListener('message', ({ data }) => {
        const response = JSON.parse(data);
        const callback = pending.get(response.id);
        if (!callback) return;
        pending.delete(response.id);
        callback(response);
    });
    function command(method, params = {}) {
        return new Promise((resolve, reject) => {
            const id = ++sequence;
            const timeout = setTimeout(() => reject(new Error(`${method} timed out`)), 14000);
            pending.set(id, response => {
                clearTimeout(timeout);
                const error = response.error?.message ?? response.result?.exceptionDetails?.exception?.description;
                if (error) reject(new Error(error));
                else resolve(response.result);
            });
            socket.send(JSON.stringify({ id, method, params }));
        });
    }
    async function run(fn, value) {
        const result = await command('Runtime.evaluate', { expression: `(${fn})(${JSON.stringify(value ?? null)})`, awaitPromise: true, returnByValue: true });
        return result.result.value;
    }
    async function waitFor(fn, value) {
        for (let i = 0; i < 35; i++) {
            if (await run(fn, value)) return;
            await pause(150);
        }
        throw new Error(`Gallery state did not change: ${fn}`);
    }
    async function hold(title) {
        const point = await run(name => {
            const card = [...document.querySelectorAll('.card')].find(item => item.querySelector('strong').textContent === name);
            if (!card) throw new Error(`Missing card: ${name}`);
            card.scrollIntoView({ block: 'center' });
            const { x, y, width, height } = card.getBoundingClientRect();
            return { x: x + width / 2, y: y + height / 2 };
        }, title);
        await command('Input.dispatchTouchEvent', { type: 'touchStart', touchPoints: [point] });
        await pause(700);
        await command('Input.dispatchTouchEvent', { type: 'touchEnd', touchPoints: [] });
        assert.equal(await run(() => document.querySelector('#panel-title').textContent), title);
        assert.equal(await run(() => current), null);
    }
    async function click(label) {
        await run(label => {
            const button = [...document.querySelectorAll('#panel-content button')].find(button => button.textContent === label);
            if (!button) throw new Error(`Missing action: ${label}`);
            button.click();
        }, label);
    }
    async function rename(title, value) {
        await hold(title);
        await click('Rename…');
        await run(value => { document.querySelector('#panel-content input').value = value; }, value);
        await click('Rename');
        await waitFor(value => [...document.querySelectorAll('.card strong')].some(card => card.textContent === value) && !document.querySelector('#panel').open, value);
    }
    async function remove(title) {
        await hold(title);
        await click('Delete…');
        await click('Delete painting');
        await waitFor(value => ![...document.querySelectorAll('.card strong')].some(card => card.textContent === value) && !document.querySelector('#panel').open, title);
    }
    await command('Runtime.enable');
    await waitFor(() => typeof drawGallery === 'function' && document.readyState === 'complete');
    await run(async () => {
        const painting = newPainting('Gallery QA original', 48, 64, true);
        await keep({ ...newRow(painting), id: 'qa-gallery-project', blob: await writePainting(painting) });
        await drawGallery();
    });
    await rename('Gallery QA original', 'Gallery QA renamed');
    assert.deepEqual(await run(async () => {
        const row = await local('qa-gallery-project');
        const painting = await readPainting(row.blob);
        return [row.title, painting.title, painting.width, painting.height, painting.layers.length];
    }), ['Gallery QA renamed', 'Gallery QA renamed', 48, 64, 1]);
    await remove('Gallery QA renamed');
    assert.equal(await run(async () => (await local('qa-gallery-project')) == null), true);
    console.log('PASS Galaxy gallery long-press opens actions without opening the project. Rename preserves the editable archive and confirmed delete removes it.');
    if (pairingFile) {
        const originalTitle = await run(async code => {
            const response = await call('pair', { code });
            peer = response.peer;
            useRemote(response);
            await drawGallery();
            return remote.get('Desktop-Fixture.raint').title;
        }, (await readFile(pairingFile, 'utf8')).trim());
        await rename(originalTitle, 'Gallery QA synced rename');
        assert.equal(await run(() => remote.get('Desktop-Fixture.raint').title), 'Gallery QA synced rename');
        await remove('Gallery QA synced rename');
        assert.equal(await run(async () => (await call('get', { file: 'Desktop-Fixture.raint', peer })).status), 410);
        console.log('PASS Phone long-press rename and delete update the PC gallery through the native sync bridge.');
    }
} finally {
    socket?.close();
    try { adb('forward', '--remove', `tcp:${port}`); } catch { }
}
