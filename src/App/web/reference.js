// A picture to look at while working on the face. It lives in the page's memory: nothing is copied, saved or sent.

const $ = id => document.getElementById(id);
const limit = (v, low, high) => Math.min(high, Math.max(low, v));
const MOST = 12;   // times the size that fits

/** `say(text, bad)` shows a short message. */
export function setupReference(say) {
  const main = document.querySelector('main'), box = $('reference-view'), img = $('reference-picture'), toggle = $('reference-toggle'), divider = $('reference-divider');
  const at = { x: 0, y: 0, zoom: 1, flip: false };   // x and y: how far the picture's middle is from the middle of the box, in picture sizes, so resizing keeps the same spot there
  let split = .5, run = 0;

  // ---------- showing it ----------

  const fit = () => Math.min(box.clientWidth / img.naturalWidth, box.clientHeight / img.naturalHeight) || 1;
  function draw() {
    if (!img.src) return;
    const scale = fit() * at.zoom, w = img.naturalWidth * scale, h = img.naturalHeight * scale;
    // Any point can be brought to the middle, but the picture can't get lost outside the box.
    at.x = at.zoom > 1 ? limit(at.x, -.5, .5) : 0; at.y = at.zoom > 1 ? limit(at.y, -.5, .5) : 0;
    img.style.width = `${w}px`; img.style.height = `${h}px`;
    img.style.transform = `translate(${at.x * 100 - 50}%, ${at.y * 100 - 50}%) scaleX(${at.flip ? -1 : 1})`;
    $('reference-fit').disabled = at.zoom === 1; $('reference-flip').setAttribute('aria-pressed', String(at.flip));
  }
  /** Zooms while the point under the pointer stays where it is. */
  function zoom(k, px = 0, py = 0) {
    const next = limit(at.zoom * k, 1, MOST);
    move(-px, -py); at.zoom = next; move(px, py); draw();
  }
  function move(px, py) { const scale = fit() * at.zoom; at.x += px / (img.naturalWidth * scale); at.y += py / (img.naturalHeight * scale); }
  const whole = () => { Object.assign(at, { x: 0, y: 0, zoom: 1 }); draw(); };
  function open(on) {
    main.classList.toggle('with-reference', on); $('reference').hidden = divider.hidden = !on; toggle.setAttribute('aria-pressed', String(on));
    draw();
  }

  async function use(file) {
    const mine = ++run, url = URL.createObjectURL(file), test = new Image();
    test.src = url;
    try { await test.decode(); if (!test.naturalWidth) throw new Error(); } catch {
      URL.revokeObjectURL(url);
      if (mine === run) say('That picture can’t be opened. JPG, PNG, WebP, AVIF, GIF and BMP work.', true);
      return;
    }
    if (mine !== run) return URL.revokeObjectURL(url);   // another picture came in meanwhile
    const old = img.src; img.src = url; await img.decode().catch(() => {}); if (old) URL.revokeObjectURL(old);
    $('reference-empty').hidden = true; img.hidden = $('reference-bar').hidden = false; at.flip = false;
    open(true); whole();
  }
  function remove() {
    run++; URL.revokeObjectURL(img.src); img.removeAttribute('src'); img.hidden = $('reference-bar').hidden = true; $('reference-empty').hidden = false;
    open(false); toggle.focus();
  }

  // ---------- getting it ----------

  const picture = data => [...data.files].find(f => f.type.startsWith('image/'));
  const carries = e => e.dataTransfer && [...e.dataTransfer.types].some(t => t === 'Files' || t === 'text/uri-list');
  const dropping = on => document.body.classList.toggle('dropping', on);
  addEventListener('dragenter', e => { if (carries(e)) { e.preventDefault(); dropping(true); } });
  addEventListener('dragover', e => { if (carries(e)) { e.preventDefault(); e.dataTransfer.dropEffect = 'copy'; } });
  addEventListener('dragleave', e => { if (!e.relatedTarget) dropping(false); });
  addEventListener('drop', e => {
    dropping(false);
    if (!carries(e)) return;
    e.preventDefault();   // or the page would be replaced by the file
    const file = picture(e.dataTransfer);
    if (file) use(file);
    else say(e.dataTransfer.files.length ? 'That isn’t a picture.' : 'That’s a link, not a picture. Copy the picture itself, then press Ctrl+V here.', true);
  });
  addEventListener('paste', e => {
    const file = e.clipboardData && picture(e.clipboardData);
    if (file && !document.querySelector('dialog[open]')) { e.preventDefault(); use(file); }
  });
  const chooser = $('reference-file');
  chooser.addEventListener('change', () => { const [file] = chooser.files; if (file) use(file); chooser.value = ''; });
  $('reference-choose').onclick = $('reference-change').onclick = () => chooser.click();

  // ---------- looking around ----------

  let drag = null;
  box.addEventListener('pointerdown', e => { if (!img.src || e.button || e.target.closest('button')) return; box.setPointerCapture(e.pointerId); drag = [e.clientX, e.clientY]; });
  box.addEventListener('pointermove', e => { if (!drag) return; move(e.clientX - drag[0], e.clientY - drag[1]); drag = [e.clientX, e.clientY]; draw(); });
  for (const end of ['pointerup', 'pointercancel']) box.addEventListener(end, () => { drag = null; });
  box.addEventListener('wheel', e => {
    e.preventDefault(); if (!img.src) return;
    const r = box.getBoundingClientRect(); zoom(Math.exp(-e.deltaY * .0015), e.clientX - r.left - r.width / 2, e.clientY - r.top - r.height / 2);
  }, { passive: false });
  box.addEventListener('dblclick', e => { if (img.src && !e.target.closest('button')) whole(); });
  box.addEventListener('keydown', e => {
    if (e.target !== box || !img.src || e.ctrlKey || e.metaKey || e.altKey) return;
    const d = { ArrowLeft: [40, 0], ArrowRight: [-40, 0], ArrowUp: [0, 40], ArrowDown: [0, -40] }[e.key];
    if (d) { move(...d); draw(); } else if (e.key === '+' || e.key === '=') zoom(1.2); else if (e.key === '-') zoom(1 / 1.2); else if (e.key === '0') whole(); else return;
    e.preventDefault();
  });
  $('reference-fit').onclick = whole; $('reference-remove').onclick = remove;
  $('reference-flip').onclick = () => { at.flip = !at.flip; at.x = -at.x; draw(); };   // the same spot stays in the middle
  toggle.onclick = () => open($('reference').hidden);
  new ResizeObserver(draw).observe(box);

  // ---------- divider ----------

  const share = v => { split = limit(v, .2, .8); main.style.setProperty('--split', split); divider.setAttribute('aria-valuenow', Math.round(split * 100)); };
  divider.addEventListener('pointerdown', e => { if (!e.button) divider.setPointerCapture(e.pointerId); });
  divider.addEventListener('pointermove', e => {
    if (!divider.hasPointerCapture(e.pointerId)) return;
    const left = $('reference').getBoundingClientRect().left, right = document.querySelector('.stage').getBoundingClientRect().right;
    share((e.clientX - left) / (right - left));
  });
  divider.addEventListener('dblclick', () => share(.5));
  divider.addEventListener('keydown', e => { const d = { ArrowLeft: -.03, ArrowRight: .03 }[e.key]; if (d) { share(split + d); e.preventDefault(); } });
}
