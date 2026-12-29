using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using CodeWalker.GameFiles;
using CodeWalker.Utils;

namespace MpFaceCreator;

/// <summary>
/// Reads the face assets out of the user's own GTA V install and writes a small cache the viewer can load.
/// Nothing in the game folder is ever modified.
/// </summary>
public sealed class GameExtractor(string gameDir, string cacheDir)
{
    /// <summary>Raise when the cache layout changes, so old caches are rebuilt.</summary>
    public const int CacheVersion = 3;

    public const int HeadCount = 46;

    /// <summary>The engine's own order (name table in GTA5.exe). Slider n uses entries 2n (negative) and 2n+1 (positive).</summary>
    public static readonly string[] MorphNames =
    [
        "nose_thin", "nose_wide", "nose_up", "nose_down", "nose_long", "nose_short",
        "nose_profile_crooked", "nose_profile_curved", "nose_tip_up", "nose_tip_down",
        "nose_broke_left", "nose_broke_right", "brow_up", "brow_down", "brow_in", "brow_out",
        "cheek_up", "cheek_down", "cheek_in", "cheek_out", "cheek_puffed", "cheek_gaunt",
        "eyes_wide", "eyes_squinted", "lips_fat", "lips_thin", "jaw_narrow", "jaw_wide",
        "jaw_round", "jaw_square", "chin_up", "chin_down", "chin_in", "chin_out",
        "chin_pointed", "chin_square", "chin_bum", "neck_male",
    ];

    /// <summary>
    /// Overlay categories in native index order: name in facial_overlays.meta, prefix of its labels in the game's text table,
    /// and how the skinblend shader mixes it in. "mask" is tinted from a palette, "grey" uses the overlay blend, "colour" is drawn as is.
    /// </summary>
    internal static readonly (string Category, string Label, string Kind)[] Overlays =
    [
        ("blemishes", "CC_SKINBLEM_", "grey"), ("facialHair", "CC_BEARD_", "mask"), ("eyebrow", "CC_EYEBRW_", "mask"), ("aging", "CC_SKINAGE_", "grey"),
        ("makeup", "CC_MKUP_", "colour"), ("blusher", "CC_BLUSH_", "mask"), ("damage", "CC_SKINCOM_", "grey"), ("baseDetail", "CC_SUND_", "grey"),
        ("skinDetail1", "CC_LIPSTICK_", "mask"), ("skinDetail2", "CC_MOLEFRECK_", "grey"), ("bodyOverlay1", "CC_BODY_1_", "mask"),
        ("bodyOverlay2", "", "grey"), ("bodyOverlay3", "", "grey"),
    ];

    /// <summary>
    /// Archives to read. Priority follows the game's DLC load order: when two archives hold the same file, the higher one wins.
    /// </summary>
    static readonly (int Priority, string Archive, string Pattern)[] Sources =
    [
        (0, @"x64v.rpf", @"streamedpeds_mp\.rpf\\mp_m_freemode_01\\(head_\d+_r\.ydd|head_diff_\d+_a_\w+\.ytd|micro_(?!head_)\w+\.ydr)$"),
        (0, @"x64v.rpf", @"(\\ped_mp_overlay_txds\.rpf\\mp_fm_\w+|strm_peds_mpshare)\.ytd$"),
        (0, @"x64w.rpf", @"(\\mp_eye_colour|mpindependence_ped_mp_overlay_txds\.rpf\\\w+)\.ytd$"),
        (0, @"x64b.rpf", @"american_rel\.rpf\\global\.gxt2$"),
        (0, @"common.rpf", @"\\(facial_overlays|tint_data)\.meta$"),
        (5, @"update\update.rpf", @"\\(facial_overlays|tint_data)\.meta$|patch\\data\\lang\\american_rel\.rpf\\global\.gxt2$"),
        (6, @"update\update2.rpf", @"american_rel\.rpf\\global\.gxt2$"),
        (10, @"update\x64\dlcpacks\mppatchesng\dlc.rpf", @"mp_m_freemode_01\\(head_\d+_r\.ydd|head_diff_\d+_a_\w+\.ytd|micro_\w+\.ydr)$"),
        (11, @"update\x64\dlcpacks\patchday1ng\dlc.rpf", @"(\\ped_mp_overlay_txds\.rpf\\\w+|strm_peds_mpshare)\.ytd$"),
        (12, @"update\x64\dlcpacks\patchday2ng\dlc.rpf", @"strm_peds_mpshare\.ytd$"),
        (13, @"update\x64\dlcpacks\patchday4ng\dlc.rpf", @"mp_m_freemode_01\\head_\d+_r\.ydd$|\\ped_mp_overlay_txds\.rpf\\\w+\.ytd$"),
        (20, @"update\x64\dlcpacks\mphalloween\dlc.rpf", @"_ped_mp_overlay_txds\.rpf\\\w+\.ytd$|americandlc\.rpf\\global\.gxt2$"),
        (21, @"update\x64\dlcpacks\mpchristmas2017\dlc.rpf", @"_ped_mp_overlay_txds\.rpf\\\w*facepaint\w*\.ytd$|americandlc\.rpf\\global\.gxt2$"),
        (22, @"update\x64\dlcpacks\mpheist4\dlc1.rpf", @"americandlc\.rpf\\global\.gxt2$"),
        (22, @"update\x64\dlcpacks\mpheist4\dlc2.rpf", @"_ped_mp_overlay_txds\.rpf\\\w+\.ytd$"),
        (23, @"update\x64\dlcpacks\mpsecurity\dlc1.rpf", @"_ped_mp_overlay_txds\.rpf\\\w+\.ytd$|americandlc\.rpf\\global\.gxt2$"),
    ];

    public static bool IsGameFolder(string? dir) =>
        !string.IsNullOrWhiteSpace(dir) && File.Exists(Path.Combine(dir, "GTA5.exe")) && File.Exists(Path.Combine(dir, "x64v.rpf"));

    /// <summary>Changes whenever the game updates, so the cache is rebuilt with the new files.</summary>
    public static string Fingerprint(string gameDir)
    {
        var parts = new[] { "GTA5.exe", @"update\update.rpf", "x64v.rpf" }
            .Select(f => new FileInfo(Path.Combine(gameDir, f)))
            .Select(f => f.Exists ? $"{f.Length:x}-{f.LastWriteTimeUtc.Ticks:x}" : "none");
        return $"v{CacheVersion}:{string.Join(":", parts)}";
    }

    public static bool IsCacheReady(string gameDir, string cacheDir)
    {
        var path = Path.Combine(cacheDir, "manifest.json");
        if (!File.Exists(path)) return false;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            return doc.RootElement.GetProperty("fingerprint").GetString() == Fingerprint(gameDir);
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or IOException) { return false; }
    }

    public void Run(IProgress<(string Step, double Fraction)>? progress = null)
    {
        void Report(string step, double f) => progress?.Report((step, f));

        Report("Reading the game's archive keys", 0.02);
        GTA5Keys.LoadFromPath(gameDir, false, null);

        var files = ReadArchives(f => Report("Reading game archives", 0.05 + 0.65 * f));
        byte[] Need(string name) => files.TryGetValue(name, out var b) ? b : throw new InvalidDataException($"The game files don't contain {name}.");

        // Build next to the live cache and swap at the end, so an interrupted run never leaves half a cache behind.
        var work = cacheDir.TrimEnd('\\', '/') + ".partial";
        if (Directory.Exists(work)) Directory.Delete(work, true);
        Directory.CreateDirectory(Path.Combine(work, "tex"));

        Report("Reading heads and slider shapes", 0.72);
        var mesh = WriteMesh(work, Need);

        Report("Reading skin textures", 0.78);
        var groups = WriteSkins(work, files);

        Report("Reading makeup, beards and colours", 0.85);
        var labels = ReadLabels(files);
        var overlays = WriteOverlays(work, files, labels);
        WriteTexture(work, "hair_tint", FindTexture(Need("strm_peds_mpshare.ytd"), "mp_hair_tint"));
        WriteTexture(work, "makeup_tint", FindTexture(Need("strm_peds_mpshare.ytd"), "mp_makeup_tint"));
        WriteTexture(work, "eyes", FindTexture(Need("mp_eye_colour.ytd"), "mp_eye_colour"));

        var manifest = new
        {
            fingerprint = Fingerprint(gameDir),
            mesh,
            morphs = MorphNames,
            parents = Enumerable.Range(0, HeadCount).Select(i => new { id = i, name = ParentName(i, labels), group = groups[i], male = i is <= 20 or 42 or 43 or 44 }),
            eyes = Enumerable.Range(0, 32).Select(i => labels.GetValueOrDefault(Hash($"FACE_E_C_{i}"), $"Eye {i}")),
            // Rockstar's names line up with the hair numbers for the first 16 styles. After that the lists differ.
            hair = new { male = HairNames("M", labels), female = HairNames("F", labels) },
            overlays,
            gtaOnline = ReadTintLists(Need("tint_data.meta")),
        };
        File.WriteAllText(Path.Combine(work, "manifest.json"), JsonSerializer.Serialize(manifest, Json.Options));

        if (Directory.Exists(cacheDir)) Directory.Delete(cacheDir, true);
        Directory.Move(work, cacheDir);
        Report("Done", 1);
    }

    /// <summary>Returns the winning copy of every wanted file, by lower-case name. Text tables are kept apart as "gxt:priority".</summary>
    Dictionary<string, byte[]> ReadArchives(Action<double> report)
    {
        var found = new ConcurrentDictionary<string, (int Priority, byte[] Data)>();
        var archives = Sources.GroupBy(s => s.Archive).ToList();
        int done = 0;
        Parallel.ForEach(archives, new ParallelOptions { MaxDegreeOfParallelism = 4 }, group =>
        {
            var path = Path.Combine(gameDir, group.Key);
            if (File.Exists(path))
            {
                var rpf = new RpfFile(path, group.Key);
                string? error = null;
                rpf.ScanStructure(null, e => error ??= e);
                if (error != null) throw new InvalidDataException($"Could not read {group.Key}: {error}");
                var wanted = group.Select(s => (s.Priority, Rx: new Regex(s.Pattern, RegexOptions.IgnoreCase))).ToList();
                foreach (var entry in Entries(rpf))
                    foreach (var (priority, rx) in wanted)
                    {
                        if (!rx.IsMatch(entry.Path)) continue;
                        var data = ReadEntry(entry);
                        var name = entry.Name.ToLowerInvariant();
                        var key = name == "global.gxt2" ? $"gxt:{priority:D2}:{entry.Path}" : name;
                        found.AddOrUpdate(key, (priority, data), (_, old) => old.Priority > priority ? old : (priority, data));
                        break;
                    }
            }
            report(Interlocked.Increment(ref done) / (double)archives.Count);
        });
        return found.ToDictionary(k => k.Key, k => k.Value.Data);
    }

    /// <summary>A file's bytes as they would be on disk: game resources keep their header.</summary>
    internal static byte[] ReadEntry(RpfFileEntry entry)
    {
        var data = entry.File.ExtractFile(entry) ?? throw new InvalidDataException($"Could not extract {entry.Path}.");
        return entry is RpfResourceFileEntry res ? ResourceBuilder.AddResourceHeader(res, ResourceBuilder.Compress(data)) : data;
    }

    /// <summary>The points of the first stock head (x, y, z), from the cache. Any head built on it has the same points in the same order, a few millimetres away.</summary>
    internal static float[] ReadStockHead(string cacheDir)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(cacheDir, "manifest.json")));
        var bytes = new byte[doc.RootElement.GetProperty("mesh").GetProperty("vertices").GetInt32() * 12]; var points = new float[bytes.Length / 4];
        using var file = File.OpenRead(Path.Combine(cacheDir, "mesh.bin")); file.ReadExactly(bytes); Buffer.BlockCopy(bytes, 0, points, 0, bytes.Length);
        return points;
    }

    internal static IEnumerable<RpfFileEntry> Entries(RpfFile? rpf)
    {
        foreach (var e in rpf?.AllEntries ?? []) if (e is RpfFileEntry { Path: not null } file) yield return file;
        foreach (var child in rpf?.Children ?? []) foreach (var e in Entries(child)) yield return e;
    }

    /// <summary>mesh.bin: head positions, head normals, morph offsets (all float3), UVs (float2), then uint16 indices.</summary>
    static object WriteMesh(string work, Func<string, byte[]> need)
    {
        var positions = new List<float[]>(); var normals = new List<float[]>(); var morphs = new List<float[]>();
        float[]? uvs = null; ushort[]? indices = null; int count = 0;

        for (int h = 0; h < HeadCount; h++)
        {
            var ydd = new YddFile(); ydd.Load(need($"head_{h:D3}_r.ydd"));
            var drawable = ydd.Drawables[0];
            var geo = drawable.DrawableModels.High[0].Geometries[0];
            var vd = geo.VertexData;
            if (h == 0)
            {
                count = vd.VertexCount; indices = geo.IndexBuffer.Indices;
                uvs = Read(vd, count, 2, v => { var t = vd.GetVector2(v, (int)VertexSemantics.TexCoord0); return [t.X, t.Y]; });
            }
            else if (vd.VertexCount != count || !geo.IndexBuffer.Indices.AsSpan().SequenceEqual(indices))
                throw new InvalidDataException($"Head {h} doesn't match the others. Is a head mod replacing the base game files?");
            positions.Add(Read(vd, count, 3, v => { var p = vd.GetVector3(v, (int)VertexSemantics.Position); return [p.X, p.Y, p.Z]; }));
            normals.Add(Read(vd, count, 3, v => { var n = vd.GetVector3(v, (int)VertexSemantics.Normal); return [n.X, n.Y, n.Z]; }));

            foreach (var t in drawable.ShaderGroup?.TextureDictionary?.Textures?.data_items ?? [])
            {
                if (t.Name.StartsWith("head_normal", StringComparison.OrdinalIgnoreCase)) WriteTexture(work, $"normal_{h:D2}", t);
                else if (h == 0 && t.Name.StartsWith("head_spec", StringComparison.OrdinalIgnoreCase)) WriteTexture(work, "spec", t);
            }
        }
        foreach (var name in MorphNames)
        {
            var ydr = new YdrFile(); ydr.Load(need($"micro_{name}.ydr"));
            var vd = ydr.Drawable.DrawableModels.High[0].Geometries[0].VertexData;
            if (vd.VertexCount != count) throw new InvalidDataException($"Slider shape {name} doesn't match the head mesh.");
            morphs.Add(Read(vd, count, 3, v => { var p = vd.GetVector3(v, (int)VertexSemantics.Position); return [p.X, p.Y, p.Z]; }));
        }

        using var bw = new BinaryWriter(File.Create(Path.Combine(work, "mesh.bin")));
        foreach (var block in positions.Concat(normals).Concat(morphs).Append(uvs!)) foreach (var f in block) bw.Write(f);
        foreach (var i in indices!) bw.Write(i);
        return new { vertices = count, indices = indices.Length, heads = HeadCount, morphs = MorphNames.Length };
    }

    static float[] Read(VertexData vd, int count, int size, Func<int, float[]> get)
    {
        var r = new float[count * size];
        for (int v = 0; v < count; v++) get(v).CopyTo(r, v * size);
        return r;
    }

    /// <summary>Writes the 46 skins and returns each parent's three-letter group code from its file name (whi, bla, lat, chi, pak, ara).</summary>
    static string[] WriteSkins(string work, Dictionary<string, byte[]> files)
    {
        var groups = new string[HeadCount];
        foreach (var (name, data) in files)
        {
            var m = Regex.Match(name, @"^head_diff_(\d+)_a_(\w+)\.ytd$");
            if (!m.Success) continue;
            int id = int.Parse(m.Groups[1].Value);
            if (id >= HeadCount) continue;
            WriteTexture(work, $"skin_{id:D2}", FindTexture(data, name[..^4]));
            groups[id] = m.Groups[2].Value;
        }
        for (int i = 0; i < HeadCount; i++) if (groups[i] == null) throw new InvalidDataException($"The skin texture for head {i} is missing.");
        return groups;
    }

    static List<object> WriteOverlays(string work, Dictionary<string, byte[]> files, Dictionary<uint, string> labels)
    {
        var root = XDocument.Parse(Text(files["facial_overlays.meta"])).Root!;
        var result = new List<object>();
        foreach (var (category, label, kind) in Overlays)
        {
            var items = new List<object>();
            int i = 0;
            // The list mixes <Item> and <item>; both count towards the index.
            foreach (var element in root.Element(category)!.Elements())
            {
                var name = element.Value.Trim().ToLowerInvariant();
                bool found = false, normal = false, spec = false;
                if (files.TryGetValue(name + ".ytd", out var data))
                {
                    var textures = LoadTextures(data);
                    var diffuse = textures.FirstOrDefault(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? textures[0];
                    found = true;
                    WriteTexture(work, name, diffuse);
                    foreach (var t in textures)
                    {
                        if (t.Name.Equals(name + "_n", StringComparison.OrdinalIgnoreCase)) { WriteTexture(work, name + "_n", t); normal = true; }
                        if (t.Name.Equals(name + "_s", StringComparison.OrdinalIgnoreCase)) { WriteTexture(work, name + "_s", t); spec = true; }
                    }
                }
                var title = label.Length > 0 ? labels.GetValueOrDefault(Hash(label + i)) : null;
                items.Add(new { name, title = title ?? $"Style {i + 1}", kind = found ? kind : null, normal, spec });
                i++;
            }
            result.Add(new { category, items });
        }
        return result;
    }

    static object ReadTintLists(byte[] meta)
    {
        var root = XDocument.Parse(Text(meta)).Root!;
        int[] List(string name) => Regex.Matches(root.Element(name)?.Value ?? "", @"\d+").Select(m => int.Parse(m.Value)).ToArray();
        int[] Hair(string name) => root.Element(name)?.Elements().Select(e => (int)e.Element("primaryColor")!.Attribute("value")!).ToArray() ?? [];
        return new
        {
            hair = Hair("creatorHairColors").Union(Hair("barberHairColors")).Order(),
            lipstick = List("creatorLipstickColors").Union(List("barberLipstickColors")).Order(),
            blush = List("creatorBlushColors").Union(List("barberBlushColors")).Order(),
        };
    }

    static Dictionary<uint, string> ReadLabels(Dictionary<string, byte[]> files)
    {
        var labels = new Dictionary<uint, string>();
        foreach (var key in files.Keys.Where(k => k.StartsWith("gxt:")).Order(StringComparer.Ordinal))
        {
            var gxt = new Gxt2File(); gxt.Load(files[key], new RpfResourceFileEntry { Name = "global.gxt2" });
            foreach (var e in gxt.TextEntries) labels[e.Hash] = e.Text;
        }
        return labels;
    }

    static string ParentName(int id, Dictionary<uint, string> labels) => id switch
    {
        42 => "Claude", 43 => "Niko", 44 => "John", 45 => "Misty",
        <= 20 => labels.GetValueOrDefault(Hash($"MALE_{id}"), $"Father {id}"),
        _ => labels.GetValueOrDefault(Hash($"FEMALE_{id - 21}"), $"Mother {id}"),
    };

    static string?[] HairNames(string gender, Dictionary<uint, string> labels) => [.. Enumerable.Range(0, 16).Select(i => labels.GetValueOrDefault(Hash($"CC_{gender}_HS_{i}")))];

    static uint Hash(string label) => JenkHash.GenHash(label.ToLowerInvariant());

    internal static string Text(byte[] data) => new StreamReader(new MemoryStream(data)).ReadToEnd();

    internal static Texture[] LoadTextures(byte[] ytd)
    {
        var y = new YtdFile(); y.Load(ytd);
        return y.TextureDict.Textures.data_items;
    }

    static Texture FindTexture(byte[] ytd, string name)
    {
        var all = LoadTextures(ytd);
        return all.FirstOrDefault(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? all[0];
    }

    static void WriteTexture(string work, string name, Texture t) =>
        File.WriteAllBytes(Path.Combine(work, "tex", name + ".dds"), DDSIO.GetDDSFile(t));
}

public static class Json
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);
}
