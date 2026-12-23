// Drives the real window: node tests/ui/smoke.mjs [path to FlowDesk.exe] [--shots]
// Uses its own temporary data folder; the user's workflows are not touched.
import assert from 'node:assert/strict';
import { createServer } from 'node:http';
import { existsSync, mkdirSync, mkdtempSync, readdirSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { launch, sleep } from './cdp.mjs';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../..');
const args = process.argv.slice(2);
const exe = path.resolve(args.find(a => !a.startsWith('--')) ?? path.join(root, 'src/FlowDesk.App/bin/Debug/net10.0-windows/FlowDesk.exe'));
const shots = args.includes('--shots') ? path.join(root, 'docs/screenshots') : null;
const work = mkdtempSync(path.join(tmpdir(), 'flowdesk-ui-'));
const data = path.join(work, 'data');
const done = [];
const ok = name => { done.push(name); console.log(`ok   ${name}`); };
const set = (page, key, value) => page.eval(`const c=await import('./js/core.js');await c.call('settings.set',{key:'${key}',value:'${value}'})`);

const web = createServer((q, r) => { r.setHeader('content-type', 'application/json'); r.end('{"release":{"name":"Güz sürümü"}}'); });
await new Promise(r => web.listen(0, '127.0.0.1', r));
const url = `http://127.0.0.1:${web.address().port}/release`;
// Files for the pictures; the real Downloads folder is never read.
const demo = path.join(work, 'Downloads');
mkdirSync(demo);
for (const f of ['invoice-0412.pdf', 'meeting notes.docx', 'product photo.jpg', 'price list.xlsx']) writeFileSync(path.join(demo, f), 'demo');
// Pictures are published, so the temporary folder (with the account name) is shown as C:\Demo.
const hide = p => p.eval(`const w=document.createTreeWalker(document.body,NodeFilter.SHOW_TEXT);while(w.nextNode())w.currentNode.data=w.currentNode.data.replaceAll(${JSON.stringify(work)},'C:\\\\Demo');for(const i of document.querySelectorAll('input,textarea'))i.value=i.value.replaceAll(${JSON.stringify(work)},'C:\\\\Demo').replace(/C:\\\\Users\\\\[^\\\\]+/g,'C:\\\\Demo')`);
const target = path.join(work, 'out', 'release.txt');

let page;
try {
  const t0 = Date.now();
  page = await launch(exe, data);
  await page.until("document.querySelector('dialog[open]')", 'first-use guide');
  console.log(`     window usable after ${Date.now() - t0} ms`);
  await set(page, 'language', 'en'); await set(page, 'theme', 'dark'); await set(page, 'closeToTray', 'false');
  await page.eval('location.reload()'); await sleep(600);
  await page.click('dialog button', 'Next'); await page.click('dialog button', 'Next'); await page.click('dialog button', 'Start');
  ok('first-use guide');

  await page.click('button', 'New workflow');
  await page.until("document.querySelector('.editor .node')");
  await page.fill('Name', 'Fetch release notes');
  for (const step of ['HTTP request', 'Read JSON value', 'Write text file']) await page.click('.palette button', step);
  await page.click('.zoom button:last-child');
  await page.click('.node', 'HTTP request'); await page.fill('Address (http or https)', url);
  await page.click('.node', 'Read JSON value'); await page.fill('Value, for example items[0].name', 'release.name');
  await page.click('.node', 'Write text file'); await page.fill('Path', target); await page.fill('Text', '{{value}}');
  const edges = () => page.eval("return document.querySelectorAll('.edge').length");
  assert.equal(await edges(), 3);
  ok('build a workflow from the palette');

  // Undo and redo, delete with connections, then connect by dragging from a port.
  await page.click('.node', 'Read JSON value'); await page.key('Delete', { vk: 46 });
  assert.equal(await edges(), 1);
  await page.key('z', { code: 'KeyZ', vk: 90, ctrl: true });
  assert.equal(await edges(), 3);
  const errorPort = await page.eval("const n=[...document.querySelectorAll('.node')].find(n=>n.textContent.includes('HTTP request')).querySelector('.port.error').getBoundingClientRect();return[n.x+n.width/2,n.y+n.height/2]");
  await page.click('.zoom button'); // any zoom level must work
  const port2 = await page.eval("const n=[...document.querySelectorAll('.node')].find(n=>n.textContent.includes('HTTP request')).querySelector('.port.error').getBoundingClientRect();return[n.x+n.width/2,n.y+n.height/2]");
  assert.notDeepEqual(errorPort, port2);
  await page.drag(port2, await page.at('.node', 'Write text file'));
  assert.equal(await edges(), 4);
  await page.key('z', { code: 'KeyZ', vk: 90, ctrl: true });
  assert.equal(await edges(), 3);
  ok('undo, delete and connect with the mouse');

  await page.key('F6', { vk: 117 });
  await page.until("document.querySelector('.run-end.succeeded')", 'dry run');
  assert.equal(existsSync(target), false);
  ok('dry run changes nothing');

  await page.click('.toolbar button', 'Run');
  await page.until("document.querySelector('dialog[open]')", 'approval');
  if (shots) await hide(page), await page.shot(path.join(shots, 'approval-dark.png'));
  await page.click('dialog button', 'Approve and run');
  await page.until("document.querySelector('.run-end.succeeded')&&!document.querySelector('.step.preview')", 'real run');
  assert.equal(readFileSync(target, 'utf8'), 'Güz sürümü');
  ok('approve and run: HTTP, JSON and file on disk');

  await page.click('.toolbar button', 'Run');
  await page.until("document.querySelector('.run-end.failed')", 'existing file is not overwritten');
  ok('failure is shown, existing file kept');

  await page.eval(`const c=await import('./js/core.js');for(const n of ['sortDownloads','siteCheck']){const f=await c.call('flows.template',{name:n,language:'en'});for(const x of f.nodes)for(const k in x.props)x.props[k]=x.props[k].replaceAll('{{downloads}}',${JSON.stringify(demo)});await c.call('flows.save',{workflow:f})}`);
  await page.close();
  page = await launch(exe, data);
  await page.until("document.querySelectorAll('.flow-row').length===3", 'workflows after restart');
  await page.click('.flow-name', 'Fetch release notes');
  await page.until("document.querySelectorAll('.node').length===4");
  assert.equal(await edges(), 3);
  ok('everything is there after a restart');

  // Both languages, both themes, smallest window: no missing text, no clipped button, readable contrast.
  const audit = `
    const lum=c=>{const[r,g,b]=c.map(v=>{v/=255;return v<=.03928?v/12.92:((v+.055)/1.055)**2.4});return .2126*r+.7152*g+.0722*b};
    const rgb=s=>(s.match(/[\\d.]+/g)||[]).map(Number);
    const back=e=>{for(;e;e=e.parentElement){const c=rgb(getComputedStyle(e).backgroundColor);if(c.length===3||c[3]===1)return c.slice(0,3)}return[255,255,255]};
    const bad=[];
    for(const e of document.querySelectorAll('body *')){
      if(!e.getClientRects().length)continue;
      const own=[...e.childNodes].some(n=>n.nodeType===3&&n.textContent.trim());
      if(own&&/^(ui|node|do|field|error|check|port|option|template|family)\\.[a-zA-Z.]+$/.test(e.textContent.trim()))bad.push('missing text '+e.textContent);
      if([...e.childNodes].some(n=>n.nodeType===3&&/^(null|undefined|false|true|NaN)$/.test(n.data.trim())))bad.push('raw value in '+e.tagName+' '+e.className);
      if(e.matches('button,h1,h2,label')&&e.scrollWidth>e.clientWidth+1&&getComputedStyle(e).textOverflow!=='ellipsis')bad.push('clipped '+e.textContent);
      if(own&&!e.closest(':disabled')&&!e.closest('option')){const a=lum(rgb(getComputedStyle(e).color).slice(0,3)),b=lum(back(e)),k=(Math.max(a,b)+.05)/(Math.min(a,b)+.05);if(k<4.5)bad.push('contrast '+k.toFixed(2)+' '+e.className+' '+e.textContent.slice(0,40))}
    }
    if(document.documentElement.scrollWidth>innerWidth)bad.push('page scrolls sideways');
    return [...new Set(bad)]`;
  const found = [];
  for (const language of ['en', 'tr']) for (const theme of ['dark', 'light']) {
    await set(page, 'language', language); await set(page, 'theme', theme);
    await page.eval('location.reload()'); await sleep(700);
    const words = language === 'en' ? ['Workflows', 'History', 'Settings', 'Sort downloads'] : ['Akışlar', 'Geçmiş', 'Ayarlar', 'Sort downloads'];
    for (const [w, hh] of [[1320, 800], [1000, 600]]) {
      await page.send('Emulation.setDeviceMetricsOverride', { width: w, height: hh, deviceScaleFactor: 1, mobile: false });
      const look = async screen => { found.push(...(await page.eval(audit)).map(x => `${language}/${theme}/${w} ${screen}: ${x}`)); if (shots && w > 1000) await hide(page), await page.shot(path.join(shots, `${screen}-${theme}-${language}.png`)); };
      await page.click('#rail button', words[0]); await page.until("document.querySelector('.flow-row')"); await look('workflows');
      await page.click('.flow-name', words[3]); await page.until("document.querySelector('.editor .node')"); await sleep(500);
      await page.key('F6', { vk: 117 }); await page.until("document.querySelector('.run-end')", 'dry run of the template');
      await page.click('.node.file'); await look('editor');
      await page.click('#rail button', words[1]); await page.click('.run-row'); await sleep(200); await look('history');
      await page.click('#rail button', words[2]); await look('settings');
    }
  }
  assert.deepEqual([...new Set(found)], []);
  ok('two languages, two themes, two window sizes: texts, contrast, clipping');

  // Canvas with 200 steps.
  await page.send('Emulation.clearDeviceMetricsOverride');
  const big = await page.eval(`const c=await import('./js/core.js');const f=await c.call('flows.create',{name:'Large'});for(let i=0;i<199;i++){const id='n'+i;f.nodes.push({id,type:'var.set',x:60+(i%20)*240,y:300+Math.floor(i/20)*110,props:{name:'v',value:String(i)},retries:0,retryDelaySeconds:2,timeoutSeconds:60,breakpoint:false});f.edges.push({from:i?'n'+(i-1):f.nodes[0].id,port:'out',to:id})}await c.call('flows.save',{workflow:f});return f.id`);
  await page.eval('location.reload()'); await sleep(700);
  await page.click('.flow-name', 'Large'); await page.until("document.querySelectorAll('.node').length===200");
  await page.eval('window.__f=0;const g=()=>{window.__f++;requestAnimationFrame(g)};g()');
  const from = await page.at('.node[data-id=n45]');
  await page.mouse('mouseMoved', from); await page.mouse('mousePressed', from, 1);
  const t1 = Date.now(), f1 = await page.eval('return window.__f');
  while (Date.now() - t1 < 1500) { const a = (Date.now() - t1) / 100; await page.mouse('mouseMoved', [from[0] + Math.sin(a) * 80, from[1] + Math.cos(a) * 60], 1); }
  const fps = Math.round((await page.eval('return window.__f') - f1) / ((Date.now() - t1) / 1000));
  await page.mouse('mouseReleased', from);
  console.log(`     dragging among 200 steps: ${fps} fps (${big})`);
  assert.ok(fps >= (process.env.CI ? 5 : 45), `${fps} fps`); // the CI machine has no graphics card
  ok('200 steps stay responsive');

  assert.deepEqual(page.errors, []);
  ok('no script errors');
  console.log(`\n${done.length} scenarios passed`);
} catch (e) {
  console.error('FAILED', e);
  if (page) { console.error(page.errors); writeFileSync(path.join(work, 'x'), ''); await page.shot(path.join(root, 'tests/ui/failure.png')).catch(() => {}); }
  process.exitCode = 1;
} finally {
  await page?.close();
  web.close();
  if (work.includes('flowdesk-ui-') && readdirSync(work).length) try { rmSync(work, { recursive: true, force: true, maxRetries: 10, retryDelay: 200 }); } catch { /* WebView2 may hold it a moment longer */ }
}
