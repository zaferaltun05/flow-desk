// Bridge to the program, translations and small DOM helpers.
const pending = new Map();
const listeners = new Map();
let nextId = 1;

window.chrome.webview.addEventListener('message', ({ data }) => {
  if (data.event) { for (const f of listeners.get(data.event) ?? []) f(data.data); return; }
  const p = pending.get(data.id);
  pending.delete(data.id);
  if (data.error) p?.reject(data.error); else p?.resolve(data.result);
});

export const call = (method, params = {}) => new Promise((resolve, reject) => {
  const id = nextId++;
  pending.set(id, { resolve, reject });
  window.chrome.webview.postMessage({ id, method, params });
});

/** Subscribes to a program event; returns the function that ends the subscription. */
export function on(name, f) {
  if (!listeners.has(name)) listeners.set(name, new Set());
  listeners.get(name).add(f);
  return () => listeners.get(name).delete(f);
}

export const state = { language: 'en', theme: 'dark', app: null };
let texts = {};

export async function loadLanguage(setting) {
  state.language = setting === 'auto' ? (navigator.language.startsWith('tr') ? 'tr' : 'en') : setting;
  texts = await (await fetch(`i18n/${state.language}.json`)).json();
  document.documentElement.lang = state.language;
}

export function applyTheme(setting) {
  state.theme = setting === 'auto' ? (matchMedia('(prefers-color-scheme: dark)').matches ? 'dark' : 'light') : setting;
  document.documentElement.dataset.theme = state.theme;
}

export const has = key => key in texts;
export const t = (key, args = {}) => (texts[key] ?? key).replace(/\{(\w+)\}/g, (m, n) => args[n] ?? m);

export const fieldLabel = (type, key) => t(has(`field.${type}.${key}`) ? `field.${type}.${key}` : `field.${key}`);

/** Turns a message from the program (key and values) into a sentence. */
export function say(message, flowName = id => id) {
  if (!message?.key) return String(message?.message ?? message);
  const args = { ...message.args };
  if (args.field) { const cut = args.field.lastIndexOf('.'); args.field = fieldLabel(args.field.slice(0, cut), args.field.slice(cut + 1)); }
  if (args.problem) args.problem = t(args.problem);
  if (args.op) args.op = t(`option.${args.op}`);
  if (args.workflow) args.workflow = flowName(args.workflow);
  return t(message.key, args).trim();
}

export const when = iso => new Date(iso).toLocaleString(state.language, { dateStyle: 'medium', timeStyle: 'short' });
export const duration = ms => ms < 1000 ? `${ms} ms` : ms < 60000 ? `${(ms / 1000).toLocaleString(state.language, { maximumFractionDigits: 1 })} s` : `${Math.floor(ms / 60000)}:${String(Math.floor(ms / 1000) % 60).padStart(2, '0')}`;

/** h('button', { class: 'x', onclick }, 'text', child) — text is always inserted as text. */
export function h(tag, props = {}, ...children) {
  const el = document.createElement(tag);
  for (const [k, v] of Object.entries(props)) {
    if (v === undefined || v === null || v === false) continue;
    if (k.startsWith('on')) el.addEventListener(k.slice(2), v);
    else if (k in el && k !== 'list' && typeof v !== 'string') el[k] = v;
    else if (k === 'value') el.value = v;
    else el.setAttribute(k, v === true ? '' : v);
  }
  el.append(...children.flat().filter(c => c !== null && c !== undefined && c !== false));
  return el;
}

const SVG = 'http://www.w3.org/2000/svg';
export function s(tag, props = {}, ...children) {
  const el = document.createElementNS(SVG, tag);
  for (const [k, v] of Object.entries(props)) el.setAttribute(k, v);
  el.append(...children);
  return el;
}

// Line symbols on a 20-unit grid, drawn for this app.
const ICONS = {
  flows: 'M3 4h5v5H3zM12 11h5v5h-5zM8 6.5h6.5V11', history: 'M10 5v5l3 2M3.5 10a6.5 6.5 0 1 0 2-4.7M3 3v3.5h3.5', settings: 'M3 6h8M15 6h2M3 14h2M9 14h8M13 4v4M7 12v4',
  file: 'M5 2.5h7l3.5 3.5v11.5H5zM12 2.5V6h3.5', app: 'M3 4h14v12H3zM3 7.5h14', input: 'M2.5 6h15v8.5h-15zM5.5 9h1M9.5 9h1M13.5 9h1M7 12h6', script: 'M4 5l4 5-4 5M10 15h6',
  web: 'M10 3a7 7 0 1 0 .01 0M3 10h14M10 3c-4.5 4-4.5 10 0 14M10 3c4.5 4 4.5 10 0 14',
  logic: 'M10 3l7 7-7 7-7-7z', data: 'M7 3H5v5.5L3.5 10 5 11.5V17h2M13 3h2v5.5l1.5 1.5-1.5 1.5V17h-2', flow: 'M4 10h12M11.5 5.5L16 10l-4.5 4.5',
  run: 'M6 4l10 6-10 6z', dry: 'M2.5 10S5.5 5 10 5s7.5 5 7.5 5-3 5-7.5 5-7.5-5-7.5-5zM10 8a2 2 0 1 0 .01 0', step: 'M4 4l7 6-7 6zM15 4v12', pause: 'M7 4v12M13 4v12', stop: 'M5 5h10v10H5z',
  undo: 'M4 8h8a4 4 0 0 1 0 8H8M7 4.5L3.5 8 7 11.5', redo: 'M16 8H8a4 4 0 0 0 0 8h4M13 4.5L16.5 8 13 11.5', back: 'M16 10H4M8.5 5.5L4 10l4.5 4.5', plus: 'M10 4v12M4 10h12', minus: 'M4 10h12',
  fit: 'M3 7V3h4M17 7V3h-4M3 13v4h4M17 13v4h-4', trash: 'M4 6h12M8 6V3.5h4V6M5.5 6l1 11h7l1-11', copy: 'M7 7h9v10H7zM13 7V3H4v10h3', close: 'M5 5l10 10M15 5L5 15', target: 'M10 2v4M10 14v4M2 10h4M14 10h4M10 6a4 4 0 1 0 .01 0',
};
export const icon = name => s('svg', { viewBox: '0 0 20 20', class: 'icon', 'aria-hidden': 'true' }, s('path', { d: ICONS[name] }));

export const button = (label, onclick, { kind = '', symbol, title, disabled } = {}) =>
  h('button', { class: `btn ${kind}`, type: 'button', onclick, title, disabled }, symbol && icon(symbol), label && h('span', {}, label));
export const iconButton = (symbol, label, onclick, props = {}) =>
  h('button', { class: 'btn icon-only', type: 'button', 'aria-label': label, title: label, onclick, ...props }, icon(symbol));

export function toast(text, bad = false) {
  const el = h('div', { class: `toast${bad ? ' bad' : ''}` }, h('span', {}, text), iconButton('close', t('ui.close'), () => el.remove()));
  document.getElementById('toasts').append(el);
  setTimeout(() => el.remove(), bad ? 12000 : 5000);
}

/** Runs an action and shows a failure instead of losing it. */
export const guard = f => async (...args) => { try { return await f(...args); } catch (e) { toast(say(e), true); if (!e.key) console.error(e); } };

/** Modal dialog on the native element: focus is trapped and Esc cancels. Resolves with the chosen value. */
export function dialog(title, content, buttons) {
  return new Promise(resolve => {
    let answer = null;
    const box = h('dialog', { 'aria-labelledby': 'dlg-title' }, h('h2', { id: 'dlg-title' }, title), h('div', { class: 'dlg-body' }, content),
      h('div', { class: 'dlg-buttons' }, buttons.map(([label, value, kind]) => button(label, () => { answer = value; box.close(); }, { kind }))));
    box.addEventListener('close', () => { box.remove(); resolve(answer); });
    document.body.append(box);
    box.showModal();
  });
}
export const confirmBox = (title, yes) => dialog(title, '', [[t('ui.cancel'), false], [yes, true, 'danger']]);

export const option = (value, label, chosen) => h('option', { value, selected: value === chosen }, label);
export const select = (value, options, onchange, props = {}) => h('select', { onchange: e => onchange(e.target.value), ...props }, options.map(([v, l]) => option(v, l, value)));
let labelId = 0;
/** Label above a control, connected for screen readers. */
export function labelled(label, control, extra) {
  const target = control.matches('input,select,textarea') ? control : control.querySelector('input,select,textarea');
  target.id = `f${++labelId}`;
  return h('div', { class: 'field' }, h('label', { for: target.id }, label), control, extra);
}
export function check(label, checked, onchange) {
  return h('label', { class: 'check' }, h('input', { type: 'checkbox', checked, onchange: e => onchange(e.target.checked) }), h('span', {}, label));
}
