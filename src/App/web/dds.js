// Reads the .dds files the extractor writes: DXT1, DXT5, 32-bit colour and alpha-only.
export function parseDds(buffer) {
  const view = new DataView(buffer);
  if (view.getUint32(0, true) !== 0x20534444) throw new Error('Not a DDS file');
  const height = view.getUint32(12, true), width = view.getUint32(16, true), levels = Math.max(1, view.getUint32(28, true));
  const fourCC = String.fromCharCode(...new Uint8Array(buffer, 84, 4)), bits = view.getUint32(88, true);
  let at = 128, format;
  if (fourCC === 'DXT1') format = 'dxt1';
  else if (fourCC === 'DXT5') format = 'dxt5';
  else if (fourCC === 'DX10') { at = 148; format = { 71: 'dxt1', 72: 'dxt1', 77: 'dxt5', 78: 'dxt5', 87: 'bgra', 91: 'bgra', 28: 'rgba', 65: 'a8' }[view.getUint32(128, true)]; }
  else if (bits === 32) format = view.getUint32(92, true) === 0xff0000 ? 'bgra' : 'rgba';
  else if (bits === 8) format = 'a8';
  if (!format) throw new Error('Unsupported DDS format');

  const mips = [];
  for (let l = 0, w = width, h = height; l < levels; l++, w = Math.max(1, w >> 1), h = Math.max(1, h >> 1)) {
    const size = format === 'dxt1' ? Math.ceil(w / 4) * Math.ceil(h / 4) * 8 : format === 'dxt5' ? Math.ceil(w / 4) * Math.ceil(h / 4) * 16 : format === 'a8' ? w * h : w * h * 4;
    if (at + size > buffer.byteLength) break;
    mips.push({ width: w, height: h, data: toRgba(new Uint8Array(buffer, at, size), format) });
    at += size;
  }
  return { width, height, mips, compressed: format.startsWith('dxt') ? format : null };
}

function toRgba(data, format) {
  if (format === 'bgra') { const o = new Uint8Array(data); for (let i = 0; i < o.length; i += 4) { o[i] = data[i + 2]; o[i + 2] = data[i]; } return o; }
  if (format === 'a8') { const o = new Uint8Array(data.length * 4); data.forEach((a, i) => { o[i * 4 + 3] = a; }); return o; }   // the GPU reads these as black with alpha
  return data;
}
