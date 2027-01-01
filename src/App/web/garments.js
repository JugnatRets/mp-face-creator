// The user's hair and mask lists and the mesh of one style. The numbers depend on the installed packs, so the lists come from the app.

export class Garments {
  /** `route` is where the page gets a style from: 'hair' or 'mask'. */
  constructor(view, route) { this.view = view; this.route = route; }
  sets(male) { return this.view[male ? 'male' : 'female']; }

  /** The style with this number: its set, its place in it and its number of textures (0 means an empty slot). Undefined past the end of the list. */
  find(id, male) {
    const set = this.sets(male).find(s => id >= s.start && id < s.start + s.styles.length);
    return set && { set, local: id - set.start, textures: set.styles[id - set.start], standardHead: set.standardHead[id - set.start] };
  }
  count(male) { const last = this.sets(male).at(-1); return last ? last.start + last.styles.length : 0; }

  /** Where the page gets a style from. Null when there is nothing to draw. */
  url(id, texture, male, size = 2048) { return this.find(id, male)?.textures ? `/${this.route}/${male ? 'm' : 'f'}/${id}/${Math.max(0, texture)}?max=${size}&v=${this.view.stamp}` : null; }

  /** Whether GTA Online puts a standard head under this mask. */
  swapsHead(id, texture, male) { return !!((this.find(id, male)?.standardHead ?? 0) >> Math.max(0, texture) & 1); }

  /** Packs in list order: [title, sets]. The game's own sets are one group. */
  groups(male) {
    const groups = new Map();
    for (const set of this.sets(male)) { const key = set.stock ? '' : set.pack; groups.set(key, [...groups.get(key) ?? [], set]); }
    return [...groups];
  }
}

/** Reads the block GarmentModel.cs writes. */
export function parseGarment(buffer) {
  const length = new DataView(buffer).getUint32(0, true), { parts, textures } = JSON.parse(new TextDecoder().decode(new Uint8Array(buffer, 4, length))), start = Math.ceil((4 + length) / 4) * 4;
  return {
    parts: parts.map(p => ({ ...p, points: new Float32Array(buffer, start + p.points, p.vertices * 8), order: new Uint16Array(buffer, start + p.order, p.indices) })),
    textures: textures.map(t => ({ mask: t.mask, dds: buffer.slice(start + t.offset, start + t.offset + t.length), solid: t.solid && { solid: new Uint8Array(buffer, start + t.solid.offset, t.solid.width * t.solid.height), width: t.solid.width, height: t.solid.height } })),
  };
}
