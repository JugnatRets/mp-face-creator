// Does the face fit inside a mask? No drawing and no page code, so it can be tested on its own.
//
// Two short rays leave every point of the face along its normal. The outward one finds the mask lying over it: the point is covered.
// If nothing covers it, the inward one looks for the mask's outside underneath the skin: then the face has gone through.
// Skin in an eye hole has the mask neither above nor below it, so it counts as neither.
//
// Many masks have a lining behind their holes, so skin in front of that alone proves nothing. A face that is really through starts at a line
// where the skin itself passes through the mask's outside, and rises from there. In a hole the skin passes through nothing. So only areas
// that grow out of such a crossing count.

const COVER = .06, DEEPEST = .03;   // metres. Further away, a surface belongs to another part of the mask, such as the back of a hood.
const LINING = .01, RIM = .005;   // metres. On the standard head real clipping stays well below LINING and the lining behind a hole lies well beyond it.
const LEAF = 6, EDGE = 1e-5;   // a ray that hits exactly between two triangles must not slip through

/** The outside of a mask, sorted into nested boxes so that a ray only has to look at a few triangles. */
export class MaskShape {
  /** `parts` and `textures` as parseGarment reads them. */
  constructor({ parts, textures }) {
    const total = parts.reduce((n, p) => n + Math.floor(p.indices / 3), 0), corners = new Float32Array(total * 9), uvs = new Float32Array(total * 6), part = new Uint16Array(total);
    this.solid = parts.map(p => ({ ...textures[p.diffuse]?.solid, least: p.kind === 'blend' ? 25 : 128 }));   // thin glass still covers a face
    let count = 0;
    parts.forEach((p, k) => {
      for (let i = 0; i + 2 < p.indices; i += 3) {
        const at = count * 9, a = p.order[i], b = p.order[i + 1], c = p.order[i + 2];
        if (a >= p.vertices || b >= p.vertices || c >= p.vertices) continue;
        [a, b, c].forEach((v, j) => { for (let d = 0; d < 3; d++) corners[at + j * 3 + d] = p.points[v * 3 + d]; for (let d = 0; d < 2; d++) uvs[count * 6 + j * 2 + d] = p.points[p.vertices * 6 + v * 2 + d]; });
        part[count++] = k;
      }
    });
    Object.assign(this, { corners, uvs, part }); this.build(count);
  }

  build(count) {
    const c = this.corners, order = this.order = new Uint32Array(count), middle = new Float32Array(count * 3);
    for (let t = 0; t < count; t++) { order[t] = t; for (let d = 0; d < 3; d++) middle[t * 3 + d] = (c[t * 9 + d] + c[t * 9 + 3 + d] + c[t * 9 + 6 + d]) / 3; }
    this.boxes = new Float32Array(Math.max(1, count) * 2 * 6); this.nodes = new Int32Array(Math.max(1, count) * 2 * 2);   // first triangle and count, or minus the second child and 0
    let used = 0;
    const node = (from, to) => {
      const me = used++, box = this.boxes.subarray(me * 6, me * 6 + 6); box.fill(Infinity, 0, 3); box.fill(-Infinity, 3, 6);
      const low = [Infinity, Infinity, Infinity], high = [-Infinity, -Infinity, -Infinity];
      for (let i = from; i < to; i++) {
        const t = order[i];
        for (let j = 0; j < 9; j++) { const v = c[t * 9 + j], d = j % 3; if (v < box[d]) box[d] = v; if (v > box[d + 3]) box[d + 3] = v; }
        for (let d = 0; d < 3; d++) { const v = middle[t * 3 + d]; if (v < low[d]) low[d] = v; if (v > high[d]) high[d] = v; }
      }
      const axis = [0, 1, 2].reduce((a, b) => high[b] - low[b] > high[a] - low[a] ? b : a), cut = (low[axis] + high[axis]) / 2;
      if (to - from <= LEAF || !(high[axis] > low[axis])) { this.nodes[me * 2] = from; this.nodes[me * 2 + 1] = to - from; return me; }
      let i = from, j = to - 1;
      while (i <= j) if (middle[order[i] * 3 + axis] < cut) i++; else { const t = order[i]; order[i] = order[j]; order[j--] = t; }
      if (i === from || i === to) i = (from + to) >> 1;
      node(from, i); this.nodes[me * 2] = -node(i, to); this.nodes[me * 2 + 1] = 0; return me;
    };
    if (count) node(0, count);
    this.count = count; this.stack = new Int32Array(128);
  }

  /** How far along the ray the mask's outside is, or Infinity. `side` is 1 for a ray that leaves the mask through it and -1 for one that enters. */
  hit(px, py, pz, dx, dy, dz, reach, side) {
    const { boxes, nodes, order, corners: c, stack } = this, ix = 1 / (dx || 1e-12), iy = 1 / (dy || 1e-12), iz = 1 / (dz || 1e-12); let best = reach, top = 0, found = false;
    if (!this.count) return Infinity;
    stack[top++] = 0;
    while (top) {
      const n = stack[--top], b = n * 6;
      let x0 = (boxes[b] - px) * ix, x1 = (boxes[b + 3] - px) * ix, y0 = (boxes[b + 1] - py) * iy, y1 = (boxes[b + 4] - py) * iy, z0 = (boxes[b + 2] - pz) * iz, z1 = (boxes[b + 5] - pz) * iz;
      const near = Math.max(Math.min(x0, x1), Math.min(y0, y1), Math.min(z0, z1), 0), far = Math.min(Math.max(x0, x1), Math.max(y0, y1), Math.max(z0, z1), best);
      if (!(near <= far + 1e-7)) continue;
      const first = nodes[n * 2], size = nodes[n * 2 + 1];
      if (!size) { stack[top++] = -first; stack[top++] = n + 1; continue; }
      for (let i = first; i < first + size; i++) {
        const t = order[i], a = t * 9, ax = c[a], ay = c[a + 1], az = c[a + 2], ux = c[a + 3] - ax, uy = c[a + 4] - ay, uz = c[a + 5] - az, vx = c[a + 6] - ax, vy = c[a + 7] - ay, vz = c[a + 8] - az;
        const qx = dy * vz - dz * vy, qy = dz * vx - dx * vz, qz = dx * vy - dy * vx, det = ux * qx + uy * qy + uz * qz;   // below zero when the ray leaves through the outside
        if (side > 0 ? det > -1e-14 : det < 1e-14) continue;
        const inv = 1 / det, sx = px - ax, sy = py - ay, sz = pz - az, u = (sx * qx + sy * qy + sz * qz) * inv; if (u < -EDGE || u > 1 + EDGE) continue;
        const rx = sy * uz - sz * uy, ry = sz * ux - sx * uz, rz = sx * uy - sy * ux, v = (dx * rx + dy * ry + dz * rz) * inv; if (v < -EDGE || u + v > 1 + EDGE) continue;
        const d = (vx * rx + vy * ry + vz * rz) * inv;
        if (d >= 0 && d < best && this.covers(t, u, v)) { best = d; found = true; this.last = t; }
      }
    }
    return found ? best : Infinity;
  }

  /** How much the surface that hit() found last faces a direction: 1 straight at it, 0 sideways. */
  facing(x, y, z) {
    const c = this.corners, a = this.last * 9, ux = c[a + 3] - c[a], uy = c[a + 4] - c[a + 1], uz = c[a + 5] - c[a + 2], vx = c[a + 6] - c[a], vy = c[a + 7] - c[a + 1], vz = c[a + 8] - c[a + 2];
    const nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx; return (nx * x + ny * y + nz * z) / (Math.hypot(nx, ny, nz) * Math.hypot(x, y, z) || 1);
  }

  /** False where the texture has a hole. */
  covers(t, u, v) {
    const { solid, width, height, least } = this.solid[this.part[t]]; if (!solid) return true;
    const q = this.uvs, a = t * 6, w = 1 - u - v, x = q[a] * w + q[a + 2] * u + q[a + 4] * v, y = q[a + 1] * w + q[a + 3] * u + q[a + 5] * v;
    return solid[Math.min(height - 1, Math.floor((y - Math.floor(y)) * height)) * width + Math.min(width - 1, Math.floor((x - Math.floor(x)) * width))] >= least;
  }
}

/** The points that can be seen at all: not the inside of the mouth, the nostrils or the eyelids. 1 for each of them. */
export function openPoints(mesh, { positions: p, normals: n }) {
  const points = new Float32Array(mesh.count * 8); points.set(p); points.set(n, mesh.count * 3);
  const head = new MaskShape({ parts: [{ vertices: mesh.count, indices: mesh.indices.length, points, order: mesh.indices, diffuse: -1 }], textures: [] }), open = new Uint8Array(mesh.count);
  for (let i = 0; i < mesh.count; i++) { const at = d => p[i * 3 + d] + n[i * 3 + d] * .0005; open[i] = head.hit(at(0), at(1), at(2), n[i * 3], n[i * 3 + 1], n[i * 3 + 2], .03, -1) < Infinity ? 0 : 1; }
  return open;
}

/** Each point's neighbours on the surface, across texture seams too. */
function neighboursOf({ count, indices, weld }) {
  const near = Array.from({ length: count }, () => new Set()), twins = new Map();
  for (let i = 0; i < indices.length; i += 3) for (let j = 0; j < 3; j++) { const a = indices[i + j], b = indices[i + (j + 1) % 3]; near[a].add(b); near[b].add(a); }
  for (let v = 0; v < count; v++) { const other = twins.get(weld[v]); if (other === undefined) twins.set(weld[v], v); else { near[v].add(other); near[other].add(v); } }
  return near.map(s => [...s]);
}

/** The plain distances: above zero in front of the mask's outside, below zero under it, NaN where there is neither. */
function distances(mask, mesh, { positions: p, normals: n }) {
  // Which points the face itself hides hardly changes with its shape, so a plain face decides once.
  const open = mesh.open ??= openPoints(mesh, { positions: mesh.positions[0], normals: mesh.normals[0] }), out = new Float32Array(mesh.count).fill(NaN);
  for (let v = 0; v < out.length; v++) {
    if (!open[v]) continue;
    const i = v * 3, x = p[i], y = p[i + 1], z = p[i + 2], a = n[i], b = n[i + 1], c = n[i + 2], over = mask.hit(x, y, z, a, b, c, COVER, 1);
    const d = over < Infinity ? -over : mask.hit(x, y, z, -a, -b, -c, DEEPEST, -1); if (d < Infinity) out[v] = d;
  }
  return out;
}

// Where people look from: all around except straight behind, from a little below to well above. The face looks towards -y.
const EYES = [-120, -80, -45, -15, 15, 45, 80, 120, 165].flatMap(yaw => [-20, 10, 40].map(pitch => { const a = yaw * Math.PI / 180, b = pitch * Math.PI / 180; return [Math.sin(a) * Math.cos(b), -Math.cos(a) * Math.cos(b), Math.sin(b)]; }));

/** Masks often have an inner layer. A face that only goes through that one stays hidden under the outer layer. */
function seen(mask, { positions: p, normals: n }, v) {
  const i = v * 3; let clear = 0;
  for (const [x, y, z] of EYES) if (x * n[i] + y * n[i + 1] + z * n[i + 2] > .25 && mask.hit(p[i], p[i + 1], p[i + 2], x, y, z, 1, 1) === Infinity && ++clear > 1) return true;
  return false;
}

/** The head GTA Online puts under masks that need one. Rockstar's masks are made around these two. */
export const STANDARD = { male: 0, female: 21 };

const MIDDLE = [0, -.01, .68];   // of the head

/** Which points are really through the mask: those next to a place where the skin passes through its outside, and what rises from there. */
function through(mask, mesh, { positions: p }, out) {
  const near = mesh.near ??= neighboursOf(mesh), sure = new Uint8Array(out.length), queue = [], add = v => { sure[v] = 1; queue.push(v); };
  const apart = (a, b) => Math.hypot(p[a * 3] - p[b * 3], p[a * 3 + 1] - p[b * 3 + 1], p[a * 3 + 2] - p[b * 3 + 2]);
  const crosses = (under, over) => {
    const a = under * 3, b = over * 3, d = apart(under, over); if (d < 1e-6) return false;
    const at = mask.hit(p[a], p[a + 1], p[a + 2], (p[b] - p[a]) / d, (p[b + 1] - p[a + 1]) / d, (p[b + 2] - p[a + 2]) / d, d, 1);
    // The rim of a hole often dips into the skin. That wall faces into the hole, not away from the head, and the surface behind the hole is too far down.
    return at < Infinity && out[over] <= 1.2 * (d - at) + .0005 && mask.facing(p[b], p[b + 1] - MIDDLE[1], p[b + 2] - MIDDLE[2]) > .5;
  };
  for (let v = 0; v < out.length; v++) if (out[v] >= 0 && near[v].some(w => out[w] < 0 && crosses(w, v))) add(v);
  // The distance to one surface changes no faster than the skin does. A bigger jump means that there is another surface behind it.
  for (let v; (v = queue.pop()) !== undefined;) for (const w of near[v]) if (!sure[w] && out[w] >= 0 && Math.abs(out[v] - out[w]) <= 1.2 * apart(v, w) + .0005) add(w);
  return sure;
}

/** Where the mask has a hole, whatever face is in it. 1 for each of those points. */
function openings(mask, mesh, head) {
  const out = distances(mask, mesh, head), sure = through(mask, mesh, head, out), open = new Uint8Array(out.length), queue = [];
  // The standard head is in front of the lining there without being through the mask. Or it is far through, and nobody makes a mask that buries
  // itself in the head it was made on: then that is the lining too, and so is everything up to the edge.
  for (let v = 0; v < out.length; v++) if (out[v] >= 0 && !sure[v]) open[v] = 1; else if (out[v] > LINING) { open[v] = 1; queue.push(v); }
  for (let v; (v = queue.pop()) !== undefined;) for (const w of mesh.near[v]) if (!open[w] && out[w] >= 0) { open[w] = 1; queue.push(w); }
  return open;
}

/** For each point, how far it sticks out of the mask in metres. Below zero: how far under it the point is. NaN: no mask there. */
export function measure(mask, mesh, shape, male) {
  const out = distances(mask, mesh, shape), sure = through(mask, mesh, shape, out), sex = male ? 'male' : 'female';
  const holes = (mask.holes ??= {})[sex] ??= openings(mask, mesh, { positions: mesh.positions[STANDARD[sex]], normals: mesh.normals[STANDARD[sex]] });
  // Another face has its eyes a little elsewhere, so within two points of a hole anything deep is the lining as well.
  const beside = v => mesh.near[v].some(w => holes[w] || mesh.near[w].some(q => holes[q])), lining = v => holes[v] || out[v] > RIM && beside(v);
  const skip = out.map((d, v) => d >= 0 && (!sure[v] || lining(v) || !seen(mask, shape, v)) ? 1 : 0);
  for (let v = 0; v < out.length; v++) if (skip[v]) out[v] = NaN;
  return out;
}

// The sliders that move each part of the face say which points belong to it.
const PARTS = [['nose', 0, 1, 2, 3, 4, 5], ['brow', 6, 7], ['cheeks', 8, 9, 10], ['eyes', 11], ['lips', 12], ['jaw', 13, 14], ['chin', 15, 16, 17]];

/** The name of the part of the head each point belongs to. */
function partsOf(mesh) {
  const size = (d, v) => Math.hypot(d[v * 3], d[v * 3 + 1], d[v * 3 + 2]), p = mesh.positions[0];
  const most = mesh.morphs.map(d => { let top = 1e-9; for (let v = 0; v < mesh.count; v++) top = Math.max(top, size(d, v)); return top; });
  return Array.from({ length: mesh.count }, (_, v) => {
    const [x, y, z] = [Math.abs(p[v * 3]), p[v * 3 + 1], p[v * 3 + 2]];
    if (x > .066 && y > -.015 && y < .035 && z > .63 && z < .72) return 'ears';
    let name = null, strongest = .3;
    for (const [part, ...sliders] of PARTS) for (const s of sliders) for (const m of [s * 2, s * 2 + 1]) { const r = size(mesh.morphs[m], v) / most[m]; if (r > strongest) { strongest = r; name = part; } }
    return name ?? (z < .61 ? 'neck' : y > .03 ? 'back of the head' : z > .7 ? 'forehead' : 'sides of the head');
  });
}

const LEAST = .0003, COLLAR = .56;   // metres. Less than this can't be seen, and below the collar the preview fades out.

/** The parts that stick out, the worst first, with how far in millimetres. `over` comes from measure(). */
export function stickingOut(mesh, { positions }, over) {
  const parts = mesh.parts ??= partsOf(mesh), most = new Map();
  for (let v = 0; v < over.length; v++) if (over[v] > LEAST && positions[v * 3 + 2] > COLLAR && over[v] > (most.get(parts[v]) ?? 0)) most.set(parts[v], over[v]);
  return [...most].map(([part, far]) => ({ part, mm: far * 1000 })).sort((a, b) => b.mm - a.mm);
}
