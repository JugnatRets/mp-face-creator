using System.Collections.Concurrent;
using System.Diagnostics;
using CodeWalker.GameFiles;

var game = @"D:\SteamLibrary\steamapps\common\Grand Theft Auto V";
var data = args[1];
var sw = Stopwatch.StartNew();
GTA5Keys.LoadFromPath(game, false, null);
Console.WriteLine($"keys {sw.ElapsedMilliseconds} ms");

if (args[0] is "index" or "index-mods") // index-mods: the archives in the mods folder, into mods_index.tsv
{
    bool mods = args[0] == "index-mods";
    var files = mods ? Directory.GetFiles(Path.Combine(game, "mods"), "*.rpf", SearchOption.AllDirectories).ToList()
        : Directory.GetFiles(game, "*.rpf").Concat(Directory.GetFiles(Path.Combine(game, "update"), "*.rpf", SearchOption.AllDirectories)).ToList();
    var bag = new ConcurrentBag<string>(); var errs = new ConcurrentBag<string>();
    void Walk(RpfFile r) {
        if (r.AllEntries != null) foreach (var e in r.AllEntries) if (e is RpfFileEntry fe) bag.Add($"{e.Path}\t{fe.GetFileSize()}");
        if (r.Children != null) foreach (var c in r.Children) Walk(c);
    }
    Parallel.ForEach(files, new ParallelOptions { MaxDegreeOfParallelism = mods ? 2 : 4 }, f => {
        try { var r = new RpfFile(f, Path.GetRelativePath(game, f)); r.ScanStructure(null, s => errs.Add(f + ": " + s)); Walk(r); }
        catch (Exception ex) { errs.Add(f + ": " + ex.Message); }
    });
    File.WriteAllLines(Path.Combine(data, mods ? "mods_index.tsv" : "rpf_index.tsv"), bag.OrderBy(x => x, StringComparer.Ordinal));
    Console.WriteLine($"{files.Count} rpfs, {bag.Count} entries, {errs.Count} errors, {sw.Elapsed.TotalSeconds:F1}s");
    foreach (var e in errs.Take(5)) Console.WriteLine("ERR " + e);
}

IEnumerable<RpfFileEntry> Entries(RpfFile r) {
    if (r.AllEntries != null) foreach (var e in r.AllEntries) if (e is RpfFileEntry fe) yield return fe;
    if (r.Children != null) foreach (var c in r.Children) foreach (var e in Entries(c)) yield return e;
}

if (args[0] == "extract") // extract <data> <rpf> <regex> <outdir>
{
    var r = new RpfFile(Path.Combine(game, args[2]), args[2]); r.ScanStructure(null, s => Console.WriteLine("ERR " + s));
    var rx = new System.Text.RegularExpressions.Regex(args[3], System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    Directory.CreateDirectory(args[4]); int n = 0;
    foreach (var e in Entries(r).Where(e => rx.IsMatch(e.Path)).OrderBy(e => e.Path)) {
        var raw = e.File.ExtractFile(e);
        if (raw == null) { Console.WriteLine("FAIL " + e.Path); continue; }
        if (e is RpfResourceFileEntry re) raw = ResourceBuilder.AddResourceHeader(re, ResourceBuilder.Compress(raw));
        File.WriteAllBytes(Path.Combine(args[4], e.Name), raw); n++;
    }
    Console.WriteLine($"{n} files -> {args[4]}  {sw.Elapsed.TotalSeconds:F1}s");
}

if (args[0] == "mesh") // mesh <data> <dir with ydd> <outdir>
{
    Directory.CreateDirectory(args[3]);
    foreach (var f in Directory.GetFiles(args[2], "*.ydd").OrderBy(x => x)) {
        var ydd = new YddFile(); ydd.Load(File.ReadAllBytes(f));
        foreach (var d in ydd.Drawables) {
            var stem = Path.GetFileNameWithoutExtension(f);
            var info = new List<string>();
            int gi = 0;
            foreach (var (lod, models) in new[]{("H", d.DrawableModels?.High),("M", d.DrawableModels?.Med),("L", d.DrawableModels?.Low)}) {
                if (models == null) continue;
                foreach (var m in models) foreach (var g in m.Geometries) {
                    var vd = g.VertexData; var fl = vd.Info.Flags; int nv = vd.VertexCount;
                    var ps = g.Shader?.ParametersList; var tex = new List<string>();
                    if (ps?.Parameters != null) for (int i = 0; i < ps.Parameters.Length; i++) if (ps.Parameters[i].Data is TextureBase t) tex.Add($"{(ShaderParamNames)ps.Hashes[i]}={t.Name}");
                    info.Add($"{stem}\t{lod}{gi}\tv{nv}\ti{g.IndexBuffer.IndicesCount}\tflags={fl:X}\ttypes={vd.Info.Types}\t{JenkIndex.GetString(g.Shader?.FileName.Hash ?? 0)}\t{g.Shader?.Name}\t{string.Join(",", tex)}");
                    if (lod == "H") {
                        using var bw = new BinaryWriter(File.Create(Path.Combine(args[3], $"{stem}.g{gi}.bin")));
                        bw.Write(nv); bw.Write(g.IndexBuffer.Indices.Length);
                        for (int v = 0; v < nv; v++) { var p = vd.GetVector3(v, 0); var nn = vd.GetVector3(v, 3); var uv = vd.GetVector2(v, 6);
                            bw.Write(p.X); bw.Write(p.Y); bw.Write(p.Z); bw.Write(nn.X); bw.Write(nn.Y); bw.Write(nn.Z); bw.Write(uv.X); bw.Write(uv.Y); }
                        foreach (var ix in g.IndexBuffer.Indices) bw.Write(ix);
                    }
                    gi++;
                }
            }
            File.AppendAllLines(Path.Combine(args[3], "_info.tsv"), info);
        }
    }
    Console.WriteLine($"done {sw.Elapsed.TotalSeconds:F1}s");
}

if (args[0] == "channels") // channels <data> <dir>: per-LOD, per-channel unique hash count over all files
{
    var sets = new SortedDictionary<string, Dictionary<string,int>>(); var stats = new SortedDictionary<string,string>();
    foreach (var f in Directory.GetFiles(args[2], "head_???_r.ydd").OrderBy(x => x)) {
        var ydd = new YddFile(); ydd.Load(File.ReadAllBytes(f)); var d = ydd.Drawables[0];
        foreach (var (lod, models) in new[]{("H", d.DrawableModels?.High),("M", d.DrawableModels?.Med),("L", d.DrawableModels?.Low)}) {
            if (models == null) continue; int gi = 0;
            foreach (var m in models) foreach (var g in m.Geometries) {
                var vd = g.VertexData; var bytes = vd.VertexBytes; int st = vd.VertexStride;
                for (int c = 0; c < 16; c++) {
                    if (((vd.Info.Flags >> c) & 1) == 0) continue;
                    int off = vd.Info.GetComponentOffset(c), sz = VertexComponentTypes.GetSizeInBytes(vd.Info.GetComponentType(c));
                    var ms = new byte[vd.VertexCount * sz];
                    for (int v = 0; v < vd.VertexCount; v++) Buffer.BlockCopy(bytes, v * st + off, ms, v * sz, sz);
                    var k = $"{lod}{gi} {(VertexSemantics)c} {vd.Info.GetComponentType(c)}";
                    var h = Convert.ToHexString(System.Security.Cryptography.MD5.HashData(ms));
                    if (!sets.TryGetValue(k, out var s)) sets[k] = s = new();
                    s[h] = s.GetValueOrDefault(h) + 1;
                    if (c == 4 || c == 5) stats[k + " " + h] = string.Join(" ", Enumerable.Range(0, 4).Select(b => { var x = Enumerable.Range(0, vd.VertexCount).Select(v => ms[v*4+b]); return $"{x.Min()}-{x.Max()}"; }));
                }
                gi++;
            }
        }
    }
    foreach (var kv in sets) Console.WriteLine($"{kv.Key}: {kv.Value.Count} unique, biggest group {kv.Value.Values.Max()}");
    foreach (var kv in stats.Take(8)) Console.WriteLine("  colour range " + kv.Key + " = " + kv.Value);
}

if (args[0] == "ydr") // ydr <data> <dir> <outdir>
{
    Directory.CreateDirectory(args[3]);
    foreach (var f in Directory.GetFiles(args[2], "micro_*.ydr").OrderBy(x => x)) {
        var y = new YdrFile(); y.Load(File.ReadAllBytes(f)); var d = y.Drawable; var stem = Path.GetFileNameWithoutExtension(f); int gi = 0;
        foreach (var (lod, models) in new[]{("H", d.DrawableModels?.High),("M", d.DrawableModels?.Med),("L", d.DrawableModels?.Low)}) {
            if (models == null) continue;
            foreach (var m in models) foreach (var g in m.Geometries) {
                var vd = g.VertexData; int nv = vd.VertexCount; uint fl = vd.Info.Flags;
                Console.WriteLine($"{stem}\t{lod}\tv{nv}\ti{g.IndexBuffer.IndicesCount}\tflags={fl:X}\t{vd.Info.Types}\tstride={vd.VertexStride}\t" + string.Join(" ", Enumerable.Range(0,16).Where(c => ((fl>>c)&1)==1).Select(c => $"{(VertexSemantics)c}:{vd.Info.GetComponentType(c)}")));
                if (lod == "H") {
                    using var bw = new BinaryWriter(File.Create(Path.Combine(args[3], $"{stem}.g{gi}.bin")));
                    bw.Write(nv); bw.Write(g.IndexBuffer.Indices.Length); bool hasUv = ((fl>>6)&1)==1, hasN = ((fl>>3)&1)==1;
                    for (int v = 0; v < nv; v++) { var p = vd.GetVector3(v, 0); var nn = hasN ? vd.GetVector3(v, 3) : default; var uv = hasUv ? vd.GetVector2(v, 6) : default;
                        bw.Write(p.X); bw.Write(p.Y); bw.Write(p.Z); bw.Write(nn.X); bw.Write(nn.Y); bw.Write(nn.Z); bw.Write(uv.X); bw.Write(uv.Y); }
                    foreach (var ix in g.IndexBuffer.Indices) bw.Write(ix);
                }
                gi++;
            }
        }
    }
}

if (args[0] == "tex") // tex <data> <dir> <outdir> : list textures of every ytd and write dds
{
    Directory.CreateDirectory(args[3]);
    foreach (var f in Directory.GetFiles(args[2], "*.ytd").OrderBy(x => x)) {
        var y = new YtdFile(); y.Load(File.ReadAllBytes(f));
        foreach (var t in y.TextureDict.Textures.data_items) {
            Console.WriteLine($"{Path.GetFileName(f)}\t{t.Name}\t{t.Width}x{t.Height}\t{t.Format}\tmips={t.Levels}");
            File.WriteAllBytes(Path.Combine(args[3], Path.GetFileNameWithoutExtension(f) + "__" + t.Name.ToLowerInvariant() + ".dds"), CodeWalker.Utils.DDSIO.GetDDSFile(t));
        }
    }
}

if (args[0] == "fxc") // fxc <data> <file.fxc> <outdir>
{
    Directory.CreateDirectory(args[3]);
    var fx = new FxcFile(); var bytes = File.ReadAllBytes(args[2]);
    fx.Load(bytes, new RpfResourceFileEntry { Name = Path.GetFileName(args[2]) });
    Console.WriteLine("shaders: " + fx.Shaders?.Length + "  techniques: " + string.Join(", ", (fx.Techniques ?? []).Select(t => t.Name)));
    foreach (var t in fx.Techniques ?? []) foreach (var p in t.Passes ?? []) Console.WriteLine($"  {t.Name}: VS={p.VS} PS={p.PS} CS={p.CS}");
    int n = 0; foreach (var s in fx.Shaders ?? []) { var b = s.ByteCode; if (b == null) continue; File.WriteAllBytes(Path.Combine(args[3], $"{n:D3}_{s.Name.Replace(':','_')}.dxbc"), b); n++; }
}

if (args[0] == "gxt") // gxt <data> <out.tsv> <file.gxt2>... : merge tables, later files win
{
    var all = new SortedDictionary<uint,string>();
    foreach (var f in args.Skip(3)) { var g = new Gxt2File(); g.Load(File.ReadAllBytes(f), new RpfResourceFileEntry { Name = Path.GetFileName(f) }); foreach (var e in g.TextEntries) all[e.Hash] = e.Text; }
    File.WriteAllLines(args[2], all.Select(k => $"{k.Key:x8}\t{k.Value.Replace("\n"," ")}")); Console.WriteLine(all.Count + " labels");
}

if (args[0] == "yddtex") // yddtex <data> <file.ydd> : embedded textures + shader params
{
    var ydd = new YddFile(); ydd.Load(File.ReadAllBytes(args[2]));
    foreach (var d in ydd.Drawables) {
        foreach (var t in d.ShaderGroup?.TextureDictionary?.Textures?.data_items ?? []) Console.WriteLine($"{t.Name} {t.Width}x{t.Height} {t.Format} mips={t.Levels}");
        foreach (var s in d.ShaderGroup.Shaders.data_items) { Console.WriteLine("shader " + s.FileName + " " + s.Name); for (int i = 0; i < s.ParametersList.Parameters.Length; i++) { var p = s.ParametersList.Parameters[i]; Console.WriteLine($"   {(ShaderParamNames)s.ParametersList.Hashes[i]} = {(p.Data is TextureBase tb ? tb.Name : p.Data)}"); } }
    }
}

if (args[0] == "wardrobe") // wardrobe <data> : for every pack in dlclist.xml, its setup2/content/shop metas (raw) and the drawable counts in its MP variation files
{
    var outDir = Path.Combine(data, "wardrobe"); Directory.CreateDirectory(outDir);
    string? First(params string[] paths) => paths.FirstOrDefault(File.Exists);
    RpfFile? Open(string path) { var r = new RpfFile(path, Path.GetFileName(path)); r.ScanStructure(null, _ => { }); return r.AllEntries == null || r.AllEntries.Any(e => e?.Path == null) ? null : r; }
    var update = Open(First(Path.Combine(game, @"mods\update\update.rpf"), Path.Combine(game, @"update\update.rpf"))!)!;
    var dlc = Entries(update).First(e => e.Path.EndsWith(@"\common\data\dlclist.xml", StringComparison.OrdinalIgnoreCase));
    Console.WriteLine("patched packs: " + string.Join(" ", Entries(update).Select(e => System.Text.RegularExpressions.Regex.Match(e.Path, @"\\dlc_patch\\([^\\]+)\\(content|setup2)\.xml", System.Text.RegularExpressions.RegexOptions.IgnoreCase)).Where(m => m.Success).Select(m => m.Groups[1].Value + "/" + m.Groups[2].Value)));
    var listText = System.Text.Encoding.UTF8.GetString(dlc.File.ExtractFile(dlc)); File.WriteAllText(Path.Combine(outDir, "dlclist.xml"), listText);
    var names = System.Text.RegularExpressions.Regex.Matches(System.Text.RegularExpressions.Regex.Replace(listText, "<!--.*?-->", "", System.Text.RegularExpressions.RegexOptions.Singleline), @"<Item>\s*(.*?)\s*</Item>", System.Text.RegularExpressions.RegexOptions.Singleline).Select(m => m.Groups[1].Value).ToList();
    var old = new[] { "x64w.rpf", "x64v.rpf" }.Select(n => First(Path.Combine(game, "mods", n), Path.Combine(game, n))).OfType<string>().Select(f => (f, Open(f))).ToList();
    var lines = new string[names.Count];
    Parallel.For(0, names.Count, new ParallelOptions { MaxDegreeOfParallelism = 2 }, i => {
        var name = names[i].TrimEnd('/', '\\').Split('/', '\\')[^1]; var sb = new System.Text.StringBuilder(); string source;
        List<RpfFileEntry> entries; bool bad = false;
        if (names[i].StartsWith("platform:", StringComparison.OrdinalIgnoreCase)) {
            source = "x64"; lock (old) entries = old.SelectMany(o => Entries(o.Item2!)).Where(e => e.Path.Contains($@"\dlcpacks\{name}\", StringComparison.OrdinalIgnoreCase)).ToList();
        } else {
            // The mods folder replaces archives one by one; the others still come from the game's own folder.
            var files = new[] { Path.Combine(game, @"mods\update\x64\dlcpacks", name), Path.Combine(game, @"update\x64\dlcpacks", name) }.Where(Directory.Exists).SelectMany(d => Directory.GetFiles(d, "dlc*.rpf")).GroupBy(f => Path.GetFileName(f).ToLowerInvariant()).Select(g => g.First()).ToList();
            source = files.Count == 0 ? "MISSING" : string.Join("+", files.Select(f => f.Contains(@"\mods\") ? "mods" : "stock").Distinct());
            var opened = files.Select(Open).ToList(); bad = opened.Any(o => o == null);
            entries = opened.OfType<RpfFile>().SelectMany(Entries).ToList();
        }
        // update.rpf\dlc_patch\<pack> replaces a pack's own files; last here, so it overwrites them below.
        lock (update) entries = entries.Concat(Entries(update).Where(e => e.Path.Contains($@"\dlc_patch\{name}\", StringComparison.OrdinalIgnoreCase))).ToList();
        var pd = Path.Combine(outDir, $"{i:D3}_{name}"); Directory.CreateDirectory(pd);
        sb.AppendLine($"#{i}\t{names[i]}\t{source}\t{entries.Count}{(bad ? "\tUNREADABLE" : "")}");
        foreach (var e in entries) {
            var n = e.Name.ToLowerInvariant();
            if (n is "setup2.xml" or "content.xml" || (n.EndsWith(".meta") && System.Text.RegularExpressions.Regex.IsMatch(n, "mp_[mf]_freemode|shop_ped|apparel"))) {
                byte[]? b; lock (e.File) b = e.File.ExtractFile(e); if (b != null) File.WriteAllBytes(Path.Combine(pd, n), b);
            }
            else if (System.Text.RegularExpressions.Regex.IsMatch(n, @"^mp_[mf]_freemode_01.*\.ymt$")) {
                try {
                    byte[]? b; lock (e.File) b = e.File.ExtractFile(e); var ped = new PedFile(); ped.Load(b, e); var v = ped.VariationInfo;
                    var counts = Enumerable.Range(0, 12).Select(c => v?.GetComponentData(c)?.DrawblData3?.Length ?? 0).ToList();
                    sb.AppendLine($"ymt\t{e.Path}\t{(v == null ? "NO INFO" : string.Join(",", counts))}\t{(v?.GetComponentData(2)?.DrawblData3 is { } h ? string.Join(",", h.Select(x => $"{x.TexData?.Length}/{x.PropMask}/{x.NumAlternatives}")) : "")}");
                } catch (Exception ex) { sb.AppendLine($"ymt\t{e.Path}\tERR {ex.Message}"); }
            }
        }
        lines[i] = sb.ToString();
    });
    File.WriteAllText(Path.Combine(outDir, "wardrobe.tsv"), string.Concat(lines)); Console.WriteLine($"{names.Count} packs {sw.Elapsed.TotalSeconds:F1}s");
}

if (args[0] == "lods") // lods <data> <dir with ydd> : LOD distances, bounds, render masks and vertex counts
{
    foreach (var f in Directory.GetFiles(args[2], "*.ydd").OrderBy(x => x)) {
        var ydd = new YddFile(); ydd.Load(File.ReadAllBytes(f)); int k = 0;
        foreach (var d in ydd.Drawables) {
            Console.WriteLine($"{Path.GetFileName(f)} #{k++} {d.Name} dist {d.LodDistHigh}/{d.LodDistMed}/{d.LodDistLow}/{d.LodDistVlow} flags {d.RenderMaskFlagsHigh:X}/{d.RenderMaskFlagsMed:X}/{d.RenderMaskFlagsLow:X} box {d.BoundingBoxMin}..{d.BoundingBoxMax} bones {d.Skeleton?.Bones?.Items?.Length}");
            foreach (var (lod, models) in new[]{("H", d.DrawableModels?.High),("M", d.DrawableModels?.Med),("L", d.DrawableModels?.Low)}) if (models != null) foreach (var m in models)
                Console.WriteLine($"   {lod} mask {m.RenderMaskFlags:X} skin {m.HasSkin} bone {m.BoneIndex} geoms " + string.Join(" ", m.Geometries.Select(g => $"{g.VerticesCount}v/{g.IndexBuffer.IndicesCount / 3}t/{g.BoneIds?.Length}b")));
        }
    }
}

if (args[0] == "thumbs") // thumbs <data> <regex> <out.bin> <rpf...> : 64x64 pictures of every matching texture (name, then 64*64*3 bytes)
{
    var rx = new System.Text.RegularExpressions.Regex(args[2], System.Text.RegularExpressions.RegexOptions.IgnoreCase); int n = 0, bad = 0;
    using var o = new BinaryWriter(File.Create(args[3]));
    Parallel.ForEach(args.Skip(4), new ParallelOptions { MaxDegreeOfParallelism = 2 }, p => {
        var r = new RpfFile(Path.Combine(game, p), p); r.ScanStructure(null, _ => { });
        foreach (var e in Entries(r).Where(e => rx.IsMatch(e.Path))) try {
            var y = new YtdFile(); y.Load(e.File.ExtractFile(e), e);
            foreach (var t in y.TextureDict.Textures.data_items) {
                int m = 0; while (m + 1 < t.Levels && (Math.Min(t.Width, t.Height) >> (m + 1)) >= 64) m++;
                int w = Math.Max(1, t.Width >> m), h = Math.Max(1, t.Height >> m); var px = CodeWalker.Utils.DDSIO.GetPixels(t, m); var b = new byte[64 * 64 * 3];
                for (int i = 0; i < 4096; i++) { int s = ((i / 64) * h / 64 * w + (i % 64) * w / 64) * 4; b[i * 3] = px[s + 2]; b[i * 3 + 1] = px[s + 1]; b[i * 3 + 2] = px[s]; }
                lock (o) { o.Write(e.Path); o.Write(b); n++; }
            }
        } catch { bad++; }
    });
    Console.WriteLine($"{n} pictures, {bad} failed, {sw.Elapsed.TotalSeconds:F1}s");
}

if (args[0] == "uv2") // uv2 <data> <file.ydd> <out.bin> : both texture layouts of the first mesh, as u v u2 v2 for each point
{
    var ydd = new YddFile(); ydd.Load(File.ReadAllBytes(args[2])); var vd = ydd.Drawables[0].DrawableModels.High[0].Geometries[0].VertexData;
    Console.WriteLine($"flags {vd.Info.Flags:X} points {vd.VertexCount}");
    using var bw = new BinaryWriter(File.Create(args[3]));
    for (int v = 0; v < vd.VertexCount; v++) foreach (int s in new[] { 6, 7 }) { var uv = vd.GetVector2(v, s); bw.Write(uv.X); bw.Write(uv.Y); }
}
