// Tests the mask fit check with made-up shapes, so it needs no game files: node tests/fit.mjs
import { MaskShape, measure, stickingOut } from '../src/App/web/fit.js';

let passed = 0, failed = 0;
const check = (name, ok) => { if (ok) passed++; else { failed++; console.log('FAILED: ' + name); } };

/** A ball around the middle of the head. `keep` leaves triangles out, `size` gives the radius in each direction. */
function ball(size, keep = () => true, rows = 24, cols = 36) {
  const points = [], normals = [], order = [];
  for (let i = 0; i <= rows; i++) for (let j = 0; j < cols; j++) {
    const a = i / rows * Math.PI, b = j / cols * 2 * Math.PI, d = [Math.sin(a) * Math.sin(b), -Math.sin(a) * Math.cos(b), Math.cos(a)], r = typeof size === 'number' ? size : size(d);
    points.push(d[0] * r, d[1] * r, .68 + d[2] * r); normals.push(...d);
  }
  const at = (i, j) => i * cols + j % cols, middle = t => [0, 1, 2].map(k => t.reduce((n, v) => n + normals[v * 3 + k], 0) / 3);
  for (let i = 0; i < rows; i++) for (let j = 0; j < cols; j++) for (const t of [[at(i, j), at(i + 1, j), at(i + 1, j + 1)], [at(i, j), at(i + 1, j + 1), at(i, j + 1)]]) if (new Set(t).size === 3 && keep(middle(t))) order.push(...t);
  return { points, normals, order };
}
const mask = (...balls) => new MaskShape({ textures: [], parts: balls.map(({ points, normals, order }) => ({ vertices: points.length / 3, indices: order.length, points: new Float32Array([...points, ...normals]), order, diffuse: -1, kind: 'solid' })) });
function head(size) {
  const { points, normals, order } = ball(size), count = points.length / 3, positions = new Float32Array(points), n = new Float32Array(normals);
  return { mesh: { count, indices: order, weld: Array.from({ length: count }, (_, v) => v), positions: Array(22).fill(positions), normals: Array(22).fill(n), morphs: Array.from({ length: 40 }, () => new Float32Array(count * 3)) }, shape: { positions, normals: n } };
}
const nose = (far, wide = .97) => d => -d[1] > wide ? .09 + far * (-d[1] - wide) / (1 - wide) : .09, front = d => -d[1] > .93;
const plain = head(.09), worst = (m, shape) => { const over = measure(m, plain.mesh, shape, true); return Math.max(0, ...over.map(v => v || 0)) * 1000; };

// A winding check first: with the ball inside out, every result below would be wrong.
check('the test shapes face outwards', mask(ball(.1)).hit(0, 0, .68, 0, -1, 0, 1, 1) < .101 && mask(ball(.1)).hit(0, 0, .68, 0, -1, 0, 1, -1) === Infinity);
check('a face under a mask fits', worst(mask(ball(.1)), plain.shape) === 0);
const long = head(nose(.02)).shape; const out = worst(mask(ball(.1)), long);
check('a long nose sticks out, by about as much as it does', out > 7 && out < 11);
check('a shorter nose sticks out less', worst(mask(ball(.1)), head(nose(.014)).shape) < out - 3);
check('a nose that stays inside fits', worst(mask(ball(.1)), head(nose(.008)).shape) === 0);
const open = ball(.1, d => !front(d));
check('a face in an opening fits', worst(mask(open), long) === 0);
check('a lining behind the opening changes nothing', worst(mask(open, ball(.07)), plain.shape) === 0 && worst(mask(open, ball(.07)), long) === 0);
check('an inner layer under the outside changes nothing', worst(mask(ball(.11), ball(.085)), plain.shape) === 0);
check('the back of the head can stick out too', worst(mask(ball(.1)), head(d => d[1] > .9 ? .105 : .09).shape) > 2);
const cut = mask(ball(.1)); cut.solid = [{ solid: new Uint8Array(1), width: 1, height: 1, least: 128 }];
check('a hole in the texture is a hole', cut.hit(0, 0, .68, 0, -1, 0, 1, 1) === Infinity);
check('a mask without triangles fits everybody', worst(mask({ points: [], normals: [], order: [] }), long) === 0);
const named = stickingOut(plain.mesh, long, measure(mask(ball(.1)), plain.mesh, long, true));
check('the worst part comes first, in millimetres', named.length > 0 && Math.abs(named[0].mm - out) < .01 && named.every((p, i) => !i || p.mm <= named[i - 1].mm));
console.log(`${passed} passed, ${failed} failed`); process.exit(failed ? 1 : 0);
