// Tattoos the opened outfit puts on. Hair fades and baby hairs are tattoos too. Which ones exist depends on the installed packs.

export class Tattoos {
  constructor(view) { this.head = new Map((view?.head ?? []).map(t => [t.id, t])); this.body = new Set(view?.body); }

  /** This face's tattoos: on the head, on the body, and those no pack has. Each keeps the outfit's own name for it. */
  sort(face) {
    const sorted = { head: [], body: [], missing: [] };
    for (const t of face.tattoos ?? []) { const own = this.head.get(t.id); if (own?.file) sorted.head.push(own); else (this.body.has(t.id) ? sorted.body : sorted.missing).push(t); }
    return sorted;
  }
}
