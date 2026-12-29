// Tattoos on the head: the ones an outfit wears and the ones to pick from. Hair fades and baby hairs are tattoos too. Which ones exist depends on the installed packs.

export class Tattoos {
  constructor(view) { this.head = new Map((view?.head ?? []).map(t => [t.id, t])); this.body = new Set(view?.body); }

  /** This face's tattoos: on the head, on the body, and those no pack has. Each keeps the outfit's own name for it. */
  sort(face) {
    const sorted = { head: [], body: [], missing: [] };
    for (const t of face.tattoos ?? []) { const own = this.head.get(t.id); if (own?.file) sorted.head.push(own); else (this.body.has(t.id) ? sorted.body : sorted.missing).push(t); }
    return sorted;
  }

  /**
   * Fades or pictures made for this character, by pack: [pack, tattoos]. The game's own are one group, named ''. `both` adds the other character's, without the ones that look the same.
   * One that covers the whole head and isn't called hair can be either (some packs' baby hairs are), so it is in both lists.
   */
  groups(male, fades, { both = false, stock = false } = {}) {
    const mine = male ? 'm' : 'f', all = [...this.head.values()].filter(t => t.file && (fades ? t.fade || whole(t) : !t.fade) && (t.stock || !stock)), fits = t => !t.sex || t.sex === mine, seen = new Set(all.filter(fits).map(t => t.texture)), groups = new Map();
    for (const t of all) if (fits(t) || (both && !seen.has(t.texture))) { const key = t.stock ? '' : t.pack; groups.set(key, [...groups.get(key) ?? [], t]); }
    return [...groups];
  }
}

/** Drawn for all of the head's texture, as fades are. */
const whole = t => Math.abs(t.width - .6) < .01 && Math.abs(t.height - .5) < .01;

export const wear = (face, { id, name }) => { face.tattoos = [...face.tattoos ?? [], { id, name }]; };
export const takeOff = (face, { id }) => { face.tattoos = (face.tattoos ?? []).filter(t => t.id !== id); };

/** The camera that looks straight at a tattoo, from the point of the head its middle lands on. Ones that cover the whole head get one view. */
export function aim(mesh, t) {
  if (whole(t)) return { yaw: -.75, pitch: .2, zoom: 1.45, lift: .035 };
  const { height, normal: [nx, ny, nz] } = spot(mesh, t.x, 1 - t.y), big = Math.max(Math.abs(t.width), t.height) > .25;
  return { yaw: Math.atan2(nx, -ny), pitch: Math.max(-.35, Math.min(.7, Math.asin(nz) * .6)), zoom: big ? 1.3 : 1.9, lift: Math.max(big ? -.03 : -.09, height - .672) };
}

/** Height and direction of the skin at a place on the head's texture. Its left and right edges meet, so places past an edge count too. */
function spot({ uvs, indices, positions: [p], normals: [n] }, x, y) {
  let best, least = -Infinity;
  for (let i = 0; i < indices.length; i += 3) {
    const [a, b, c] = indices.subarray(i, i + 3), ax = uvs[a * 2], ay = uvs[a * 2 + 1], bx = uvs[b * 2] - ax, by = uvs[b * 2 + 1] - ay, cx = uvs[c * 2] - ax, cy = uvs[c * 2 + 1] - ay, area = bx * cy - by * cx;
    if (!area) continue;
    for (const side of [0, 1, -1]) {
      const dx = x + side - ax, dy = y - ay, v = (dx * cy - dy * cx) / area, w = (bx * dy - by * dx) / area, inside = Math.min(v, w, 1 - v - w) * Math.sqrt(Math.abs(area));   // below zero is outside, by roughly that distance
      if (inside > least) { least = inside; best = [[a, 1 - v - w], [b, v], [c, w]].map(([k, s]) => [k * 3, Math.min(1, Math.max(0, s))]); }
    }
    if (least >= 0) break;
  }
  const at = (list, j) => best.reduce((sum, [k, s]) => sum + list[k + j] * s, 0), normal = [0, 1, 2].map(j => at(n, j)), length = Math.hypot(...normal);
  return { height: at(p, 2), normal: normal.map(v => v / length) };
}
