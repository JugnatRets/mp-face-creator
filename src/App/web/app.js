import { HEADS, Heads, loadMesh, newFace, NONE, onlineIssues, OVERLAYS, PADS, randomise, randomiseSliders, SLIDERS } from './face.js';
import { STANDARD, stickingOut } from './fit.js';
import { Garments } from './garments.js';
import { setupReference } from './reference.js';
import { release, Renderer } from './renderer.js';
import { aim, takeOff, Tattoos, wear } from './tattoos.js';

const $ = id => document.getElementById(id);
const copy = v => JSON.parse(JSON.stringify(v));
const TABS = ['Parents', 'Features', 'Skin', 'Makeup', 'Hair, eyes', 'Random', 'Mask'];
const GROUPS = { whi: 'White', bla: 'Black', lat: 'Latin', chi: 'Chinese', pak: 'Pakistani', ara: 'Arab' };   // Rockstar's own codes in the file names

let manifest, renderer, mesh, status, palettes = {}, eyeAtlas, thumbs = new Map();
const state = { face: newFace(), saved: '', original: null, file: null, mode: 'full', tab: 0, slot: ['shape', 0], linked: true, undo: [], redo: [], last: '', masks: { m: null, f: null }, maskPack: null };   // a mask is [number, texture], and only for the preview
const NO_LIST = { ready: false, busy: false, stamp: '', unreadable: [], male: [], female: [] };
const ink = { fades: true, pack: null, both: false };   // what the tattoo picker shows. No pack means all of them.
const random = { parts: ['shape', 'skin'], gender: 'any', group: 'any', ancestor: false, strength: 0.5 };

function h(tag, props = {}, ...children) {
  const el = document.createElement(tag);
  for (const [k, v] of Object.entries(props)) {
    if (v == null || v === false) continue;
    if (k.startsWith('on')) el.addEventListener(k.slice(2), v);
    else if (k === 'class') el.className = v;
    else if (k in el && k !== 'list') el[k] = v;
    else el.setAttribute(k, v);
  }
  el.append(...children.flat(9).filter(c => c != null && c !== false));
  return el;
}

async function api(path, body) {
  const reply = await fetch('/api/' + path, body === undefined ? {} : { method: 'POST', body: JSON.stringify(body) });
  const data = await reply.json().catch(() => ({}));
  if (!reply.ok) throw new Error(data.error || 'Something went wrong.');
  return data;
}

let toastTimer;
function toast(text, bad = false) {
  $('toast').textContent = text; $('toast').className = bad ? 'on bad' : 'on';
  clearTimeout(toastTimer); toastTimer = setTimeout(() => { $('toast').className = ''; }, bad ? 8000 : 4000);
}
const attempt = fn => async (...args) => { try { await fn(...args); } catch (e) { toast(e.message, true); } };

// ---------- editing ----------

/** Changes the face and the preview. `done` marks the end of a drag or a single click: that is one undo step. */
function edit(change, done = true) {
  change(state.face);
  show();
  if (done) commit();
}
function commit() {
  const now = JSON.stringify(state.face);
  if (now === state.last) return;
  state.undo.push(state.last); if (state.undo.length > 200) state.undo.shift();
  state.redo = []; state.last = now; refreshBar();
}
function step(from, to) {
  if (!state[from].length) return;
  state[to].push(state.last); state.last = state[from].pop(); state.face = JSON.parse(state.last);
  state.linked = same(state.face); show(); refreshBar(); drawPanel(); drawThumbs();
}
const same = f => f.shape.every((id, i) => id === f.skin[i]);
const show = (face = state.face) => { const [as, mask] = masked(face); return renderer.show(as, mask).catch(e => toast(e.message, true)); };

function load(face, file) {
  state.face = face; state.file = file; state.last = state.saved = JSON.stringify(face); state.original = copy(face);
  state.undo = []; state.redo = []; state.linked = same(face); state.slot = ['shape', 0]; state.styles = {}; state.hairPack = state.maskPack = null;
  show(); refreshBar(); drawPanel(); drawThumbs();
}

let wasDirty = false;
function refreshBar() {
  const dirty = state.last !== state.saved, missing = mesh.heads.missing(state.face), issues = state.mode === 'online' ? onlineIssues(state.face, manifest) : [];
  if (state.mode === 'online' && mesh.hair.find(state.face.style ?? 0, state.face.male)?.set.stock === false) issues.push('add-on hair');
  if (state.mode === 'online' && manifest.overlays.some((o, k) => o.items[state.face.overlays[k].index]?.added)) issues.push('add-on makeup');
  if (state.mode === 'online' && mesh.tattoos.sort(state.face).head.some(t => !t.stock)) issues.push('an add-on tattoo');
  $('file-name').textContent = state.file?.name ?? 'New face';
  $('file-state').textContent = dirty ? 'Not saved' : state.file ? 'Saved' : '';
  $('undo').disabled = !state.undo.length; $('redo').disabled = !state.redo.length;
  $('stage-note').textContent = [
    missing.length ? `${mesh.heads.view.enabled ? `No head pack that’s switched on has ${state.face.male ? 'male' : 'female'} head ${missing.join(' or ')}` : `This face uses add-on ${missing.length > 1 ? 'heads' : 'head'} ${listed(missing)}, and add-on heads are off in Settings`}. The preview shows ${manifest.parents[0].name} instead, but saving keeps the number.` : '',
    hairNote(state.face),
    issues.length ? `GTA Online’s creator can’t make this face: it has ${issues.join(', ')}.` : '',
  ].filter(Boolean).join(' ');
  segmented('gender', [['f', 'Female'], ['m', 'Male']], state.face.male ? 'm' : 'f', setGender); drawFit();
  if (dirty !== wasDirty) { wasDirty = dirty; api('dirty', { dirty }).catch(() => {}); }
}

/** Hair numbers mean different styles for men and women, so each keeps its own while switching back and forth. */
function setGender(v) {
  edit(f => {
    if (f.male === (v === 'm')) return;
    state.styles[f.male ? 'm' : 'f'] = [f.style, f.styleTexture]; f.male = v === 'm';
    [f.style, f.styleTexture] = state.styles[v] ?? [f.style == null ? null : 0, 0];
  });
  state.hairPack = state.maskPack = null; drawPanel(); drawThumbs();
}

/** Why the preview shows no hair for this face, if there is a reason. */
function hairNote({ style, male }) {
  if (style == null || !mesh.hair.view.ready) return '';
  const found = mesh.hair.find(style, male), count = mesh.hair.count(male);
  if (!found) return style < 0 ? '' : `Your game has no hair ${style}: with the packs it loads now, ${male ? 'male' : 'female'} hair ends at ${count - 1}. The preview shows none, but saving keeps the number.`;
  return found.textures ? '' : `Hair ${style} is an empty slot in ${found.set.pack}, so there is nothing to show.`;
}

function segmented(id, options, value, pick) {
  $(id).replaceChildren(...options.map(([v, label]) => h('button', { type: 'button', 'aria-pressed': String(v === value), onclick: () => pick(v) }, label)));
}

// ---------- controls ----------

function slider({ label, value, set, min = 0, max = 1, left, right, note }) {
  const range = h('input', { type: 'range', min, max, step: 0.01, 'aria-label': label }), number = h('input', { type: 'number', min, max, step: 0.01, 'aria-label': `${label} value` });
  const paint = v => {
    range.value = v; const at = x => `${(Math.min(max, Math.max(min, x)) - min) / (max - min) * 100}%`, zero = min < 0 ? 0 : min;
    range.style.setProperty('--a', at(Math.min(zero, v))); range.style.setProperty('--b', at(Math.max(zero, v)));
  };
  const write = v => { number.value = String(Math.round(v * 1000) / 1000); };
  paint(value); write(value);
  range.addEventListener('input', () => { const v = +range.value; paint(v); write(v); edit(f => set(f, v), false); });
  range.addEventListener('change', commit);
  range.addEventListener('dblclick', () => { if (min < 0) { paint(0); write(0); edit(f => set(f, 0)); } });
  number.addEventListener('change', () => { const v = Math.min(max, Math.max(min, Number(number.value) || 0)); paint(v); write(v); edit(f => set(f, v)); });
  return h('div', { class: left ? 'slider' : 'slider plain' }, h('span', {}, label), number,
    h('div', { class: 'track' }, left && h('span', {}, left), range, left && h('span', {}, right)), note && h('p', { class: 'note', style: 'grid-column:1/-1' }, note));
}

function pad([title, x, y]) {
  const X = SLIDERS[x], Y = SLIDERS[y], dot = h('i'), low = s => s.single ? 0 : -1, clamp = (v, s) => Math.round(Math.min(1, Math.max(low(s), v)) * 100) / 100;
  // A single shape has no opposite, so its pad runs from none at the top to full at the bottom.
  const place = () => { const f = state.face.features, p = (v, s) => (Math.min(1, Math.max(low(s), v)) - low(s)) / (1 - low(s)) * 100; dot.style.left = p(f[x], X) + '%'; dot.style.top = p(f[y], Y) + '%'; };
  const move = (vx, vy, done) => { edit(f => { f.features[x] = clamp(vx, X); f.features[y] = clamp(vy, Y); }, done); place(); };
  const at = e => { const r = area.getBoundingClientRect(), v = (t, s) => low(s) + t * (1 - low(s)); return [v((e.clientX - r.left) / r.width, X), v((e.clientY - r.top) / r.height, Y)]; };
  const area = h('div', { class: 'pad-area', tabIndex: 0, role: 'group', 'aria-label': `${title}. Arrow keys: left ${X.neg}, right ${X.pos}, up ${Y.neg || 'less'}, down ${Y.pos}.`,
    onpointerdown: e => { area.setPointerCapture(e.pointerId); move(...at(e), false); },
    onpointermove: e => { if (area.hasPointerCapture(e.pointerId)) move(...at(e), false); },
    onpointerup: commit, ondblclick: () => move(0, 0, true),
    onkeydown: e => { const d = { ArrowLeft: [-1, 0], ArrowRight: [1, 0], ArrowUp: [0, -1], ArrowDown: [0, 1] }[e.key]; if (d) { e.preventDefault(); move(state.face.features[x] + d[0] * .05, state.face.features[y] + d[1] * .05, true); } } }, dot);
  place();
  return h('div', { class: 'pad' }, h('h3', {}, title), h('span', {}, Y.neg || 'None'), area, h('div', { class: 'pad-ends' }, h('span', {}, X.neg), h('span', {}, Y.pos), h('span', {}, X.pos)));
}

function chips(label, palette, value, set, allowed) {
  const ids = allowed ?? palettes[palette].map((_, i) => i), box = h('div', { class: 'chips', role: 'group', 'aria-label': label });
  box.append(...ids.map(i => h('button', { type: 'button', class: 'chip', title: `Colour ${i}`, 'aria-label': `Colour ${i}`, 'aria-pressed': String(i === value), style: `background:${palettes[palette][i]}`,
    onclick: e => { edit(f => set(f, i)); box.querySelector('[aria-pressed=true]')?.setAttribute('aria-pressed', 'false'); e.currentTarget.setAttribute('aria-pressed', 'true'); } })));
  return h('div', { class: 'field' }, h('span', {}, label), box);
}

function overlay(k) {
  const info = OVERLAYS[k], items = manifest.overlays[k].items, full = state.mode === 'full', body = h('div', { class: 'group' });
  const select = h('select', { 'aria-label': info.name, onchange: () => choose(+select.value) }, h('option', { value: NONE }, 'None'), items.map((item, i) => full || !item.added || i === state.face.overlays[k].index ? h('option', { value: i }, full ? `${i}  ${item.title}` : item.title) : null));
  if (state.face.overlays[k].index !== NONE && !items[state.face.overlays[k].index]) select.append(h('option', { value: state.face.overlays[k].index }, `${state.face.overlays[k].index}  ${makeup.on && makeup.lists ? 'Not in your game’s list' : 'Not in Rockstar’s list'}`));
  const choose = i => { edit(f => { const o = f.overlays[k]; if (i !== NONE && o.opacity === 0) o.opacity = 1; o.index = i; }); draw(); };
  const turn = d => { const list = [...select.options].map(o => +o.value), at = list.indexOf(state.face.overlays[k].index); choose(list[(at + d + list.length) % list.length]); };
  const draw = () => {
    const o = state.face.overlays[k]; select.value = String(o.index); body.replaceChildren();
    if (o.index === NONE) return;
    body.append(slider({ label: 'Opacity', value: o.opacity, set: (f, v) => { f.overlays[k].opacity = v; } }));
    if (!info.tint || (k === 4 && !full)) return;
    const allowed = full ? null : { 5: manifest.gtaOnline.blush, 8: manifest.gtaOnline.lipstick }[k] ?? manifest.gtaOnline.hair;
    body.append(chips('Colour', info.tint, o.colour, (f, v) => { f.overlays[k].colour = v; if (!full) f.overlays[k].colour2 = v; }, allowed));
    if (full) body.append(chips('Second colour, for lighter parts of the texture', info.tint, o.colour2, (f, v) => { f.overlays[k].colour2 = v; }));
    if (k === 4) body.append(h('p', { class: 'note' }, 'Menyoo saves a colour for makeup too, so you can set it here. The preview only uses it for styles that are made to be coloured, and shows the rest in their own colours.'));
  };
  draw();
  return h('section', { class: 'group' }, h('h3', {}, info.name), h('div', { class: 'stepper' },
    h('button', { type: 'button', 'aria-label': `Previous ${info.name}`, onclick: () => turn(-1) }, '‹'), select, h('button', { type: 'button', 'aria-label': `Next ${info.name}`, onclick: () => turn(1) }, '›')), body);
}

// ---------- panels ----------

const parentName = id => manifest.parents[id]?.name ?? `Head ${id}`;
function shot(id) {
  const key = mesh.heads.key(id, state.face.male), c = h('canvas', { class: 'shot', width: 96, height: 96 }); c.dataset.head = key;
  if (thumbs.has(key)) c.getContext('2d').drawImage(thumbs.get(key), 0, 0);
  return c;
}

function parentsPanel() {
  const full = state.mode === 'full', { face } = state;
  if (!full && (state.slot[1] > 1 || state.slot[0] !== 'shape')) state.slot = ['shape', 0];
  const [kind, slot] = state.slot, titles = ['Father', 'Mother', 'Third'];
  const slots = which => h('div', { class: full ? 'slots' : 'slots two' }, titles.slice(0, full ? 3 : 2).map((title, i) => h('button', { type: 'button', class: 'slot', 'aria-pressed': String(kind === which && slot === i),
    onclick: () => { state.slot = [which, i]; drawPanel(); } }, shot(face[which][i]), h('span', {}, h('small', {}, title), h('span', {}, parentName(face[which][i]))))));
  const pick = id => { edit(f => { f[kind][slot] = id; if (!full || state.linked) f.shape[slot] = f.skin[slot] = id; }); drawPanel(); };
  const cell = ({ id, name }) => h('button', { type: 'button', class: 'face', title: full ? `${name}, ID ${id}` : name, 'aria-pressed': String(face[kind][slot] === id), onclick: () => pick(id) }, shot(id), id < HEADS ? name : String(id));
  const grid = male => h('div', { class: 'faces' }, manifest.parents.filter(p => male == null || p.male === male).map(cell));
  // GTA Online has no add-on heads, so its mode doesn't list them.
  const added = full ? mesh.heads.added(face.male, state.linked ? undefined : [kind === 'shape' ? 'shapes' : 'skins']) : [];

  const mix = (label, key, left, right) => slider({ label, value: face[key], set: (f, v) => { f[key] = v; }, left, right });
  return [
    h('section', { class: 'group' }, h('h3', {}, full && !state.linked ? 'Face shape' : 'Parents'), slots('shape'),
      full && !state.linked && [h('h3', {}, 'Skin'), slots('skin')],
      full && h('label', { class: 'check' }, h('input', { type: 'checkbox', checked: state.linked, onchange: e => { state.linked = e.target.checked; if (state.linked) edit(f => { f.skin = [...f.shape]; }); state.slot = ['shape', slot]; drawPanel(); } }), 'Use the same parents for skin')),
    h('section', { class: 'group' }, mix('Resemblance', 'shapeMix', 'Father', 'Mother'), mix('Skin tone', 'skinMix', 'Father', 'Mother'),
      full && mix('Third parent', 'thirdMix', 'None', 'Only')),
    h('section', { class: 'group' }, h('header', {}, h('h3', {}, `Choose ${titles[slot].toLowerCase()}${slot === 2 ? ' parent' : ''}${full && !state.linked ? (kind === 'skin' ? ' for skin' : ' for shape') : ''}`),
      full && h('label', { class: 'check' }, 'Head ID', h('input', { type: 'number', min: 0, max: 255, value: face[kind][slot], style: 'width:64px', onchange: e => pick(Math.min(255, Math.max(0, Math.round(+e.target.value) || 0))) }))),
      slot === 2 && face.thirdMix === 0 && h('p', { class: 'note' }, 'Raise “Third parent” above zero to see this one.'), full ? grid() : grid(slot === 0)),
    added.map(([pack, ids]) => h('section', { class: 'group' }, h('h3', {}, `Add-on heads from ${pack.name}`), h('div', { class: 'faces' }, ids.map(id => cell({ id, name: parentName(id) }))))),
  ];
}

function featuresPanel() {
  const { face } = state, one = i => { const s = SLIDERS[i]; return slider({ label: s.name, value: face.features[i], set: (f, v) => { f.features[i] = v; }, min: -1, left: s.neg || ' ', right: s.pos, note: s.note }); };
  const clear = list => h('button', { type: 'button', onclick: () => { edit(f => list.forEach(i => { f.features[i] = 0; })); drawPanel(); } }, 'Reset');
  const shuffle = list => h('button', { type: 'button', onclick: () => { edit(f => randomiseSliders(f, list, random.strength)); drawPanel(); } }, 'Shuffle');
  if (state.mode === 'online') return [h('section', { class: 'group' }, h('header', {}, h('h3', {}, 'Features'), h('span', { class: 'row' }, shuffle(SLIDERS.keys().filter(i => i < 19).toArray()), clear([...SLIDERS.keys()]))),
    h('div', { class: 'pads' }, PADS.filter(p => p[2] != null).map(pad)), PADS.filter(p => p[2] == null).map(p => one(p[1])))];
  const groups = [...new Set(SLIDERS.map(s => s.group))];
  return [...groups.map(g => { const list = SLIDERS.map((s, i) => i).filter(i => SLIDERS[i].group === g); return h('section', { class: 'group' }, h('header', {}, h('h3', {}, g), h('span', { class: 'row' }, shuffle(list), clear(list))), list.map(one)); })];
}

/** Rockstar's names, for the styles whose name in the game's text table is known to match. The rest go by number. */
const hairTitle = (id, male) => (id < 16 ? manifest.hair?.[male ? 'male' : 'female'][id] : null) ?? `Hair ${id}`;

function hairPicker() {
  const { face } = state, { male } = face, { view } = mesh.hair, id = face.style ?? 0, found = mesh.hair.find(id, male), online = state.mode === 'online';
  const choose = (style, texture = 0) => { edit(f => { f.style = style; f.styleTexture = texture; }); drawPanel(); };
  const head = h('header', {}, h('h3', {}, 'Hairstyle'), !online && h('label', { class: 'check' }, 'Hair ID', h('input', { type: 'number', min: 0, max: 65535, value: id, style: 'width:72px', onchange: e => { state.hairPack = null; choose(Math.min(65535, Math.max(0, Math.round(+e.target.value) || 0))); } })));
  if (!view.ready) return h('section', { class: 'group' }, head, view.error ? h('p', { class: 'error' }, view.error) : h('p', { class: 'note' }, view.busy ? 'Reading your hair packs…' : 'The hair list isn’t ready yet.'));
  const groups = mesh.hair.groups(male).filter(([pack]) => !online || pack === ''), size = sets => sets.reduce((n, s) => n + s.styles.filter(Boolean).length, 0);
  const home = found && (found.set.stock ? '' : found.set.pack), shown = state.hairPack ?? home ?? '', sets = groups.find(([pack]) => pack === shown)?.[1] ?? groups[0]?.[1] ?? [];
  const styles = sets.flatMap(s => s.styles.map((n, i) => n ? s.start + i : -1)).filter(i => i >= 0);
  const grid = h('div', { class: 'faces hairs', tabIndex: -1 }, styles.map(i => h('button', { type: 'button', class: 'face', title: online ? hairTitle(i, male) : `${hairTitle(i, male)}, ID ${i}`, 'aria-label': hairTitle(i, male), 'aria-pressed': String(i === id), onclick: () => choose(i) }, hairShot(i, male), i < 16 && manifest.hair ? h('span', { class: 'clip' }, hairTitle(i, male)) : String(i))));
  const turn = d => choose(id, (Math.max(0, face.styleTexture) + d + found.textures) % found.textures);
  return h('section', { class: 'group' }, head,
    !online && groups.length > 1 && h('label', { class: 'field' }, h('span', {}, 'Styles from'), h('select', { 'aria-label': 'Styles from', onchange: e => { state.hairPack = e.target.value; scrolls.hair = 0; drawPanel(); } }, groups.map(([pack, list]) => h('option', { value: pack, selected: pack === shown }, `${pack || 'The game'} (${size(list)})`)))),
    grid,
    found?.textures > 1 && !online && h('div', { class: 'field' }, h('span', {}, 'Texture'), h('div', { class: 'stepper' }, h('button', { type: 'button', 'aria-label': 'Previous texture', onclick: () => turn(-1) }, '‹'), h('span', { class: 'middle' }, `${Math.max(0, face.styleTexture) + 1} of ${found.textures}`), h('button', { type: 'button', 'aria-label': 'Next texture', onclick: () => turn(1) }, '›'))),
    view.unreadable.length > 0 && h('p', { class: 'note warn' }, `Couldn’t open ${listed(view.unreadable)}, so hair numbers after ${view.unreadable.length > 1 ? 'those packs' : 'that pack'} may be off.`));
}

/** Tattoos on the head: what this face wears, then the ones to pick from. Hair fades and baby hairs are tattoos too. */
function tattooPicker() {
  if (!mesh.hair.view.ready) return null;
  const { face } = state, online = state.mode === 'online', { head, body, missing } = mesh.tattoos.sort(face), worn = new Set(head.map(t => t.id)), count = n => `${n} ${n === 1 ? 'tattoo' : 'tattoos'}`;
  const groups = mesh.tattoos.groups(face.male, ink.fades, { both: ink.both && !online, stock: online }), all = groups.flatMap(([, list]) => list), shown = groups.find(([pack]) => pack === ink.pack)?.[1] ?? all;
  const from = t => t.stock ? 'from the game' : `from ${t.pack}`, others = face.male ? 'women’s' : 'men’s';
  const toggle = t => {
    // The list above the grid gets longer or shorter. Scroll by as much, so the grid stays under the mouse.
    const top = () => document.querySelector('.inks').getBoundingClientRect().top, before = top(), on = !worn.has(t.id);
    edit(f => (on ? wear : takeOff)(f, t)); drawPanel(); $('panel').scrollTop += top() - before;
    // Turn the head when the new one would be out of sight.
    const { yaw } = aim(mesh, t); if (on && !t.fade && Math.cos(yaw - renderer.camera.yaw) < .4) { renderer.camera.yaw = yaw; renderer.draw(); cameraBar(null); }
  };
  const browse = change => { Object.assign(ink, change); scrolls.ink = 0; drawPanel(); };
  const kind = (fades, label) => h('button', { type: 'button', 'aria-pressed': String(ink.fades === fades), onclick: () => browse({ fades, pack: null }) }, label);
  return h('section', { class: 'group' }, h('header', {}, h('h3', {}, 'Hair fades and head tattoos'), h('div', { class: 'segmented' }, kind(true, 'Hair fades'), kind(false, 'Tattoos'))),
    head.length > 0 && h('ul', { class: 'worn' }, head.map(t => h('li', {}, tattooShot(t), h('span', {}, t.title, h('small', {}, from(t))), h('button', { type: 'button', 'aria-label': `Remove ${t.title}`, onclick: () => toggle(t) }, 'Remove')))),
    body.length > 0 && h('p', { class: 'note' }, `This outfit ${head.length ? 'also ' : ''}has ${count(body.length)} on the body. The preview doesn’t show ${body.length > 1 ? 'them' : 'it'}, and saving keeps ${body.length > 1 ? 'them' : 'it'}.`),
    missing.length > 0 && h('p', { class: 'note warn' }, `No pack your game loads has ${listed(missing.map(t => t.name || `tattoo ${t.id}`))}, so ${missing.length > 1 ? 'they show' : 'it shows'} nothing. Saving keeps ${missing.length > 1 ? 'them' : 'it'}.`),
    !online && groups.length > 1 && h('label', { class: 'field' }, h('span', {}, 'From'), h('select', { 'aria-label': 'Tattoos from', onchange: e => browse({ pack: e.target.value === '*' ? null : e.target.value }) },
      h('option', { value: '*' }, `All packs (${all.length})`), groups.map(([pack, list]) => h('option', { value: pack, selected: pack === ink.pack }, `${pack || 'The game'} (${list.length})`)))),
    h('div', { class: 'faces hairs inks', tabIndex: -1, 'aria-label': ink.fades ? 'Hair fades' : 'Head tattoos', role: 'group' }, shown.map(t => h('button', { type: 'button', class: 'face', title: `${t.title}, ${from(t)}`, 'aria-pressed': String(worn.has(t.id)), onclick: () => toggle(t) }, tattooShot(t), h('span', { class: 'clip' }, t.title)))),
    !online && h('label', { class: 'check' }, h('input', { type: 'checkbox', checked: ink.both, onchange: e => browse({ both: e.target.checked }) }), `Also show the ${others}`),
    h('p', { class: 'note' }, 'You can wear several. Pick one again to take it off.'));
}

function hairPanel() {
  const { face } = state, full = state.mode === 'full', allowed = full ? null : manifest.gtaOnline.hair;
  const eyes = h('div', { class: 'eyes', role: 'group', 'aria-label': 'Eye colour' }, manifest.eyes.map((name, i) => {
    const c = h('canvas', { width: 44, height: 44 }); c.getContext('2d').drawImage(eyeAtlas, i % 8 * 64 + 10, (i >> 3) * 64 + 10, 44, 44, 0, 0, 44, 44);
    return h('button', { type: 'button', class: 'eye', title: `${name}, ID ${i}`, 'aria-label': name, 'aria-pressed': String(i === face.eye), onclick: () => { edit(f => { f.eye = i; }); drawPanel(); } }, c);
  }));
  return [hairPicker(),
    h('section', { class: 'group' }, h('h3', {}, 'Hair colour'), chips('Main colour', 'hair', face.hair, (f, v) => { f.hair = v; }, allowed), chips('Highlights', 'hair', face.hairStreaks, (f, v) => { f.hairStreaks = v; }, allowed),
      full && h('p', { class: 'note' }, 'Some add-on styles are painted in their own colours, so these don’t change them.')),
    tattooPicker(), overlay(2), overlay(1),
    h('section', { class: 'group' }, h('header', {}, h('h3', {}, 'Eye colour'), h('span', { class: 'note' }, manifest.eyes[face.eye] ?? `ID ${face.eye}`)), eyes),
  ];
}

function skinPanel() {
  const body = state.mode === 'full' ? [10, 11, 12] : [10];
  return [...[3, 0, 6, 7, 9].map(overlay), h('p', { class: 'note divider' }, 'The options below are on the body, so the preview can’t show them.'), ...body.map(overlay)];
}

function randomPanel() {
  const full = state.mode === 'full', set = (k, v) => { random[k] = v; };
  const part = (id, label) => h('label', { class: 'check' }, h('input', { type: 'checkbox', checked: random.parts.includes(id), onchange: e => set('parts', e.target.checked ? [...random.parts, id] : random.parts.filter(p => p !== id)) }), label);
  const select = (label, key, options) => h('label', { class: 'field' }, h('span', {}, label), h('select', { onchange: e => set(key, e.target.value) }, options.map(([v, t]) => h('option', { value: v, selected: random[key] === v }, t))));
  const strength = h('input', { type: 'range', min: 0.1, max: 1, step: 0.05, value: random.strength, style: `--a:0%;--b:${(random.strength - .1) / .9 * 100}%`, oninput: e => { set('strength', +e.target.value); e.target.style.setProperty('--b', `${(random.strength - .1) / .9 * 100}%`); } });
  return [h('section', { class: 'group' }, h('h3', {}, 'Random face'), h('div', { class: 'checks' }, part('shape', 'Face shape'), part('skin', 'Skin'), part('features', 'Features')),
    full && select('Parents', 'gender', [['any', 'Fathers and mothers'], ['male', 'Fathers only'], ['female', 'Mothers only']]),
    select('Rockstar’s parent group', 'group', [['any', 'Any'], ...Object.entries(GROUPS)]),
    full && h('label', { class: 'check' }, h('input', { type: 'checkbox', checked: random.ancestor, onchange: e => set('ancestor', e.target.checked) }), 'Mix in a third parent'),
    h('label', { class: 'field' }, h('span', {}, 'How strong the features get'), strength),
    h('button', { type: 'button', class: 'primary', disabled: false, onclick: () => {
      if (!random.parts.length) { toast('Tick at least one thing to randomise.'); return; }
      edit(f => {
        if (full) { randomise(f, manifest, random); if (state.linked && random.parts.includes('shape') && random.parts.includes('skin')) f.skin = [...f.shape]; return; }
        // GTA Online: one father, one mother, the same pair for shape and skin.
        const pool = m => { const all = manifest.parents.filter(p => p.male === m), some = all.filter(p => random.group === 'any' || p.group === random.group); return some[Math.floor(Math.random() * some.length)].id; };
        if (random.parts.includes('shape') || random.parts.includes('skin')) { f.shape = [pool(true), pool(false), f.shape[2]]; f.skin = [...f.shape]; f.thirdMix = 0; }
        if (random.parts.includes('shape')) f.shapeMix = Math.round(Math.random() * 100) / 100;
        if (random.parts.includes('skin')) f.skinMix = Math.round(Math.random() * 100) / 100;
        if (random.parts.includes('features')) randomiseSliders(f, SLIDERS.map((_, i) => i).slice(0, 19), random.strength);
      });
    } }, 'Make a random face'), h('p', { class: 'note' }, 'Undo brings the last one back.'))];
}

// ---------- masks ----------

const maskOn = (face = state.face) => state.masks[face.male ? 'm' : 'f'];

/** The face and the mask to draw. Under some masks GTA Online puts a standard head with the face's own skin, and no sliders. */
function masked(face) {
  const mask = maskOn(face); if (!mask) return [face, null];
  const swap = state.mode === 'online' && mesh.masks.swapsHead(...mask, face.male);
  return [swap ? { ...face, shape: [STANDARD[face.male ? 'male' : 'female'], 0, 0], shapeMix: 0, thirdMix: 0, features: face.features.map(() => 0) } : face, mesh.masks.url(...mask, face.male)];
}

function wearMask(id, texture = 0) {
  state.masks[state.face.male ? 'm' : 'f'] = id > 0 ? [id, texture] : null;
  show(); drawFit(); drawPanel();
}

const PLURAL = ['cheeks', 'eyes', 'lips', 'ears', 'sides of the head'];
/** Says on the preview whether the face fits. */
function drawFit() {
  const mask = maskOn(), box = $('fit'), found = mask && mesh.masks.find(mask[0], state.face.male); box.hidden = $('hide-mask').hidden = !mask;
  if (!mask) return;
  const worst = renderer.fit ? stickingOut(mesh, renderer.shape, renderer.fit) : null, swap = state.mode === 'online' && mesh.masks.swapsHead(...mask, state.face.male);
  const far = mm => mm < 1 ? 'under 1 mm' : `${Math.round(mm)} mm`, [first, ...rest] = worst ?? [], more = rest.length - 3;
  $('fit-title').textContent = `Mask ${mask[0]}`; box.classList.toggle('bad', !!first);
  $('fit-text').textContent = !mesh.masks.view.ready ? 'Reading your mask packs…' : !found ? 'Your game has no mask with this number.' : !found.textures ? 'This number is an empty slot.' : !worst ? 'Loading…'
    : swap ? 'GTA Online puts a standard head under this mask, so your face can’t stick out.'
    : !first ? 'The face fits.' : `The ${first.part} ${PLURAL.includes(first.part) ? 'stick' : 'sticks'} out ${far(first.mm)}${rest.length ? `, ${listed([...rest.slice(0, more > 1 ? 3 : 4).map(r => `${r.part} ${far(r.mm)}`), ...more > 1 ? [`${more} other places a little less`] : []])}` : ''}.`;
}

function maskShot(id, male) {
  const key = mesh.masks.url(id, 0, male, 512);
  return lazyShot(key, 'This mask couldn’t be read.', async maker => {
    try { maker.mask = await maker.loadGarment(key); return await maker.picture(bare(male), 96, { yaw: -.5, pitch: .06, zoom: 1.12, lift: 0 }); }
    finally { maker.mask = null; maker.dropGarment(key); }
  });
}

function maskPanel() {
  const { face } = state, { male } = face, { view } = mesh.masks, online = state.mode === 'online', [id, texture] = maskOn() ?? [0, 0], found = id ? mesh.masks.find(id, male) : null;
  const head = h('header', {}, h('h3', {}, 'Try on a mask'), h('label', { class: 'check' }, 'Mask ID', h('input', { type: 'number', min: 0, max: 65535, value: id, style: 'width:72px', onchange: e => { state.maskPack = null; wearMask(Math.min(65535, Math.max(0, Math.round(+e.target.value) || 0))); } })));
  const intro = h('p', { class: 'note' }, 'See whether this face fits. What sticks out turns red, and stays red while you move the sliders. Masks are only for the preview: saving doesn’t change the outfit’s own.');
  if (!view.ready) return h('section', { class: 'group' }, head, intro, view.error ? h('p', { class: 'error' }, view.error) : h('p', { class: 'note' }, view.busy ? 'Reading your mask packs…' : 'The mask list isn’t ready yet.'));
  const groups = mesh.masks.groups(male).filter(([pack]) => !online || pack === ''), size = sets => sets.reduce((n, s) => n + s.styles.filter(Boolean).length, 0);
  const home = found && (found.set.stock ? '' : found.set.pack), shown = state.maskPack ?? home ?? '', sets = groups.find(([pack]) => pack === shown)?.[1] ?? groups[0]?.[1] ?? [];
  const styles = sets.flatMap(s => s.styles.map((n, i) => n ? s.start + i : -1)).filter(i => i > 0), own = face.mask > 0 && face.mask !== id;
  const turn = d => wearMask(id, (Math.max(0, texture) + d + found.textures) % found.textures);
  return h('section', { class: 'group' }, head, intro,
    (id > 0 || own) && h('div', { class: 'row' }, id > 0 && h('button', { type: 'button', onclick: () => wearMask(0) }, 'Take it off'), own && h('button', { type: 'button', onclick: () => { state.maskPack = null; wearMask(face.mask, Math.max(0, face.maskTexture)); } }, `Try this outfit’s own mask (${face.mask})`)),
    groups.length > 1 && h('label', { class: 'field' }, h('span', {}, 'Masks from'), h('select', { 'aria-label': 'Masks from', onchange: e => { state.maskPack = e.target.value; scrolls.mask = 0; drawPanel(); } }, groups.map(([pack, list]) => h('option', { value: pack, selected: pack === shown }, `${pack || 'The game'} (${size(list)})`)))),
    h('div', { class: 'faces hairs masks', tabIndex: -1, role: 'group', 'aria-label': 'Masks' }, styles.map(i => h('button', { type: 'button', class: 'face', title: `Mask ${i}`, 'aria-label': `Mask ${i}`, 'aria-pressed': String(i === id), onclick: () => wearMask(i === id ? 0 : i) }, maskShot(i, male), String(i)))),
    found?.textures > 1 && h('div', { class: 'field' }, h('span', {}, 'Texture'), h('div', { class: 'stepper' }, h('button', { type: 'button', 'aria-label': 'Previous texture', onclick: () => turn(-1) }, '‹'), h('span', { class: 'middle' }, `${Math.max(0, texture) + 1} of ${found.textures}`), h('button', { type: 'button', 'aria-label': 'Next texture', onclick: () => turn(1) }, '›'))),
    !online && found?.textures > 0 && mesh.masks.swapsHead(id, texture, male) && h('p', { class: 'note' }, 'GTA Online puts a standard head under this mask, so there nothing sticks out. Menyoo doesn’t do that, so what you see here counts.'),
    view.unreadable.length > 0 && h('p', { class: 'note warn' }, `Couldn’t open ${listed(view.unreadable)}, so mask numbers after ${view.unreadable.length > 1 ? 'those packs' : 'that pack'} may be off.`));
}

const PANELS = [parentsPanel, featuresPanel, skinPanel, () => [4, 5, 8].map(overlay), hairPanel, randomPanel, () => [maskPanel()]];
let drawnTab = -1;
function drawPanel() {
  const top = drawnTab === state.tab ? $('panel').scrollTop : 0, focused = document.activeElement?.closest('#panel') ? document.activeElement.getAttribute('aria-label') ?? document.activeElement.title : null;
  $('panel').replaceChildren(...PANELS[state.tab]().flat(9).filter(Boolean));
  $('panel').scrollTop = top; drawnTab = state.tab; watchGrids();
  if (focused) [...$('panel').querySelectorAll('button, input, select')].find(e => (e.getAttribute('aria-label') ?? e.title) === focused)?.focus({ preventScroll: true });
  $('tabs').replaceChildren(...TABS.map((t, i) => h('button', { type: 'button', role: 'tab', 'aria-selected': String(i === state.tab), onclick: () => { state.tab = i; drawPanel(); } }, t)));
}

function setMode(mode) {
  state.mode = mode;
  segmented('mode', [['online', 'GTA Online'], ['full', 'Full']], mode, setMode);
  refreshBar(); show(); drawPanel();
}

// ---------- files ----------

function ask(title, text, ok, value) {
  $('ask-title').textContent = title; $('ask-text').textContent = text; $('ask-ok').textContent = ok; $('ask-input').hidden = value == null; $('ask-input').value = value ?? '';
  $('ask').returnValue = ''; $('ask').showModal(); if (value != null) $('ask-input').select();
  return new Promise(done => $('ask').addEventListener('close', () => done($('ask').returnValue === 'ok' ? (value == null ? true : $('ask-input').value) : null), { once: true }));
}
const mayDiscard = async () => state.last === state.saved || await ask('Discard this face?', 'It has changes you haven’t saved.', 'Discard');

let outfits = [];
const openList = attempt(async () => {
  if (!await mayDiscard()) return;
  $('outfits').showModal(); $('outfit-search').value = ''; $('outfit-browse').hidden = !status.desktop;
  $('outfit-list').replaceChildren(h('li', { class: 'note' }, 'Reading outfits…'));
  outfits = await api('outfits'); listOutfits();
});
function listOutfits() {
  const words = $('outfit-search').value.toLowerCase().split(/\s+/).filter(Boolean), found = outfits.filter(o => words.every(w => o.path.toLowerCase().includes(w)));
  $('outfit-list').replaceChildren(...found.map(o => h('li', {}, h('button', { type: 'button', onclick: attempt(async () => { opened(await api('outfit/open', { path: o.path })); }) }, o.name,
    h('small', {}, [o.folder, o.male ? 'Male' : 'Female', o.addon ? 'add-on head' : ''].filter(Boolean).join(', '))))));
  if (!found.length) $('outfit-list').append(h('li', { class: 'note' }, outfits.length ? 'No outfit matches that search.' : 'No outfits with an MP face were found in menyooStuff\\Outfit.'));
}
function opened(o) { if (o.cancelled) return; $('outfits').close(); load(o.face, { path: o.path, name: o.name }); }

function stored(file, text) { state.file = file; state.saved = state.last; state.original = copy(state.face); refreshBar(); toast(text); }
/** The face to save. Untouched tattoos are left out, so the file keeps the list it has. */
const outgoing = () => ({ ...state.face, tattoos: JSON.stringify(state.face.tattoos) === JSON.stringify(state.original.tattoos) ? null : state.face.tattoos });
const save = attempt(async () => {
  if (!state.file) return saveNew();
  const file = await api('outfit/save', { path: state.file.path, face: outgoing() });
  stored(file, `Saved the face into ${file.name}. The first version is kept as ${file.name}.xml.bak.`);
});
const saveNew = attempt(async () => {
  let name = state.file ? `${state.file.name} copy` : 'New face';
  if (!status.desktop) { name = await ask('Save as a new outfit', state.file ? `It keeps the clothes from ${state.file.name}.` : 'It goes into Menyoo’s outfit folder. It holds the face only, no clothes.', 'Save', name); if (name == null) return; }
  const file = await api('outfit/new', { name, face: outgoing(), from: state.file?.path });
  if (!file.cancelled) stored(file, `Saved ${file.name}. Load it in Menyoo’s outfit menu.`);
});

// ---------- preview ----------

const VIEWS = { front: 0, angle: -0.65, side: -Math.PI / 2 };
function setView(name) {
  Object.assign(renderer.camera, { yaw: VIEWS[name], pitch: 0, zoom: 1 }); renderer.draw(); cameraBar(name);
}
const cameraBar = now => segmented('camera', [['front', 'Front'], ['angle', 'Angle'], ['side', 'Side']], now, setView);
function setupStage() {
  const view = $('view'); let drag = null;
  const turn = (dx, dy) => { const c = renderer.camera; c.yaw -= dx; c.pitch = Math.min(1.2, Math.max(-1.2, c.pitch + dy)); cameraBar(null); renderer.draw(); };
  const zoom = k => { renderer.camera.zoom = Math.min(4, Math.max(.7, renderer.camera.zoom * k)); renderer.draw(); };
  view.addEventListener('contextmenu', e => e.preventDefault());
  view.addEventListener('pointerdown', e => { view.setPointerCapture(e.pointerId); drag = { x: e.clientX, y: e.clientY, light: e.button === 2 }; });
  view.addEventListener('pointermove', e => {
    if (!drag) return;
    const dx = (e.clientX - drag.x) * .008, dy = (e.clientY - drag.y) * .008; drag.x = e.clientX; drag.y = e.clientY;
    if (drag.light) { renderer.light.yaw += dx; renderer.light.pitch = Math.min(1.4, Math.max(-.6, renderer.light.pitch - dy)); renderer.draw(); } else turn(dx, dy);
  });
  for (const end of ['pointerup', 'pointercancel']) view.addEventListener(end, () => { drag = null; });
  view.addEventListener('wheel', e => { e.preventDefault(); zoom(Math.exp(-e.deltaY * .0012)); }, { passive: false });
  view.addEventListener('dblclick', () => { renderer.light = { yaw: -0.6, pitch: 0.55 }; setView('front'); });
  view.addEventListener('keydown', e => {
    const d = { ArrowLeft: [-.1, 0], ArrowRight: [.1, 0], ArrowUp: [0, -.1], ArrowDown: [0, .1] }[e.key];
    if (d) turn(...d); else if (e.key === '+' || e.key === '=') zoom(1.1); else if (e.key === '-') zoom(.9); else return;
    e.preventDefault();
  });
  const compare = $('compare'), hold = on => { show(on ? state.original : state.face); };
  compare.addEventListener('pointerdown', () => hold(true)); for (const end of ['pointerup', 'pointerleave', 'blur']) compare.addEventListener(end, () => hold(false));
  compare.addEventListener('keydown', e => { if (e.key === ' ' && !e.repeat) hold(true); }); compare.addEventListener('keyup', () => hold(false));
  $('hide-hair').onclick = e => { renderer.bald = !renderer.bald; e.currentTarget.setAttribute('aria-pressed', String(renderer.bald)); renderer.draw(); };
  $('hide-mask').onclick = e => { renderer.barefaced = !renderer.barefaced; e.currentTarget.setAttribute('aria-pressed', String(renderer.barefaced)); renderer.draw(); };
  $('fit-mark').onchange = e => { renderer.unmarked = !e.target.checked; renderer.draw(); };
  renderer.onFit = drawFit;
  cameraBar('front');
}

let thumbRun = 0;
/** Pictures of the parents this character can use, drawn from the game's files a few at a time so the page stays responsive. */
async function drawThumbs() {
  const run = ++thumbRun, { male } = state.face, { heads } = mesh, ids = [...Array(HEADS).keys(), ...heads.added(male).flatMap(([, list]) => list)].filter(id => !thumbs.has(heads.key(id, male)));
  if (!ids.length) return;
  const maker = new Renderer(document.createElement('canvas'), manifest, mesh, 512), blank = newFace(male);
  blank.overlays.forEach(o => { o.index = NONE; });
  try {
    for (const [n, id] of ids.entries()) {
      const key = heads.key(id, male), picture = await maker.picture({ ...blank, shape: [id, id, id], skin: [id, id, id] }, 96).catch(() => null);
      if (run !== thumbRun) return;   // another character or other packs: that run draws what is needed now
      if (!picture) continue;
      thumbs.set(key, picture);
      document.querySelectorAll('canvas.shot').forEach(c => { if (c.dataset.head === key) c.getContext('2d').drawImage(picture, 0, 0); });
      if (n % 4 === 3) await new Promise(r => setTimeout(r));
    }
  } finally { release(maker); }
}

// ---------- hairstyle and tattoo pictures ----------

const shots = new Map(), shotQueue = new Set(), scrolls = { hair: 0, mask: 0, ink: 0 }; let shotMaker, shotBusy = false, listFor;

/** A picture that is drawn once it comes into view: some packs have 250 styles, and a few of those are huge. `make` draws it. */
function lazyShot(key, failed, make) {
  const c = h('canvas', { class: 'shot', width: 96, height: 96 }); c.dataset.shot = key; c.make = make; c.failed = failed;
  if (shots.has(key)) c.getContext('2d').drawImage(shots.get(key), 0, 0);
  return c;
}
const bare = male => { const face = newFace(male); face.overlays.forEach(o => { o.index = NONE; }); return face; };

function hairShot(id, male) {
  const key = mesh.hair.url(id, 0, male, 512);
  return lazyShot(key, 'This style couldn’t be read.', async maker => {
    try { maker.hair = await maker.loadGarment(key); maker.tint = [4, 4]; return await maker.picture(bare(male), 96, { yaw: -.5, pitch: .06, zoom: 1.12, lift: 0 }); }
    finally { maker.hair = null; maker.dropGarment(key); }
  });
}
function tattooShot(t) {
  const { male } = state.face;
  return lazyShot(`${t.file} ${male}`, 'This tattoo couldn’t be read.', async maker => {
    const face = bare(male); wear(face, t);
    try { return await maker.picture(face, 96, aim(mesh, t)); } finally { maker.forget(t.file); }
  });
}

const shotSeen = new IntersectionObserver(entries => {
  for (const { target, isIntersecting } of entries) if (isIntersecting) shotQueue.add(target); else shotQueue.delete(target);
  drawShots();
}, { rootMargin: '120px' });

function watchGrids() {
  shotSeen.disconnect(); shotQueue.clear();
  $('panel').querySelectorAll('canvas[data-shot]').forEach(c => { if (!shots.has(c.dataset.shot)) shotSeen.observe(c); });
  const inks = document.querySelector('.inks'), hairs = document.querySelector('.hairs:not(.inks)'), mask = hairs?.classList.contains('masks');
  for (const [name, grid] of [[mask ? 'mask' : 'hair', hairs], ['ink', inks]]) if (grid) { grid.scrollTop = scrolls[name]; grid.onscroll = () => { scrolls[name] = grid.scrollTop; }; }
  if (!hairs) return;
  // Stay where the list was, unless another style, face or pack was picked and the style isn't in view.
  const chosen = hairs.querySelector('[aria-pressed=true]'), { face } = state, now = [mask, state.file?.path, face.male, mask ? maskOn()?.[0] : face.style ?? 0, mask ? state.maskPack : state.hairPack].join();
  if (listFor === now) return;
  listFor = now; const top = chosen ? chosen.offsetTop - hairs.offsetTop : 0;
  if (!chosen || top < hairs.scrollTop || top + chosen.offsetHeight > hairs.scrollTop + hairs.clientHeight) hairs.scrollTop = chosen ? top - 90 : 0;
  scrolls[mask ? 'mask' : 'hair'] = hairs.scrollTop;   // the scroll event comes too late if the panel is drawn again at once
}

async function drawShots() {
  if (shotBusy) return;
  shotBusy = true;
  try {
    while (shotQueue.size) {
      const canvas = shotQueue.values().next().value, key = canvas.dataset.shot; shotQueue.delete(canvas); shotSeen.unobserve(canvas);
      if (!canvas.isConnected) continue;
      if (!shots.has(key)) {
        shotMaker ??= new Renderer(document.createElement('canvas'), manifest, mesh, 512);
        shots.set(key, await canvas.make(shotMaker).catch(() => null) ?? h('canvas', { width: 1, height: 1 }));
      }
      const picture = shots.get(key);
      document.querySelectorAll('canvas[data-shot]').forEach(c => { if (c.dataset.shot !== key) return; c.getContext('2d').drawImage(picture, 0, 0); if (picture.width === 1) c.title = c.failed; });
      await new Promise(r => setTimeout(r));
    }
  } finally { shotBusy = false; }
}

/** Uses the hair, mask, makeup and tattoo lists from last time at once, and checks in the background whether the packs changed. */
async function startPacks() {
  const use = view => { mesh.hair = new Garments(view, 'hair'); mesh.masks = new Garments({ ...view, ...view.masks }, 'mask'); mesh.tattoos = new Tattoos(view.tattoos); useMakeup(view.makeup); refreshBar(); drawPanel(); };
  use(await api('packs'));
  let view = await api('packs/refresh', {});
  while (view.busy) { await new Promise(r => setTimeout(r, 200)); view = await api('packs'); }
  if (view.stamp !== mesh.hair.view.stamp || view.error || !mesh.hair.view.ready) { shots.clear(); use(view); }
  if (view.error) toast(view.error, true);
}

// ---------- settings: makeup ----------

let makeup = { on: true, packs: [], lists: null }, rockstar;
/** Puts the lists the game really uses in place of Rockstar's, or the other way round. */
function useMakeup(view) {
  makeup = view; rockstar ??= manifest.overlays;
  // A mod can put its own picture under one of Rockstar's names, so those say which mod it is.
  const known = new Set(rockstar.flatMap(o => o.items.map(item => item.name))), named = item => !item.pack ? item : known.has(item.name.split('/').at(-1)) ? { ...item, title: `${item.title} (${item.pack})` } : { ...item, added: true };
  manifest.overlays = view.on && view.lists ? rockstar.map((o, k) => ({ ...o, items: view.lists[k].map(named) })) : rockstar;
  renderer.relist(); show();
}
function drawMakeup() {
  const { on, packs, lists } = makeup, changed = lists?.some((l, k) => l.length !== rockstar[k].items.length || l.some((item, i) => item.name !== rockstar[k].items[i].name));
  $('makeup-on').checked = on; $('makeup-on').disabled = !changed;
  $('makeup-note').textContent = !lists ? 'Your game’s list isn’t read yet.' : packs.length ? `Used by your game: ${listed(packs.map(p => `${p.count} from ${p.name}`))}.` : changed ? 'Your mods change the order of the lists, but add nothing new.' : 'Your mods don’t change any of these.';
}

// ---------- settings: add-on heads ----------

const listed = names => names.length < 2 ? names.join('') : `${names.slice(0, -1).join(', ')} and ${names.at(-1)}`;
const ranges = ids => { const out = []; for (const id of [...ids].sort((a, b) => a - b)) { if (out.length && id === out.at(-1)[1] + 1) out.at(-1)[1] = id; else out.push([id, id]); } return listed(out.map(([a, b]) => a === b ? String(a) : `${a} to ${b}`)); };

/** Loads the point files of the packs in use, then redraws everything that shows a head. */
async function applyHeads(view) {
  const points = new Map(), jobs = [];
  for (const male of [true, false]) for (const id of new Set(Object.values(view[male ? 'male' : 'female'].shapes))) {
    const file = Heads.file(view.packs.find(p => p.id === id), male), had = mesh.heads.points.get(file);
    if (had) points.set(file, had);
    else jobs.push(fetch('/' + file).then(async r => { if (!r.ok) throw new Error('A head pack couldn’t be read. Detect the packs again in Settings.'); points.set(file, new Float32Array(await r.arrayBuffer())); }));
  }
  await Promise.all(jobs);
  mesh.heads.set(view, points);
  show(); refreshBar(); drawPanel(); drawThumbs();
}

/** Follows background work on the packs until it is done. */
async function followHeads(view) {
  drawHeads(view);
  while (view.busy) { await new Promise(r => setTimeout(r, 200)); view = await api('heads'); drawHeads(view); }
  await applyHeads(view);
  return view;
}
const headsAction = (path, body) => attempt(async () => { try { await followHeads(await api('heads/' + path, body)); } catch (e) { drawHeads(await api('heads')); throw e; } })();

function drawHeads(view) {
  const { busy, enabled } = view, uses = (kind, male) => view[male ? 'male' : 'female'][kind];
  $('heads-on').checked = enabled; $('heads-on').disabled = $('heads-detect').disabled = $('heads-add').disabled = busy;
  $('heads-progress').hidden = !busy; $('heads-step').textContent = view.step; document.querySelector('#heads-progress progress').value = view.fraction;
  $('heads-error').textContent = view.error ?? '';
  $('packs').className = enabled ? '' : 'off';
  const row = p => {
    const add = l => l.filter(i => i >= HEADS), stock = l => l.some(i => i < HEADS), men = add(p.male.shapes), women = add(p.female.shapes), bare = new Set([...men.filter(i => !p.male.skins.includes(i)), ...women.filter(i => !p.female.skins.includes(i))]);
    const restyled = [[p.male, 'male'], [p.female, 'female']].filter(([s]) => stock(s.shapes) || stock(s.skins)).map(([, name]) => name);
    // The pack that loads last wins, as in the game.
    const beaten = new Map(); if (p.on && p.ready && enabled) for (const male of [true, false]) for (const id of (male ? p.male : p.female).shapes) { const by = uses('shapes', male)[id]; if (by && by !== p.id) beaten.set(by, (beaten.get(by) ?? new Set()).add(id)); }
    const lines = p.problem ? [p.problem] : [
      men.length || women.length ? `${men.length} male and ${women.length} female heads, IDs ${ranges(new Set([...men, ...women]))}.` : '',
      restyled.length ? `${men.length || women.length ? 'Also changes' : 'Changes'} how the game’s own parents look on ${listed(restyled)} characters.` : '',
      bare.size ? `Has no skins for IDs ${ranges(bare)}, only shapes.` : '',
      p.missing ? 'Its folder is gone.' : '',
      ...[...beaten].map(([by, ids]) => `${view.packs.find(x => x.id === by).name} is used instead for IDs ${ranges(ids)}.`),
      p.unfit ? `${p.unfit} heads were left out because they’re damaged or not made from the MP head.` : '',
    ];
    return h('li', {}, h('label', { class: 'check' }, h('input', { type: 'checkbox', checked: p.on, disabled: busy || !enabled || !!p.problem, onchange: e => headsAction('set', { id: p.id, on: e.target.checked }) }), h('span', {}, p.name)),
      p.manual && h('button', { type: 'button', disabled: busy, 'aria-label': `Remove ${p.name} from the list`, onclick: () => headsAction('remove', { id: p.id }) }, 'Remove'),
      h('p', { class: 'note', title: p.folder }, lines.filter(Boolean).join(' ')));
  };
  const group = (title, packs, note) => packs.length > 0 && h('section', {}, h('h4', {}, title), note && h('p', { class: 'note' }, note), h('ul', {}, packs.map(row)));
  $('packs').replaceChildren(...[
    group('Loaded by your game', view.packs.filter(p => p.loaded)),
    group('Not loaded by your game', view.packs.filter(p => !p.loaded), 'Faces made with these won’t look the same in the game until you add the pack to your dlclist.'),
    !view.packs.length && !busy && h('p', { class: 'note' }, view.detected ? 'No head packs were found in your mods folder.' : 'Not searched yet.'),
  ].filter(Boolean));
  $('packs-note').hidden = !view.unreadable.length; $('packs-note').textContent = view.unreadable.length ? `Couldn’t open ${listed(view.unreadable)}, so any heads in there are missing from this list.` : '';
}

function setupSettings() {
  $('settings-open').onclick = attempt(async () => { $('settings').showModal(); drawMakeup(); drawHeads(await api('heads')); });
  $('makeup-on').onchange = attempt(async () => { try { useMakeup((await api('packs/makeup', { on: $('makeup-on').checked })).makeup); drawPanel(); } finally { drawMakeup(); } });
  $('heads-on').onchange = e => headsAction('set', { enabled: e.target.checked });
  $('heads-detect').onclick = () => headsAction('detect', {});
  $('heads-add').onclick = async () => {
    const path = status.desktop ? '' : await ask('Add a dlcpack', 'Type the path of the dlcpack folder.', 'Add', '');
    if (path != null) headsAction('add', { path });
  };
}

/** Uses the packs from last time, and looks for them by itself the first time. */
async function startHeads() {
  const first = await api('heads');
  await applyHeads(first);
  const view = await followHeads(await api(first.detected ? 'heads/refresh' : 'heads/detect', {}));
  const on = view.packs.filter(p => p.on);
  if (!first.detected && view.packs.length) toast(on.length ? `Add-on heads from ${listed(on.map(p => p.name))} are on. You can change this in Settings.` : `Found ${view.packs.length} head ${view.packs.length === 1 ? 'pack' : 'packs'}. You can switch them on in Settings.`);
}

/** Swatch colours: each palette row runs from dark to light, so take a point in its upper middle. */
async function readPalette(name) {
  const { dds } = await renderer.texture(name), { width, height, data } = dds.mips[0], x = Math.round(width * .62);
  return Array.from({ length: height }, (_, y) => { const i = (y * width + x) * 4; return `rgb(${data[i]} ${data[i + 1]} ${data[i + 2]})`; });
}

// ---------- start ----------

async function start() {
  $('setup').hidden = true; $('app').hidden = false;
  const read = async url => { const r = await fetch(url); if (!r.ok) throw new Error(`Could not read ${url}.`); return r; };
  const [m, buffer] = await Promise.all([read('/cache/manifest.json').then(r => r.json()), read('/cache/mesh.bin').then(r => r.arrayBuffer())]);
  manifest = m; mesh = loadMesh(buffer, manifest.mesh); mesh.hair = new Garments(NO_LIST, 'hair'); mesh.masks = new Garments(NO_LIST, 'mask'); mesh.tattoos = new Tattoos();
  renderer = new Renderer($('view'), manifest, mesh); renderer.onProblem = (kind, text) => { toast(text, true); if (kind === 'mask') wearMask(0); };
  palettes = { hair: await readPalette('hair_tint'), makeup: await readPalette('makeup_tint') }; eyeAtlas = await renderer.image('eyes');
  setupStage(); setupReference(toast); setupSettings();
  $('undo').onclick = () => step('undo', 'redo'); $('redo').onclick = () => step('redo', 'undo'); $('save').onclick = save; $('save-new').onclick = saveNew; $('open').onclick = openList;
  $('ask-cancel').onclick = () => $('ask').close();
  $('new').onclick = async () => { if (await mayDiscard()) load(newFace(state.face.male), null); };
  $('outfit-search').oninput = listOutfits; $('outfit-browse').onclick = attempt(async () => opened(await api('outfit/browse', {})));
  addEventListener('keydown', e => {
    if (!(e.ctrlKey || e.metaKey) || document.querySelector('dialog[open]')) return;
    const key = e.key.toLowerCase(), act = key === 'z' ? (e.shiftKey ? $('redo') : $('undo')) : key === 'y' ? $('redo') : key === 's' ? $('save') : key === 'o' ? $('open') : null;
    if (act) { e.preventDefault(); document.activeElement?.blur?.(); act.click(); }
  });
  load(newFace(), null); setMode('full');
  // One after the other: both read from the drive the game is on.
  await startHeads().catch(e => toast(e.message, true));
  await startPacks().catch(e => toast(e.message, true));
}

async function setup() {
  status = await api('status');
  if (status.ready) return start();
  const form = $('setup-form'), draw = () => {
    form.hidden = status.working; $('setup-progress').hidden = !status.working; $('setup-error').textContent = status.error ?? '';
    $('setup-text').textContent = status.gameFound ? 'Faces are built from your own GTA V files. Reading them can take a minute and changes nothing in the game folder.' : 'GTA V wasn’t found automatically. Choose the folder that has GTA5.exe in it. The Enhanced edition isn’t supported.';
    document.querySelector('#setup-progress progress').value = status.fraction; $('setup-step').textContent = status.step;
  };
  const run = async () => {
    try {
      if ($('setup-path').value !== (status.gameDir ?? '')) status = await api('game', { path: $('setup-path').value });
      status = await api('extract', {}); draw();
      while (status.working) { await new Promise(r => setTimeout(r, 150)); status = await api('status'); draw(); }
      if (status.ready) await start();
    } catch (e) { status.error = e.message; status.working = false; $('app').hidden = true; $('setup').hidden = false; draw(); }
  };
  $('setup').hidden = false; $('setup-path').value = status.gameDir ?? ''; $('setup-browse').hidden = !status.desktop;
  $('setup-browse').onclick = attempt(async () => { status = await api('game/browse', {}); $('setup-path').value = status.gameDir ?? ''; draw(); });
  form.onsubmit = e => { e.preventDefault(); run(); };
  draw();
  if (status.gameFound && !status.error) run();
}

setup().catch(e => { $('app').hidden = true; $('setup').hidden = false; $('setup-text').textContent = 'The app couldn’t start.'; $('setup-error').textContent = e.message; });
