// Face values and the maths the game applies to them. No drawing and no page code, so it can be tested on its own.

export const HEADS = 46;
export const NONE = 255;

/** Native slider order. `neg` is what -1 does, `pos` what +1 does. The last two have a single shape. */
export const SLIDERS = [
  { name: 'Nose width', neg: 'Narrow', pos: 'Wide', group: 'Nose' },
  { name: 'Nose height', neg: 'Up', pos: 'Down', group: 'Nose' },
  { name: 'Nose length', neg: 'Long', pos: 'Short', group: 'Nose' },
  { name: 'Nose profile', neg: 'Crooked', pos: 'Curved', group: 'Nose' },
  { name: 'Nose tip', neg: 'Up', pos: 'Down', group: 'Nose' },
  { name: 'Broken nose', neg: 'Left', pos: 'Right', group: 'Nose' },
  { name: 'Brow height', neg: 'Up', pos: 'Down', group: 'Brow and eyes' },
  { name: 'Brow depth', neg: 'In', pos: 'Out', group: 'Brow and eyes' },
  { name: 'Cheekbone height', neg: 'Up', pos: 'Down', group: 'Cheeks' },
  { name: 'Cheekbone width', neg: 'In', pos: 'Out', group: 'Cheeks' },
  { name: 'Cheeks', neg: 'Puffed', pos: 'Gaunt', group: 'Cheeks', note: 'Rockstar’s current files have an empty “puffed” shape, so that side does nothing.' },
  { name: 'Eyes', neg: 'Wide', pos: 'Squinted', group: 'Brow and eyes' },
  { name: 'Lips', neg: 'Full', pos: 'Thin', group: 'Lips and jaw' },
  { name: 'Jaw width', neg: 'Narrow', pos: 'Wide', group: 'Lips and jaw' },
  { name: 'Jaw shape', neg: 'Round', pos: 'Square', group: 'Lips and jaw' },
  { name: 'Chin height', neg: 'Up', pos: 'Down', group: 'Chin and neck' },
  { name: 'Chin depth', neg: 'In', pos: 'Out', group: 'Chin and neck' },
  { name: 'Chin width', neg: 'Pointed', pos: 'Square', group: 'Chin and neck' },
  { name: 'Chin dimple', neg: '', pos: 'Deep', group: 'Chin and neck', single: true, note: 'Below zero does nothing in the game.' },
  { name: 'Neck', neg: '', pos: 'Thick', group: 'Chin and neck', single: true, note: 'The preview ignores values below zero. The game does that for the chin dimple, but the neck hasn’t been checked.' },
];

/** GTA Online's creator pairs sliders on 2D pads. [title, left-right slider, up-down slider or null] */
export const PADS = [
  ['Brow', 7, 6], ['Eyes', 11, null], ['Nose', 0, 1], ['Nose profile', 2, 3], ['Nose tip', 5, 4], ['Cheekbones', 9, 8],
  ['Cheeks', 10, null], ['Lips', 12, null], ['Jaw', 13, 14], ['Chin profile', 16, 15], ['Chin shape', 17, 18],
];

/** Native overlay order. `tint` is the palette Menyoo colours it with. */
export const OVERLAYS = [
  { name: 'Blemishes' }, { name: 'Facial hair', tint: 'hair' }, { name: 'Eyebrows', tint: 'hair' }, { name: 'Ageing' },
  { name: 'Makeup', tint: 'hair' }, { name: 'Blush', tint: 'makeup' }, { name: 'Complexion' }, { name: 'Sun damage' },
  { name: 'Lipstick', tint: 'makeup' }, { name: 'Moles and freckles' },
  { name: 'Chest hair', tint: 'hair', body: true }, { name: 'Body blemishes', body: true }, { name: 'More body blemishes', body: true },
];

/** Skin first, then colour on top, hair last. The game's own order is not confirmed yet. */
export const OVERLAY_DRAW_ORDER = [7, 0, 6, 3, 9, 5, 4, 8, 2, 1];

/** Where the eye picture sits on the skin texture, in UV units (x, y, width, height). */
export const EYE_RECT = [401 / 512, 404.5 / 512, 98.5 / 512, 98.5 / 512];

export function newFace(male = false) {
  return {
    male, shape: [0, 21, 0], skin: [0, 21, 0], shapeMix: male ? 0.2 : 0.8, skinMix: 0.5, thirdMix: 0, isParent: 0,
    hair: 3, hairStreaks: 4, style: null, styleTexture: 0, eye: 4, features: Array(20).fill(0),
    overlays: OVERLAYS.map((_, i) => i === 2 ? { index: male ? 17 : 0, colour: 3, colour2: 3, opacity: 1 } : { index: NONE, colour: 0, colour2: 0, opacity: 1 }),
    tattoos: [],
  };
}

export const addonHeads = face => [...new Set([...face.shape, ...face.skin])].filter(id => id >= HEADS);

/**
 * Where each head's shape and skin come from. The game's own 46 are the base. Head packs add numbers or restyle the stock ones,
 * separately for each character, and separately for shape and skin because those are separate files.
 */
export class Heads {
  constructor(mesh) { this.mesh = mesh; this.set({ enabled: true, packs: [], male: { shapes: {}, skins: {} }, female: { shapes: {}, skins: {} } }, new Map()); }

  /** `view` is what /api/heads answers. `points` holds each pack's point file under Heads.file(pack, male). */
  set(view, points) { this.view = view; this.points = points; this.packs = new Map(view.packs.map(p => [p.id, p])); }
  static file = (pack, male) => `heads/${pack.id}/${male ? 'male' : 'female'}.bin?${pack.stamp}`;

  source(kind, id, male) { return this.packs.get(this.view[male ? 'male' : 'female'][kind][id]); }
  has(kind, id, male) { return (id >= 0 && id < HEADS) || !!this.source(kind, id, male); }

  /** A head nothing supplies falls back to the first stock head, in the preview only. */
  shape(id, male) {
    const pack = this.source('shapes', id, male), size = this.mesh.count * 3;
    if (!pack) { const i = id >= 0 && id < HEADS ? id : 0; return { positions: this.mesh.positions[i], normals: this.mesh.normals[i], bump: 'normal_' + String(i).padStart(2, '0') }; }
    const all = this.points.get(Heads.file(pack, male)), at = pack[male ? 'male' : 'female'].shapes.indexOf(id) * size * 2;
    return { positions: all.subarray(at, at + size), normals: all.subarray(at + size, at + size * 2), bump: this.texture(pack, id, male, 'normal') };
  }
  skin(id, male) {
    const pack = this.source('skins', id, male);
    return pack ? this.texture(pack, id, male, 'skin') : 'skin_' + String(id >= 0 && id < HEADS ? id : 0).padStart(2, '0');
  }
  texture(pack, id, male, kind) { return `heads/${pack.id}/tex/${male ? 'm' : 'f'}_${String(id).padStart(3, '0')}_${kind}.dds?${pack.stamp}`; }

  /** Changes when a different file supplies this head, so pictures of it can be kept until then. */
  key(id, male) { return `${this.skin(id, male)} ${this.shape(id, male).bump}`; }

  /** Added heads by the pack that supplies them: [pack, ids]. `kinds` says which files count. */
  added(male, kinds = ['shapes', 'skins']) {
    const groups = new Map(), from = this.view[male ? 'male' : 'female'];
    for (const kind of kinds) for (const id of Object.keys(from[kind]).map(Number)) {
      if (id < HEADS || [...groups.values()].some(ids => ids.includes(id))) continue;
      const pack = this.packs.get(from[kind][id]); groups.set(pack, [...groups.get(pack) ?? [], id]);
    }
    return [...groups].map(([pack, ids]) => [pack, ids.sort((a, b) => a - b)]);
  }

  /** Heads this face uses that nothing supplies. The third parent only counts when it is mixed in. */
  missing(face) {
    const used = list => face.thirdMix > 0 ? list : list.slice(0, 2);
    return [...new Set([...used(face.shape).filter(id => !this.has('shapes', id, face.male)), ...used(face.skin).filter(id => !this.has('skins', id, face.male))])];
  }
}

export function loadMesh(buffer, info) {
  const n = info.vertices, f = new Float32Array(buffer, 0, (info.heads * 6 + info.morphs * 3 + 2) * n);
  let at = 0;
  const take = size => { const part = f.subarray(at, at + size); at += size; return part; };
  const block = (count, size) => Array.from({ length: count }, () => take(size * n));
  const mesh = { count: n, positions: block(info.heads, 3), normals: block(info.heads, 3), morphs: block(info.morphs, 3), uvs: take(2 * n) };
  mesh.indices = new Uint16Array(buffer, at * 4, info.indices);
  // The texture seams split vertices; joining them by position keeps the shading smooth across seams.
  const seen = new Map(); mesh.weld = new Uint16Array(n);
  for (let v = 0; v < n; v++) {
    const p = mesh.positions[0], key = `${p[v * 3].toFixed(5)},${p[v * 3 + 1].toFixed(5)},${p[v * 3 + 2].toFixed(5)}`;
    if (!seen.has(key)) seen.set(key, seen.size);
    mesh.weld[v] = seen.get(key);
  }
  mesh.heads = new Heads(mesh);
  return mesh;
}

/** Which morph a slider value uses, and how strongly. The last two sliders have one shape each, and the game ignores them below zero. */
export function morphFor(slider, value) {
  return slider < 18 ? { morph: slider * 2 + (value > 0 ? 1 : 0), weight: Math.abs(value) } : { morph: 18 + slider, weight: Math.max(0, value) };
}

export function buildShape(mesh, face) {
  const heads = face.shape.map(id => mesh.heads.shape(id, face.male)), m = face.shapeMix, t = face.thirdMix, size = mesh.count * 3;
  const positions = new Float32Array(size), normals = new Float32Array(size);
  const wa = (1 - m) * (1 - t), wb = m * (1 - t);
  const [pa, pb, pc] = heads.map(h => h.positions), [na, nb, nc] = heads.map(h => h.normals);
  for (let i = 0; i < size; i++) {
    positions[i] = pa[i] * wa + pb[i] * wb + pc[i] * t;
    normals[i] = na[i] * wa + nb[i] * wb + nc[i] * t;
  }
  if (face.features.some(v => v)) {
    const before = surfaceNormals(mesh, positions);
    face.features.forEach((value, slider) => {
      const { morph, weight } = morphFor(slider, value), d = mesh.morphs[morph];
      if (!weight) return;
      for (let i = 0; i < size; i++) positions[i] += d[i] * weight;
    });
    // Slider shapes carry no normals, so turn the stored ones by as much as the surface itself turned.
    const after = surfaceNormals(mesh, positions);
    for (let i = 0; i < size; i++) normals[i] += after[i] - before[i];
  }
  for (let v = 0; v < size; v += 3) {
    const l = Math.hypot(normals[v], normals[v + 1], normals[v + 2]) || 1;
    normals[v] /= l; normals[v + 1] /= l; normals[v + 2] /= l;
  }
  return { positions, normals };
}

function surfaceNormals(mesh, p) {
  const { indices: ix, weld, count } = mesh, sum = new Float32Array(count * 3), out = new Float32Array(count * 3);
  for (let i = 0; i < ix.length; i += 3) {
    const a = ix[i] * 3, b = ix[i + 1] * 3, c = ix[i + 2] * 3;
    const ux = p[b] - p[a], uy = p[b + 1] - p[a + 1], uz = p[b + 2] - p[a + 2], vx = p[c] - p[a], vy = p[c + 1] - p[a + 1], vz = p[c + 2] - p[a + 2];
    const n = [uy * vz - uz * vy, uz * vx - ux * vz, ux * vy - uy * vx];
    for (const k of [ix[i], ix[i + 1], ix[i + 2]]) for (let j = 0; j < 3; j++) sum[weld[k] * 3 + j] += n[j];
  }
  for (let v = 0; v < count; v++) {
    const s = weld[v] * 3, l = Math.hypot(sum[s], sum[s + 1], sum[s + 2]) || 1;
    for (let j = 0; j < 3; j++) out[v * 3 + j] = sum[s + j] / l;
  }
  return out;
}

/** Things in this face that GTA Online's own creator has no control for. */
export function onlineIssues(face, manifest) {
  const issues = [], male = id => manifest.parents[id]?.male, lists = manifest.gtaOnline;
  if (face.thirdMix > 0) issues.push('a third parent');
  if (face.skin[0] !== face.shape[0] || face.skin[1] !== face.shape[1]) issues.push('separate skin parents');
  if (addonHeads(face).length) issues.push('an add-on head');
  else if (!male(face.shape[0]) || male(face.shape[1])) issues.push('parents that aren’t one father and one mother');
  if (face.features[19]) issues.push('neck thickness');
  const used = (k, list) => face.overlays[k].index !== NONE && !list.includes(face.overlays[k].colour);
  if (used(1, lists.hair) || used(2, lists.hair) || used(5, lists.blush) || used(8, lists.lipstick)) issues.push('a colour outside its lists');
  return issues;
}

export function randomise(face, manifest, { parts, gender, group, ancestor, strength }, random = Math.random) {
  const pool = manifest.parents.filter(p => (gender === 'any' || p.male === (gender === 'male')) && (group === 'any' || p.group === group)).map(p => p.id);
  const pick = () => pool[Math.floor(random() * pool.length)], round = v => Math.round(v * 100) / 100;
  if (parts.includes('shape')) { face.shape = [pick(), pick(), ancestor ? pick() : face.shape[2]]; face.shapeMix = round(random()); }
  if (parts.includes('skin')) { face.skin = [pick(), pick(), ancestor ? pick() : face.skin[2]]; face.skinMix = round(random()); }
  if (parts.includes('shape') || parts.includes('skin')) face.thirdMix = ancestor ? round(random()) : 0;
  if (parts.includes('features')) randomiseSliders(face, SLIDERS.map((_, i) => i), strength, random);
}

export function randomiseSliders(face, sliders, strength, random = Math.random) {
  for (const i of sliders) face.features[i] = Math.round((SLIDERS[i].single ? random() : random() * 2 - 1) * strength * 100) / 100;
}
