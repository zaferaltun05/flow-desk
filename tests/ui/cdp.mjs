// Minimal driver for the real FlowDesk window over the Chrome DevTools protocol. No packages needed (Node 22+).
import { spawn } from 'node:child_process';
import { readFileSync, rmSync, writeFileSync } from 'node:fs';

export const sleep = ms => new Promise(r => setTimeout(r, ms));

export async function launch(exe, data) {
  // The browser picks a free port and writes it to this file. A file of the last run would name a dead port.
  const portFile = `${data}/webview/EBWebView/DevToolsActivePort`;
  rmSync(portFile, { force: true });
  const child = spawn(exe, [], { env: { ...process.env, FLOWDESK_DATA: data, WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS: '--remote-debugging-port=0' } });
  let target;
  for (let i = 0; i < 600 && !target && child.exitCode === null; i++) { // the first start on a new computer is slow
    await sleep(100);
    try { target = (await (await fetch(`http://127.0.0.1:${readFileSync(portFile, 'utf8').split('\n')[0]}/json`)).json()).find(x => x.type === 'page' && x.url.includes('index.html')); } catch { /* not up yet */ }
  }
  if (!target) { child.kill(); throw new Error(`The window did not open (exit code ${child.exitCode})`); }
  const ws = new WebSocket(target.webSocketDebuggerUrl);
  await new Promise((ok, bad) => { ws.onopen = ok; ws.onerror = bad; });
  let id = 0;
  const waiting = new Map(), errors = [];
  ws.onmessage = ({ data: text }) => {
    const m = JSON.parse(text);
    if (m.method === 'Runtime.exceptionThrown') errors.push(m.params.exceptionDetails.exception?.description ?? m.params.exceptionDetails.text);
    if (m.method === 'Runtime.consoleAPICalled' && m.params.type === 'error') errors.push(m.params.args.map(a => a.description ?? a.value).join(' '));
    const w = waiting.get(m.id);
    if (w) { waiting.delete(m.id); m.error ? w[1](new Error(m.error.message)) : w[0](m.result); }
  };
  const send = (method, params = {}) => new Promise((ok, bad) => { waiting.set(++id, [ok, bad]); ws.send(JSON.stringify({ id, method, params })); });
  await send('Runtime.enable');
  await send('Page.enable');

  const page = {
    child, errors, send,
    async eval(code) {
      const r = await send('Runtime.evaluate', { expression: `(async()=>{${code}})()`, awaitPromise: true, returnByValue: true });
      if (r.exceptionDetails) throw new Error(r.exceptionDetails.exception?.description ?? r.exceptionDetails.text);
      return r.result.value;
    },
    async until(expression, what = expression, ms = 8000) {
      for (const end = Date.now() + ms; Date.now() < end; await sleep(50)) { const v = await page.eval(`return ${expression}`); if (v) return v; }
      throw new Error(`Timed out: ${what}`);
    },
    /** Centre of the first element that matches the selector and, if given, contains the text. */
    async at(selector, text) {
      const find = `(()=>{const e=[...document.querySelectorAll(${JSON.stringify(selector)})].find(e=>${text ? `e.textContent.includes(${JSON.stringify(text)})` : 'true'}&&e.getClientRects().length);if(!e)return null;e.scrollIntoView({block:'nearest',inline:'nearest'});const r=e.getBoundingClientRect();return[r.x+r.width/2,r.y+r.height/2]})()`;
      return page.until(find, `${selector} ${text ?? ''}`);
    },
    mouse: (type, [x, y], buttons = 0) => send('Input.dispatchMouseEvent', { type, x, y, button: type === 'mouseMoved' && !buttons ? 'none' : 'left', buttons, clickCount: type === 'mouseMoved' ? 0 : 1 }),
    async click(selector, text) { const p = await page.at(selector, text); await page.mouse('mouseMoved', p); await page.mouse('mousePressed', p, 1); await page.mouse('mouseReleased', p); await sleep(60); },
    async drag(from, to) {
      await page.mouse('mouseMoved', from); await page.mouse('mousePressed', from, 1);
      for (let i = 1; i <= 8; i++) await page.mouse('mouseMoved', from.map((v, k) => v + (to[k] - v) * i / 8), 1);
      await page.mouse('mouseReleased', to); await sleep(80);
    },
    async key(key, { code = key, vk = 0, ctrl = false } = {}) {
      const p = { key, code, windowsVirtualKeyCode: vk, modifiers: ctrl ? 2 : 0 };
      await send('Input.dispatchKeyEvent', { type: 'rawKeyDown', ...p }); await send('Input.dispatchKeyEvent', { type: 'keyUp', ...p }); await sleep(60);
    },
    /** Replaces the text of the field with this label, like a user who types and leaves it. */
    async fill(label, value) {
      await page.until(`[...document.querySelectorAll('label')].some(l=>l.textContent===${JSON.stringify(label)})`, `field ${label}`);
      await page.eval(`const l=[...document.querySelectorAll('label')].find(l=>l.textContent===${JSON.stringify(label)});const e=document.getElementById(l.htmlFor);e.focus();e.select?.()`);
      await send('Input.insertText', { text: value });
      await page.eval('document.activeElement.blur()'); await sleep(60);
    },
    async shot(file) { await sleep(350); writeFileSync(file, Buffer.from((await send('Page.captureScreenshot', { format: 'png' })).data, 'base64')); },
    async close() { ws.close(); child.kill(); await Promise.race([new Promise(r => child.once('exit', r)), sleep(4000)]); await sleep(500); },
  };
  return page;
}
