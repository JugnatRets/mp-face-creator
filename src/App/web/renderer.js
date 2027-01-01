// Draws the face. First it builds the skin the way the game's skinblend shader does, then it lights the head.
import { buildShape, EYE_RECT, NONE, OVERLAY_DRAW_ORDER, OVERLAYS } from './face.js';
import { parseDds } from './dds.js';
import { MaskShape, measure } from './fit.js';
import { parseGarment } from './garments.js';

const FULLSCREEN = `#version 300 es
out vec2 uv; void main(){ uv = vec2((gl_VertexID<<1)&2, gl_VertexID&2); gl_Position = vec4(uv*2.-1., 0., 1.); }`;
const pass = body => `#version 300 es
precision highp float; in vec2 uv; out vec4 o; uniform sampler2D a, b, c; uniform vec4 p, q; ${body}`;

const PASSES = {
  parents: pass(`void main(){ o = vec4(mix(mix(texture(a,uv).rgb, texture(b,uv).rgb, p.x), texture(c,uv).rgb, p.y), 1.); }`),
  copy: pass(`void main(){ o = vec4(texture(a,uv).rgb, 1.); }`),
  // psPaletteBlend: green picks the brightness step, red fades towards the second colour.
  mask: pass(`void main(){ vec4 t = texture(b,uv);
    vec3 k = mix(texture(c, vec2(t.g, (p.y+.5)/64.)).rgb, texture(c, vec2(t.g, (p.z+.5)/64.)).rgb, t.r);
    o = vec4(mix(texture(a,uv).rgb, k, t.a*p.x), 1.); }`),
  // psOverlay
  grey: pass(`void main(){ vec4 t = texture(b,uv); vec3 s = texture(a,uv).rgb;
    vec3 k = mix(1.-2.*(1.-s)*(1.-t.rgb), 2.*s*t.rgb, vec3(lessThan(s, vec3(.5)))); o = vec4(mix(s, k, t.a*p.x), 1.); }`),
  colour: pass(`void main(){ vec4 t = texture(b,uv); o = vec4(mix(texture(a,uv).rgb, t.rgb, t.a*p.x), 1.); }`),
  // DecorationBlit. The head's texture is 0.6 wide and 0.5 tall in tattoo units. Colours go onto white first, because the game multiplies the skin by them.
  white: pass(`void main(){ o = vec4(1.); }`),
  tattoo: pass(`uniform vec3 tint; void main(){ vec3 s = texture(a,uv).rgb; vec2 d = uv-p.xy; d.x -= round(d.x);   // the left and right edges meet at the back of the head
    d *= vec2(.6,.5);
    vec2 e = vec2(d.x*q.x-d.y*q.y, d.x*q.y+d.y*q.x)/p.zw+.5; vec4 t = texture(b,e);
    if (any(lessThan(e, vec2(0.))) || any(greaterThan(e, vec2(1.)))) t.a = 0.;
    vec3 k = tint.z > 0. ? mix(texture(c, vec2(t.g, (tint.x+.5)/64.)).rgb, texture(c, vec2(t.g, (tint.y+.5)/64.)).rgb, t.r) : t.rgb;
    o = vec4(mix(s, k, t.a), 1.); }`),
  multiply: pass(`void main(){ o = vec4(texture(a,uv).rgb*texture(b,uv).rgb, 1.); }`),
  eye: pass(`void main(){ vec3 s = texture(a,uv).rgb; vec2 e = (uv-p.xy)/p.zw;
    if (all(greaterThan(e, vec2(0.))) && all(lessThan(e, vec2(1.)))) { vec4 t = textureLod(b, (q.xy + clamp(e, .008, .992))/vec2(8.,4.), 0.); s = mix(s, t.rgb, t.a); }
    o = vec4(s, 1.); }`),
  // psReorientedNormalBlend
  normal: pass(`void main(){ vec3 u = mix(vec3(0.,0.,1.), texture(b,uv).rgb*vec3(-2.,-2.,2.)+vec3(1.,1.,-1.), p.x);
    vec3 t = vec3(texture(a,uv).xy*2.-1., 2.); vec3 r = t*dot(t,u)/t.z - u; o = vec4(normalize(r)*.5+.5, 1.); }`),
  // psSpecBlend, faded by opacity and by how solid the overlay is. A plain on/off test shows the blocky edge of the compressed texture.
  spec: pass(`void main(){ vec3 s = texture(a,uv).rgb, t = texture(b,uv).rgb; float w = dot(t,t) > 0. ? p.x*smoothstep(0., .3, texture(c,uv).a) : 0.;
    o = vec4(mix(s, vec3(t.xy, s.z), w), 1.); }`),
};

const HEAD_VS = `#version 300 es
layout(location=0) in vec3 position; layout(location=1) in vec3 normal; layout(location=2) in vec2 texcoord; layout(location=3) in float beyond;
uniform mat4 view, projection; out vec3 P, N; out vec2 uv; out float height, over;
void main(){ over = beyond; vec4 v = view*vec4(position,1.); P = v.xyz; N = mat3(view)*normal; uv = texcoord; height = position.z; gl_Position = projection*v; }`;
const HEAD_FS = `#version 300 es
precision highp float; in vec3 P, N; in vec2 uv; in float height, over; out vec4 o;
uniform sampler2D skin, bump, spec; uniform vec3 key; uniform vec4 eyeRect; uniform bool mark;
vec3 bend(vec3 n, vec3 m){                      // tangent space from screen derivatives
  vec3 dx = dFdx(P), dy = dFdy(P); vec2 ux = dFdx(uv), uy = dFdy(uv);
  vec3 px = cross(dy, n), py = cross(n, dx); vec3 T = px*ux.x + py*uy.x, B = px*ux.y + py*uy.y;
  float s = inversesqrt(max(max(dot(T,T), dot(B,B)), 1e-20)); return normalize(mat3(T*s, B*s, n)*m); }
float shine(vec3 n, vec3 l, vec3 v, float power){ vec3 h = normalize(l+v); return pow(max(dot(n,h),0.), power)*(power+8.)*.0398*max(dot(n,l),0.); }
void main(){
  vec3 base = pow(texture(skin,uv).rgb, vec3(2.2)), n0 = normalize(N), v = normalize(-P);
  vec2 e = (uv-eyeRect.xy)/eyeRect.zw; bool eye = all(greaterThan(e,vec2(0.))) && all(lessThan(e,vec2(1.)));
  vec3 m = texture(bump,uv).rgb*2.-1.; m.z = sqrt(max(1.-dot(m.xy,m.xy), .05));
  vec3 n = eye ? n0 : bend(n0, m); vec2 sp = texture(spec,uv,2.5).rg;   // softened: the map has a dot for every pore, and sharp dots look like freckles
  vec3 k = normalize(key), fill = normalize(vec3(-k.x*1.2, .1, .75)), rim = normalize(vec3(-k.x*.8, .5, -.9));
  vec3 w = eye ? vec3(.2) : vec3(.38,.2,.14);   // red light travels furthest through skin
  #define LIT(l) clamp((dot(n,l)+w)/(1.+w), 0., 1.)
  vec3 light = vec3(1.,.965,.92)*1.12*LIT(k) + vec3(.62,.74,.9)*.3*LIT(fill) + mix(vec3(.13,.115,.11), vec3(.25,.27,.31), n.y*.5+.5);
  vec3 c = base*light;
  float gloss = eye ? 90. : mix(10., 44., sp.g), amount = eye ? .1 : .16*sp.r + .012;
  c += vec3(1.,.97,.93)*amount*shine(n,k,v,gloss) + vec3(.7,.8,1.)*amount*.4*shine(n,fill,v,gloss);
  c += vec3(.75,.85,1.)*.16*pow(1.-max(dot(n0,v),0.), 3.)*max(dot(n0,rim)+.25,0.);
  if (mark) c = mix(c, vec3(1.,.02,.1)*(.35+.65*max(dot(n0,v),0.)), .88*smoothstep(-.15*fwidth(over), .15*fwidth(over)+1e-6, over));   // what sticks out of the mask
  float fade = smoothstep(.503, .56, height);   // the mesh ends at the collar; let it fade instead of cutting off
  o = vec4(pow(clamp(c,0.,1.), vec3(1./2.2))*fade, fade); }`;

const HAIR_VS = `#version 300 es
layout(location=0) in vec3 position; layout(location=1) in vec3 normal; layout(location=2) in vec2 coord;
uniform mat4 projection, view; out vec3 P, N; out vec2 uv; out float height;
void main(){ vec4 p = view*vec4(position,1.); P = p.xyz; N = mat3(view)*normal; uv = coord; height = position.z; gl_Position = projection*p; }`;

// The game cuts hair out at half opacity. `soft` draws the finer edges in a second pass, blended over what is already there.
const HAIR_FS = `#version 300 es
precision highp float; in vec3 P, N; in vec2 uv; in float height; out vec4 o;
uniform sampler2D diffuse, bump, palette; uniform vec3 key; uniform vec2 tint, fade; uniform float bumpiness, bias; uniform bool mask, soft; uniform int kind;
float strand(vec3 t, vec3 l, vec3 v, float power){ float d = dot(t, normalize(l+v)); return pow(sqrt(max(1.-d*d, 0.)), power); }
void main(){
  vec4 t = texture(diffuse,uv); float a = t.a*clamp(1.+bias, 0., 1.);
  float solid = kind == 1 ? .98 : .5;   // 0 = solid, 1 = blended, 2 = cut out
  if (kind == 0 ? soft : soft ? a >= solid || a < (kind == 1 ? .01 : .06) : a < solid) discard;
  // psPaletteBlend, as on brows and beards. Painted hair keeps its own colours.
  vec3 c = mask ? mix(texture(palette, vec2(t.g, (tint.x+.5)/64.)).rgb, texture(palette, vec2(t.g, (tint.y+.5)/64.)).rgb, t.r) : t.rgb;
  c = pow(c, vec3(2.2));
  vec3 n = normalize(N), v = normalize(-P), dx = dFdx(P), dy = dFdy(P); vec2 ux = dFdx(uv), uy = dFdy(uv);
  vec3 px = cross(dy, n), py = cross(n, dx), T = px*ux.x + py*uy.x, B = px*ux.y + py*uy.y;
  float s = inversesqrt(max(max(dot(T,T), dot(B,B)), 1e-20)); T *= s; B *= s;
  vec2 m = (texture(bump,uv).rg*2.-1.)*bumpiness; n = normalize(n + (T*m.x + B*m.y)*.7);
  vec3 along = normalize(B + n*(t.g-.35)*.5 + 1e-5);   // strands run down the texture
  vec3 k = normalize(key), fill = normalize(vec3(-k.x*1.2, .1, .75)), rim = normalize(vec3(-k.x*.8, .5, -.9));
  #define LIT(l) clamp((dot(n,l)+.35)/1.35, 0., 1.)
  vec3 light = vec3(1.,.965,.92)*1.12*LIT(k) + vec3(.62,.74,.9)*.3*LIT(fill) + mix(vec3(.1,.09,.085), vec3(.25,.27,.31), n.y*.5+.5);
  vec3 r = c*light;
  float gleam = clamp(t.g*1.6, 0., 1.);   // white shine only on the light strands. Spread evenly it turns dark hair grey, which it isn't in the game.
  r += (vec3(1.,.97,.93)*.05*gleam + c*.5)*strand(along,k,v,40.)*LIT(k)*.5 + c*.35*strand(along,k,v,10.)*LIT(k) + vec3(.7,.8,1.)*.018*gleam*strand(along,fill,v,24.)*LIT(fill);
  r += vec3(.75,.85,1.)*.05*gleam*pow(1.-abs(dot(n,v)), 3.)*max(dot(n,rim)+.4, 0.);
  float f = smoothstep(fade.x, fade.y, height)*(!soft ? 1. : kind == 1 ? a : smoothstep(.06, .5, a));
  o = vec4(pow(clamp(r,0.,1.), vec3(1./2.2))*f, f); }`;

// Cloth, leather, rubber and plastic: whatever the mask's own textures say.
const MASK_FS = `#version 300 es
precision highp float; in vec3 P, N; in vec2 uv; in float height; out vec4 o;
uniform sampler2D diffuse, bump, spec; uniform vec3 key; uniform vec2 fade, shine; uniform float bumpiness, bias; uniform bool soft; uniform int kind;
float gleam(vec3 n, vec3 l, vec3 v, float power){ vec3 h = normalize(l+v); return pow(max(dot(n,h),0.), power)*(power+8.)*.0398*max(dot(n,l),0.); }
void main(){
  vec4 t = texture(diffuse,uv); float a = t.a*clamp(1.+bias, 0., 1.), solid = kind == 1 ? .98 : .5;   // the same three kinds as hair
  if (kind == 0 ? soft : soft ? a >= solid || a < (kind == 1 ? .01 : .06) : a < solid) discard;
  vec3 c = pow(t.rgb, vec3(2.2)), n = normalize(N), v = normalize(-P), dx = dFdx(P), dy = dFdy(P); vec2 ux = dFdx(uv), uy = dFdy(uv);
  vec3 px = cross(dy, n), py = cross(n, dx), T = px*ux.x + py*uy.x, B = px*ux.y + py*uy.y;
  float s = inversesqrt(max(max(dot(T,T), dot(B,B)), 1e-20)); vec2 m = (texture(bump,uv).rg*2.-1.)*bumpiness; n = normalize(n + (T*m.x + B*m.y)*s);
  vec3 k = normalize(key), fill = normalize(vec3(-k.x*1.2, .1, .75)), rim = normalize(vec3(-k.x*.8, .5, -.9));
  #define LIT(l) clamp((dot(n,l)+.12)/1.12, 0., 1.)
  vec3 light = vec3(1.,.965,.92)*1.12*LIT(k) + vec3(.62,.74,.9)*.3*LIT(fill) + mix(vec3(.12,.11,.105), vec3(.25,.27,.31), n.y*.5+.5);
  vec2 sp = texture(spec,uv).rg; float power = clamp(shine.x*sp.g, 6., 120.), amount = .22*min(shine.y,1.)*sp.r*sp.r + .006;
  vec3 r = c*light + vec3(1.,.97,.93)*amount*gleam(n,k,v,power) + vec3(.7,.8,1.)*amount*.4*gleam(n,fill,v,power) + vec3(.75,.85,1.)*.05*pow(1.-max(dot(n,v),0.), 3.)*max(dot(n,rim)+.3, 0.);
  float f = smoothstep(fade.x, fade.y, height)*(!soft ? 1. : kind == 1 ? a : smoothstep(.06, .5, a));
  o = vec4(pow(clamp(r,0.,1.), vec3(1./2.2))*f, f); }`;

export class Renderer {
  constructor(canvas, manifest, mesh, skinSize = 1024) {
    this.size = skinSize;
    this.canvas = canvas; this.manifest = manifest; this.mesh = mesh;
    const gl = this.gl = canvas.getContext('webgl2', { antialias: true, alpha: true, premultipliedAlpha: true });
    if (!gl) throw new Error('This computer’s graphics driver doesn’t offer WebGL 2, which the preview needs.');
    this.s3tc = gl.getExtension('WEBGL_compressed_texture_s3tc');
    if (!this.s3tc) throw new Error('This computer’s graphics driver can’t read the game’s texture format (S3TC).');
    this.aniso = gl.getExtension('EXT_texture_filter_anisotropic');
    this.programs = {};
    for (const [name, fs] of Object.entries(PASSES)) this.programs[name] = this.program(FULLSCREEN, fs);
    this.head = this.program(HEAD_VS, HEAD_FS);
    this.garmentPrograms = { hair: this.program(HAIR_VS, HAIR_FS), mask: this.program(HAIR_VS, MASK_FS) };
    this.garments = new Map(); this.hair = this.mask = null; this.wanted = {}; this.worn = {}; this.sex = {};   // `wanted` may still be loading, `worn` is on screen
    this.textures = new Map(); this.skin = this.target(); this.bump = this.target(); this.spec = this.target();
    this.empty = gl.createVertexArray(); this.vao = gl.createVertexArray();
    gl.bindVertexArray(this.vao);
    this.buffers = [0, 1].map(i => { const b = gl.createBuffer(); gl.bindBuffer(gl.ARRAY_BUFFER, b); gl.bufferData(gl.ARRAY_BUFFER, mesh.count * 12, gl.DYNAMIC_DRAW); gl.enableVertexAttribArray(i); gl.vertexAttribPointer(i, 3, gl.FLOAT, false, 0, 0); return b; });
    gl.bindBuffer(gl.ARRAY_BUFFER, gl.createBuffer()); gl.bufferData(gl.ARRAY_BUFFER, mesh.uvs, gl.STATIC_DRAW); gl.enableVertexAttribArray(2); gl.vertexAttribPointer(2, 2, gl.FLOAT, false, 0, 0);
    this.beyond = gl.createBuffer(); gl.bindBuffer(gl.ARRAY_BUFFER, this.beyond); gl.bufferData(gl.ARRAY_BUFFER, mesh.count * 4, gl.DYNAMIC_DRAW); gl.enableVertexAttribArray(3); gl.vertexAttribPointer(3, 1, gl.FLOAT, false, 0, 0);
    gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, gl.createBuffer()); gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, mesh.indices, gl.STATIC_DRAW);
    gl.bindVertexArray(null);
    this.camera = { yaw: 0, pitch: 0, zoom: 1 }; this.light = { yaw: -0.6, pitch: 0.55 }; this.ready = false; this.turn = 0;
    new ResizeObserver(() => this.draw()).observe(canvas);
  }

  program(vs, fs) {
    const gl = this.gl, id = gl.createProgram();
    for (const [type, source] of [[gl.VERTEX_SHADER, vs], [gl.FRAGMENT_SHADER, fs]]) {
      const s = gl.createShader(type); gl.shaderSource(s, source); gl.compileShader(s);
      if (!gl.getShaderParameter(s, gl.COMPILE_STATUS)) throw new Error(gl.getShaderInfoLog(s));
      gl.attachShader(id, s);
    }
    gl.linkProgram(id);
    if (!gl.getProgramParameter(id, gl.LINK_STATUS)) throw new Error(gl.getProgramInfoLog(id));
    const at = {};
    for (let i = 0; i < gl.getProgramParameter(id, gl.ACTIVE_UNIFORMS); i++) { const { name } = gl.getActiveUniform(id, i); at[name] = gl.getUniformLocation(id, name); }
    return { id, at };
  }

  /** Two textures drawn back and forth, so each step can read the one before it. */
  target() {
    const gl = this.gl;
    const make = () => {
      const texture = gl.createTexture(); gl.bindTexture(gl.TEXTURE_2D, texture);
      gl.texStorage2D(gl.TEXTURE_2D, Math.log2(this.size) + 1, gl.RGBA8, this.size, this.size);
      gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR);
      if (this.aniso) gl.texParameterf(gl.TEXTURE_2D, this.aniso.TEXTURE_MAX_ANISOTROPY_EXT, 8);
      const fbo = gl.createFramebuffer(); gl.bindFramebuffer(gl.FRAMEBUFFER, fbo);
      gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_2D, texture, 0);
      return { texture, fbo };
    };
    return { front: make(), back: make() };
  }

  texture(name) {
    if (!this.textures.has(name)) this.textures.set(name, this.load(name));
    return this.textures.get(name);
  }

  async load(name) {
    const pack = name.startsWith('heads/'), reply = await fetch(pack ? `/${name}` : /^(makeup|tattoo)\//.test(name) ? `/${name}.dds` : `/cache/tex/${name}.dds`);
    if (!reply.ok && pack && name.includes('_normal.dds')) return this.texture('normal_00');   // some add-on heads have no surface detail of their own
    if (!reply.ok) throw new Error((await reply.json().catch(() => null))?.error ?? `Missing texture ${name}`);
    return this.upload(await reply.arrayBuffer(), name.endsWith('_tint'));
  }

  upload(buffer, point = false, wrap = this.gl.CLAMP_TO_EDGE) {
    const dds = parseDds(buffer), gl = this.gl, texture = gl.createTexture(), shrink = !point && !dds.compressed && dds.mips.length === 1 && dds.width > 4;
    gl.bindTexture(gl.TEXTURE_2D, texture);
    dds.mips.forEach((m, l) => {
      if (dds.compressed) gl.compressedTexImage2D(gl.TEXTURE_2D, l, dds.compressed === 'dxt1' ? this.s3tc.COMPRESSED_RGBA_S3TC_DXT1_EXT : this.s3tc.COMPRESSED_RGBA_S3TC_DXT5_EXT, m.width, m.height, 0, m.data);
      else gl.texImage2D(gl.TEXTURE_2D, l, gl.RGBA8, m.width, m.height, 0, gl.RGBA, gl.UNSIGNED_BYTE, m.data);
    });
    if (shrink) gl.generateMipmap(gl.TEXTURE_2D); else gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAX_LEVEL, dds.mips.length - 1);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, point ? gl.NEAREST : shrink || dds.mips.length > 1 ? gl.LINEAR_MIPMAP_LINEAR : gl.LINEAR);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, point ? gl.NEAREST : gl.LINEAR);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, wrap); gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, wrap);
    if (this.aniso && !point) gl.texParameterf(gl.TEXTURE_2D, this.aniso.TEXTURE_MAX_ANISOTROPY_EXT, 4);
    return { texture, dds };
  }

  /** Loads a hairstyle or a mask. The last few stay in memory, so going back to one is instant. */
  loadGarment(url) {
    if (!this.garments.has(url)) {
      this.garments.set(url, this.readGarment(url)); this.garments.get(url).catch(() => this.garments.delete(url));
      for (const old of this.garments.keys()) { if (this.garments.size <= 8) break; if (old !== url && !Object.values(this.worn).includes(old)) this.dropGarment(old); }
    }
    return this.garments.get(url);
  }

  async readGarment(url) {
    const reply = await fetch(url);
    if (!reply.ok) throw new Error((await reply.json().catch(() => ({}))).error ?? 'That style couldn’t be read.');
    const read = parseGarment(await reply.arrayBuffer()), { parts, textures } = read, gl = this.gl, buffers = [];
    const loaded = textures.map(t => ({ mask: t.mask, texture: this.upload(t.dds, false, gl.REPEAT).texture }));
    const buffer = (target, data) => { const b = gl.createBuffer(); buffers.push(b); gl.bindBuffer(target, b); gl.bufferData(target, data, gl.STATIC_DRAW); };
    const drawn = parts.map(p => {
      const vao = gl.createVertexArray(); gl.bindVertexArray(vao); buffer(gl.ARRAY_BUFFER, p.points);
      [[3, 0], [3, 12], [2, 24]].forEach(([size, at], i) => { gl.enableVertexAttribArray(i); gl.vertexAttribPointer(i, size, gl.FLOAT, false, 0, at * p.vertices); });
      buffer(gl.ELEMENT_ARRAY_BUFFER, p.order); gl.bindVertexArray(null);
      return { vao, count: p.indices, diffuse: loaded[p.diffuse], bump: loaded[p.bump], spec: loaded[p.spec], shine: [p.gloss, p.shine], bias: Math.min(0, p.bias), bumpiness: p.bumpiness, kind: { solid: 0, blend: 1 }[p.kind] ?? 2 };
    }).filter(p => p.diffuse);
    let shape;
    return { parts: drawn, get shape() { return shape ??= new MaskShape(read); }, free: () => { buffers.forEach(b => gl.deleteBuffer(b)); drawn.forEach(p => gl.deleteVertexArray(p.vao)); loaded.forEach(t => gl.deleteTexture(t.texture)); } };
  }

  dropGarment(url) { this.garments.get(url)?.then(g => g.free(), () => {}); this.garments.delete(url); }

  /** Reads a texture back as a canvas, for use in the page. */
  async image(name) {
    const { texture, dds } = await this.texture(name), gl = this.gl, { width, height } = dds, fbo = gl.createFramebuffer(), px = new Uint8ClampedArray(width * height * 4);
    gl.bindFramebuffer(gl.FRAMEBUFFER, fbo);
    // Compressed textures can't be read directly, so draw this one into a plain one first.
    const plain = gl.createTexture(); gl.bindTexture(gl.TEXTURE_2D, plain); gl.texStorage2D(gl.TEXTURE_2D, 1, gl.RGBA8, width, height);
    gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_2D, plain, 0);
    const { id, at } = this.programs.copy; gl.useProgram(id); gl.viewport(0, 0, width, height); gl.disable(gl.DEPTH_TEST); gl.disable(gl.BLEND);
    gl.activeTexture(gl.TEXTURE0); gl.bindTexture(gl.TEXTURE_2D, texture); gl.uniform1i(at.a, 0); gl.bindVertexArray(this.empty); gl.drawArrays(gl.TRIANGLES, 0, 3);
    gl.readPixels(0, 0, width, height, gl.RGBA, gl.UNSIGNED_BYTE, px); gl.deleteFramebuffer(fbo); gl.deleteTexture(plain);
    const out = document.createElement('canvas'); out.width = width; out.height = height; out.getContext('2d').putImageData(new ImageData(px, width, height), 0, 0);
    return out;
  }

  run(target, name, inputs, p = [0, 0, 0, 0], q = [0, 0, 0, 0], tint) {
    const gl = this.gl, { id, at } = this.programs[name];
    gl.useProgram(id); gl.bindFramebuffer(gl.FRAMEBUFFER, target.back.fbo); gl.viewport(0, 0, this.size, this.size);
    gl.disable(gl.DEPTH_TEST); gl.disable(gl.BLEND);
    inputs.forEach((t, i) => { gl.activeTexture(gl.TEXTURE0 + i); gl.bindTexture(gl.TEXTURE_2D, t); const u = at['abc'[i]]; if (u) gl.uniform1i(u, i); });
    if (at.p) gl.uniform4fv(at.p, p); if (at.q) gl.uniform4fv(at.q, q); if (at.tint && tint) gl.uniform3fv(at.tint, tint);
    gl.bindVertexArray(this.empty); gl.drawArrays(gl.TRIANGLES, 0, 3);
    [target.front, target.back] = [target.back, target.front];
  }

  /** Updates the picture. Shape changes show at once; skin changes wait until their textures are loaded, keeping the old skin until then. */
  async show(face, mask = null) {
    this.setShape(face); this.wear('mask', mask, face.male);
    const hair = this.mesh.hair.url(face.style ?? 0, face.styleTexture ?? 0, face.male);
    this.tint = [face.hair, face.hairStreaks]; this.wear('hair', hair, face.male);
    const turn = ++this.turn, { skins, bumps } = this.sources(face), tattoos = this.mesh.tattoos.sort(face).head;
    const skinKey = JSON.stringify([skins, bumps, face.skinMix, face.shapeMix, face.thirdMix, face.eye, face.overlays, tattoos.map(t => t.file), tattoos.some(t => t.tint) && this.tint]);
    if (skinKey !== this.skinKey) {
      const textures = await this.gather(face);
      if (turn !== this.turn) return;
      this.compose(face, textures); this.skinKey = skinKey;
    }
    this.ready = true; this.draw();
  }

  /** Switches to another hairstyle or mask once it is loaded, keeping the old one until then. `kind` is 'hair' or 'mask'. */
  async wear(kind, url, male) {
    if (url === this.wanted[kind]) return;
    const put = (garment, from) => { this[kind] = garment; this.worn[kind] = from; if (kind === 'mask') this.checkFit(); this.draw(); };
    this.wanted[kind] = url;
    if (!url || male !== this.sex[kind]) put(null, null);
    this.sex[kind] = male;
    if (!url) return;
    try { const garment = await this.loadGarment(url); if (url === this.wanted[kind]) put(garment, url); }
    catch (e) { if (url === this.wanted[kind]) { this.wanted[kind] = null; put(null, null); this.onProblem?.(kind, e.message); } }
  }

  /** Works out where the face sticks out of the mask, for the red marks and for `onFit`. */
  checkFit() {
    const { gl, shape, mask } = this; if (!shape) return;
    this.fit = null;
    if (mask) {
      const out = this.fit = measure(mask.shape, this.mesh, shape, this.sex.mask), marks = new Float32Array(out.length);
      for (let v = 0; v < out.length; v++) marks[v] = Number.isNaN(out[v]) ? -.004 : Math.min(.004, Math.max(-.004, out[v]));
      gl.bindBuffer(gl.ARRAY_BUFFER, this.beyond); gl.bufferSubData(gl.ARRAY_BUFFER, 0, marks);
    }
    this.onFit?.(this.fit);
  }

  setShape(face) {
    const gl = this.gl, shape = this.shape = buildShape(this.mesh, face);
    [shape.positions, shape.normals].forEach((data, i) => { gl.bindBuffer(gl.ARRAY_BUFFER, this.buffers[i]); gl.bufferSubData(gl.ARRAY_BUFFER, 0, data); });
    if (this.mask) this.checkFit();
  }

  /** Frees a texture that won't be needed again soon. */
  forget(name) { const texture = this.textures.get(name); this.textures.delete(name); texture?.then(t => this.gl.deleteTexture(t.texture), () => {}); }

  /** Call after the packs' lists changed: the same number may now be another texture. */
  relist() {
    for (const name of [...this.textures.keys()]) if (/^(makeup|tattoo)\//.test(name)) this.forget(name);
    this.skinKey = null;
  }

  /** Overlays to draw, in order, with the manifest entry for each. */
  layers(face) {
    return OVERLAY_DRAW_ORDER.map(k => ({ k, value: face.overlays[k], item: this.manifest.overlays[k].items[face.overlays[k].index] }))
      .filter(l => l.value.index !== NONE && l.value.opacity > 0 && l.item?.kind);
  }

  /** The texture names of the three skins and the three surface maps this face mixes. */
  sources(face) { const { heads } = this.mesh; return { skins: face.skin.map(id => heads.skin(id, face.male)), bumps: face.shape.map(id => heads.shape(id, face.male).bump) }; }

  async gather(face) {
    const { skins, bumps } = this.sources(face), names = new Set(['eyes', 'spec', 'hair_tint', 'makeup_tint', ...skins, ...bumps]);
    for (const { item } of this.layers(face)) { names.add(item.name); if (item.normal) names.add(item.name + '_n'); if (item.spec) names.add(item.name + '_s'); }
    for (const t of this.mesh.tattoos.sort(face).head) names.add(t.file);
    const list = [...names];
    return Object.fromEntries((await Promise.all(list.map(n => this.texture(n)))).map((t, i) => [list[i], t.texture]));
  }

  compose(face, t) {
    const gl = this.gl, { skins, bumps } = this.sources(face); this.palette = t.hair_tint;
    this.run(this.skin, 'parents', skins.map(s => t[s]), [face.skinMix, face.thirdMix, 0, 0]);
    this.run(this.bump, 'parents', bumps.map(s => t[s]), [face.shapeMix, face.thirdMix, 0, 0]);
    this.run(this.spec, 'copy', [t.spec]);
    for (const { k, value, item } of this.layers(face)) {
      const colour = v => Math.min(63, Math.max(0, v)), palette = OVERLAYS[k].tint === 'makeup' ? t.makeup_tint : t.hair_tint;
      this.run(this.skin, item.kind, [this.skin.front.texture, t[item.name], palette], [value.opacity, colour(value.colour), colour(value.colour2), 0]);
      if (item.normal) this.run(this.bump, 'normal', [this.bump.front.texture, t[item.name + '_n']], [value.opacity, 0, 0, 0]);
      if (item.spec) this.run(this.spec, 'spec', [this.spec.front.texture, t[item.name + '_s'], t[item.name]], [value.opacity, 0, 0, 0]);
    }
    this.tattoo(face, t);
    if (face.eye >= 0 && face.eye < 32) this.run(this.skin, 'eye', [this.skin.front.texture, t.eyes], EYE_RECT, [face.eye % 8, face.eye >> 3, 0, 0]);
    for (const target of [this.skin, this.bump, this.spec]) {
      gl.activeTexture(gl.TEXTURE0); gl.bindTexture(gl.TEXTURE_2D, target.front.texture); gl.generateMipmap(gl.TEXTURE_2D);
      gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR_MIPMAP_LINEAR);
      gl.bindTexture(gl.TEXTURE_2D, target.back.texture); gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR);
    }
  }

  /** Tattoos cover each other like paint, and what is left darkens the skin like ink. */
  tattoo(face, t) {
    const { head } = this.mesh.tattoos.sort(face), colour = v => Math.min(63, Math.max(0, v ?? 0));
    if (!head.length) return;
    this.ink ??= this.target(); this.run(this.ink, 'white', []);
    for (const { file, x, y, width, height, degrees, tint } of head) {
      const turn = degrees * Math.PI / 180;
      this.run(this.ink, 'tattoo', [this.ink.front.texture, t[file], t.hair_tint], [x, 1 - y, width, height], [Math.cos(turn), Math.sin(turn), 0, 0], [colour(face.hair), colour(face.hairStreaks), tint ? 1 : 0]);
    }
    this.run(this.skin, 'multiply', [this.skin.front.texture, this.ink.front.texture]);
  }

  draw() {
    if (!this.ready || this.queued) return;
    this.queued = true;
    requestAnimationFrame(() => {
      this.queued = false;
      const scale = Math.min(2, devicePixelRatio || 1), w = Math.round(this.canvas.clientWidth * scale), h = Math.round(this.canvas.clientHeight * scale);
      if (!w || !h) return;
      if (this.canvas.width !== w || this.canvas.height !== h) { this.canvas.width = w; this.canvas.height = h; }
      this.paint(null, w, h, this.camera);
    });
  }

  paint(fbo, w, h, camera) {
    const gl = this.gl, { id, at } = this.head;
    gl.bindFramebuffer(gl.FRAMEBUFFER, fbo); gl.viewport(0, 0, w, h); gl.clearColor(0, 0, 0, 0); gl.clearDepth(1); gl.enable(gl.DEPTH_TEST); gl.disable(gl.BLEND);
    gl.clear(gl.COLOR_BUFFER_BIT | gl.DEPTH_BUFFER_BIT);
    gl.useProgram(id);
    // Portrait lens: a long way off with a narrow view. Tall windows zoom out so the ears stay in frame.
    const distance = 1.5 / camera.zoom, f = 7.4 * Math.min(1, w / h / 0.72), near = 0.05, far = 10;
    const projection = [f * h / w, 0, 0, 0, 0, f, 0, 0, 0, 0, (far + near) / (near - far), -1, 0, 0, 2 * far * near / (near - far), 0];
    const view = viewMatrix(camera.yaw, camera.pitch, distance, [0, -0.045, 0.672 + (camera.lift || 0)]);
    gl.uniformMatrix4fv(at.projection, false, projection); gl.uniformMatrix4fv(at.view, false, view);
    const l = this.light; gl.uniform3f(at.key, Math.sin(l.yaw) * Math.cos(l.pitch), Math.sin(l.pitch), Math.cos(l.yaw) * Math.cos(l.pitch));
    gl.uniform4fv(at.eyeRect, EYE_RECT); gl.uniform1i(at.mark, !!this.fit && !this.unmarked && !this.barefaced);
    [['skin', this.skin], ['bump', this.bump], ['spec', this.spec]].forEach(([name, target], i) => { gl.activeTexture(gl.TEXTURE0 + i); gl.bindTexture(gl.TEXTURE_2D, target.front.texture); gl.uniform1i(at[name], i); });
    gl.bindVertexArray(this.vao); gl.drawElements(gl.TRIANGLES, this.mesh.indices.length, gl.UNSIGNED_SHORT, 0); gl.bindVertexArray(null);
    this.paintGarments(projection, view);
  }

  /** Everything solid first, then the see-through edges and glass over it. */
  paintGarments(projection, view) {
    const gl = this.gl, l = this.light, flat = this.flat(), colour = v => Math.min(63, Math.max(0, v ?? 0)), bind = (slot, texture) => { gl.activeTexture(gl.TEXTURE0 + slot); gl.bindTexture(gl.TEXTURE_2D, texture); };
    const worn = [!this.bald && this.palette && ['hair', this.hair], !this.barefaced && ['mask', this.mask]].filter(w => w && w[1]);
    gl.enable(gl.CULL_FACE);   // like the game: what shows from both sides is in the mesh twice
    for (const soft of [false, true]) for (const [kind, garment] of worn) {
      const { id, at } = this.garmentPrograms[kind];
      gl.useProgram(id); gl.uniformMatrix4fv(at.projection, false, projection); gl.uniformMatrix4fv(at.view, false, view);
      gl.uniform3f(at.key, Math.sin(l.yaw) * Math.cos(l.pitch), Math.sin(l.pitch), Math.cos(l.yaw) * Math.cos(l.pitch)); gl.uniform2f(at.fade, .4, .5);
      gl.uniform1i(at.diffuse, 0); gl.uniform1i(at.bump, 1);
      if (kind === 'hair') { gl.uniform2f(at.tint, colour(this.tint?.[0]), colour(this.tint?.[1])); gl.uniform1i(at.palette, 2); bind(2, this.palette); } else gl.uniform1i(at.spec, 2);
      gl.uniform1i(at.soft, soft); gl.depthMask(!soft);
      if (soft) { gl.enable(gl.BLEND); gl.blendFunc(gl.ONE, gl.ONE_MINUS_SRC_ALPHA); }
      for (const p of garment.parts) {
        bind(0, p.diffuse.texture); bind(1, p.bump?.texture ?? flat); gl.uniform1i(at.kind, p.kind); gl.uniform1f(at.bias, p.bias); gl.uniform1f(at.bumpiness, p.bumpiness);
        if (kind === 'hair') gl.uniform1i(at.mask, p.diffuse.mask); else { bind(2, p.spec?.texture ?? flat); gl.uniform2fv(at.shine, p.spec ? p.shine : [60, .1]); }
        gl.bindVertexArray(p.vao); gl.drawElements(gl.TRIANGLES, p.count, gl.UNSIGNED_SHORT, 0);
      }
    }
    gl.bindVertexArray(null); gl.depthMask(true); gl.disable(gl.BLEND); gl.disable(gl.CULL_FACE);
  }

  /** A surface map without any bumps. */
  flat() {
    const gl = this.gl;
    if (!this.plain) { this.plain = gl.createTexture(); gl.bindTexture(gl.TEXTURE_2D, this.plain); gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA8, 1, 1, 0, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array([128, 128, 255, 255])); gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.NEAREST); }
    return this.plain;
  }

  /** Draws a face off screen and returns it as a canvas. Overwrites the current face, so use a renderer made for this. */
  async picture(face, size, view = { yaw: -0.32, pitch: 0.02, zoom: 1.75, lift: 0.022 }) {
    const key = JSON.stringify(face), textures = key === this.pictured ? null : await this.gather(face), gl = this.gl, big = size * 2;
    if (!this.small || this.small.size !== big) {
      const fbo = gl.createFramebuffer(), colour = gl.createRenderbuffer(), depth = gl.createRenderbuffer();
      gl.bindFramebuffer(gl.FRAMEBUFFER, fbo);
      gl.bindRenderbuffer(gl.RENDERBUFFER, colour); gl.renderbufferStorage(gl.RENDERBUFFER, gl.RGBA8, big, big); gl.framebufferRenderbuffer(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.RENDERBUFFER, colour);
      gl.bindRenderbuffer(gl.RENDERBUFFER, depth); gl.renderbufferStorage(gl.RENDERBUFFER, gl.DEPTH_COMPONENT24, big, big); gl.framebufferRenderbuffer(gl.FRAMEBUFFER, gl.DEPTH_ATTACHMENT, gl.RENDERBUFFER, depth);
      this.small = { fbo, size: big };
    }
    if (textures) { this.setShape(face); this.compose(face, textures); this.pictured = key; }
    this.paint(this.small.fbo, big, big, view);
    const px = new Uint8ClampedArray(big * big * 4); gl.readPixels(0, 0, big, big, gl.RGBA, gl.UNSIGNED_BYTE, px);
    const raw = new OffscreenCanvas(big, big), rows = new ImageData(big, big);
    for (let y = 0; y < big; y++) rows.data.set(px.subarray(y * big * 4, (y + 1) * big * 4), (big - 1 - y) * big * 4);
    raw.getContext('2d').putImageData(rows, 0, 0);
    const out = document.createElement('canvas'); out.width = out.height = size;
    const ctx = out.getContext('2d'); ctx.imageSmoothingQuality = 'high'; ctx.drawImage(raw, 0, 0, size, size);
    return out;
  }
}

/** Frees the graphics memory of a renderer that is no longer needed. */
export const release = renderer => renderer.gl.getExtension('WEBGL_lose_context')?.loseContext();

/** Orbit around `target`. The game's heads are z-up and look towards -y. */
function viewMatrix(yaw, pitch, distance, target) {
  const cy = Math.cos(yaw), sy = Math.sin(yaw), cp = Math.cos(pitch), sp = Math.sin(pitch);
  const back = [sy * cp, -cy * cp, sp], right = [cy, sy, 0], up = [-sy * sp, cy * sp, cp];
  const eye = target.map((t, i) => t + back[i] * distance), dot = v => -(v[0] * eye[0] + v[1] * eye[1] + v[2] * eye[2]);
  return [right[0], up[0], back[0], 0, right[1], up[1], back[1], 0, right[2], up[2], back[2], 0, dot(right), dot(up), dot(back), 1];
}
