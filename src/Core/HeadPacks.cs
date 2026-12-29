using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using CodeWalker.GameFiles;
using CodeWalker.Utils;

namespace MpFaceCreator;

/// <summary>Head numbers one character can use from a pack. Shapes and skins are separate files, and a pack can have one without the other.</summary>
public sealed class HeadSet
{
    public int[] Shapes { get; set; } = [];
    public int[] Skins { get; set; } = [];
}

/// <summary>One dlcpack that holds MP heads.</summary>
public sealed class HeadPack
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Folder { get; set; } = "";
    /// <summary>Size and date of its archives. A different value means the pack was changed.</summary>
    public string Stamp { get; set; } = "";
    /// <summary>Added by hand, so detecting again never drops it.</summary>
    public bool Manual { get; set; }
    public bool On { get; set; }
    /// <summary>The game's dlclist.xml has it switched on.</summary>
    public bool Loaded { get; set; }
    /// <summary>The order from the pack's setup2.xml, then its place in dlclist.xml. The highest one wins when packs share a number.</summary>
    public int Order { get; set; }
    public int Position { get; set; } = int.MaxValue;
    public HeadSet Male { get; set; } = new();
    public HeadSet Female { get; set; } = new();
    /// <summary>Heads left out because they are damaged or aren't built on the game's MP head.</summary>
    public int Unfit { get; set; }
    public string? Problem { get; set; }

    /// <summary>Adds numbers above the game's own 46. Other packs only change how the stock parents look.</summary>
    public bool AddsHeads => Male.Shapes.Concat(Male.Skins).Concat(Female.Shapes).Concat(Female.Skins).Any(i => i >= GameExtractor.HeadCount);
}

/// <summary>Finds MP heads in dlcpacks and copies them into the app's cache. The packs themselves are only read.</summary>
public static class HeadPacks
{
    public const int CacheVersion = 1;
    /// <summary>The preview builds its skin at this size, so larger textures would only cost memory.</summary>
    const int MaxTexture = 1024;
    /// <summary>In metres. Real heads average 3 to 10 mm from each other; points in another order are far further apart.</summary>
    const double MaxDistance = 0.03;

    // The number in the file name is the head ID. The texture inside a file often still has the name of the head it was made from.
    static readonly Regex Shape = new(@"\\mp_([mf])_freemode_01\\head_(\d{3})_r\.ydd$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static readonly Regex Skin = new(@"\\mp_([mf])_freemode_01\\head_diff_(\d{3})_a_\w+\.ytd$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    // Clothing-style packs keep their own folder and their own numbering from zero.
    static readonly Regex OwnNumbers = new(@"\\mp_[mf]_freemode_01_[^\\]+\\head_\d{3}_r\.ydd$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>Every dlcpack folder worth checking: those in mods, then extra ones in the game's own folder. Rockstar's packs are skipped.</summary>
    public static List<string> Candidates(string gameDir)
    {
        string stock = Path.Combine(gameDir, "update", "x64", "dlcpacks"), mods = ModsFolder(gameDir);
        var names = Folders(stock).Select(Path.GetFileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return Folders(mods).Where(f => !(names.Contains(Path.GetFileName(f)) && IsRockstar(f))).Concat(Folders(stock).Where(f => !IsRockstar(f)))
            .Where(f => Archives(f).Length > 0).ToList();
    }

    public static string ModsFolder(string gameDir) => Path.Combine(gameDir, "mods", "update", "x64", "dlcpacks");
    static IEnumerable<string> Folders(string dir) => Directory.Exists(dir) ? Directory.EnumerateDirectories(dir).Order(StringComparer.OrdinalIgnoreCase) : [];
    static bool IsRockstar(string folder) => Regex.IsMatch(Path.GetFileName(folder), "^(mp|patch)", RegexOptions.IgnoreCase);

    public static string[] Archives(string folder) => Directory.Exists(folder) ? [.. Directory.GetFiles(folder, "dlc*.rpf").Order(StringComparer.OrdinalIgnoreCase)] : [];

    public static string StampOf(string folder) => string.Join(":", Archives(folder).Select(f => new FileInfo(f)).Select(f => $"{f.Length:x}-{f.LastWriteTimeUtc.Ticks:x}"));

    public static string IdOf(string folder) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(folder).TrimEnd('\\', '/').ToLowerInvariant())))[..12].ToLowerInvariant();

    /// <summary>Lists a pack's heads without unpacking them. Null when it has none.</summary>
    public static HeadPack? Scan(string folder)
    {
        folder = Path.GetFullPath(folder).TrimEnd('\\', '/');
        var pack = new HeadPack { Id = IdOf(folder), Name = Path.GetFileName(folder), Folder = folder, Stamp = StampOf(folder) };
        var shapes = new Dictionary<char, SortedSet<int>> { ['m'] = [], ['f'] = [] }; var skins = new Dictionary<char, SortedSet<int>> { ['m'] = [], ['f'] = [] };
        bool ownNumbers = false; string? unreadable = null;
        foreach (var archive in Archives(folder))
        {
            var rpf = Read(archive);
            if (rpf == null) { unreadable ??= Path.GetFileName(archive); continue; }
            foreach (var entry in GameExtractor.Entries(rpf))
            {
                if (Shape.Match(entry.Path) is { Success: true } a) shapes[Gender(a)].Add(int.Parse(a.Groups[2].Value));
                else if (Skin.Match(entry.Path) is { Success: true } b) skins[Gender(b)].Add(int.Parse(b.Groups[2].Value));
                else if (OwnNumbers.IsMatch(entry.Path)) ownNumbers = true;
                else if (entry.Name.Equals("setup2.xml", StringComparison.OrdinalIgnoreCase) && ReferenceEquals(entry.File, rpf))
                    pack.Order = ReadOrder(Encoding.UTF8.GetString(entry.File.ExtractFile(entry) ?? []));
            }
        }
        pack.Male = new() { Shapes = [.. shapes['m']], Skins = [.. skins['m']] }; pack.Female = new() { Shapes = [.. shapes['f']], Skins = [.. skins['f']] };
        if (shapes.Values.Concat(skins.Values).Any(s => s.Count > 0)) return pack;
        if (ownNumbers) { pack.Problem = "This pack numbers its heads its own way, which the app can’t read yet."; return pack; }
        return unreadable == null ? null : throw new InvalidDataException($"Couldn’t open {pack.Name}\\{unreadable}. The archive may be locked by its author or damaged.");
    }

    public static int ReadOrder(string setup) => Regex.Match(setup, @"<order\s+value=""(-?\d+)""") is { Success: true } m && int.TryParse(m.Groups[1].Value, out int v) ? v : 0;

    /// <summary>The packs the game loads, in order. Commented-out lines don't count.</summary>
    public static List<string> ReadLoadList(string xml) =>
        [.. Regex.Matches(Regex.Replace(xml, "<!--.*?-->", "", RegexOptions.Singleline), @"dlcpacks:[\\/]+([^\\/<]+)", RegexOptions.IgnoreCase).Select(m => m.Groups[1].Value.Trim())];

    /// <summary>Reads dlclist.xml from the mods copy of update.rpf, or from the game's own.</summary>
    public static List<string> LoadList(string gameDir)
    {
        foreach (var archive in new[] { Path.Combine(gameDir, "mods", "update", "update.rpf"), Path.Combine(gameDir, "update", "update.rpf") })
        {
            if (!File.Exists(archive)) continue;
            var entry = GameExtractor.Entries(Read(archive)).FirstOrDefault(e => e.Path.EndsWith(@"\common\data\dlclist.xml", StringComparison.OrdinalIgnoreCase));
            if (entry != null && entry.File.ExtractFile(entry) is { } data) return ReadLoadList(Encoding.UTF8.GetString(data));
        }
        return [];
    }

    /// <summary>Which pack supplies each shape and skin, by head ID. Later packs win, file by file, as in the game.</summary>
    public static (Dictionary<int, string> Shapes, Dictionary<int, string> Skins) Resolve(IEnumerable<HeadPack> packs, bool male)
    {
        Dictionary<int, string> shapes = [], skins = [];
        foreach (var p in packs.Where(p => p.On && p.Problem == null).OrderBy(p => p.Order).ThenBy(p => p.Position).ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase))
        {
            var set = male ? p.Male : p.Female;
            foreach (int i in set.Shapes) shapes[i] = p.Id;
            foreach (int i in set.Skins) skins[i] = p.Id;
        }
        return (shapes, skins);
    }

    public static bool IsCached(HeadPack pack, string cacheDir)
    {
        try
        {
            var path = Path.Combine(cacheDir, pack.Id, "pack.json");
            return File.Exists(path) && JsonDocument.Parse(File.ReadAllText(path)).RootElement.GetProperty("stamp").GetString() == $"v{CacheVersion}:{pack.Stamp}";
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or IOException) { return false; }
    }

    /// <summary>
    /// Writes male.bin and female.bin (for each shape in order: positions, then normals, all float3) and tex/m_046_skin.dds, tex/m_046_normal.dds.
    /// Heads that aren't built on the game's own head are left out and removed from the pack's lists.
    /// </summary>
    public static void Extract(HeadPack pack, string cacheDir, float[] stockHead, Action<double>? report = null)
    {
        string final = Path.Combine(cacheDir, pack.Id), work = final + ".partial";
        if (Directory.Exists(work)) Directory.Delete(work, true);
        Directory.CreateDirectory(Path.Combine(work, "tex"));
        var shapes = new Dictionary<char, SortedDictionary<int, float[]>> { ['m'] = [], ['f'] = [] }; var skins = new Dictionary<char, SortedSet<int>> { ['m'] = [], ['f'] = [] };
        var unfit = new HashSet<(char, int)>();

        var entries = Archives(pack.Folder).SelectMany(a => GameExtractor.Entries(Read(a))).Select(e => (Entry: e, Shape: Shape.Match(e.Path), Skin: Skin.Match(e.Path))).Where(e => e.Shape.Success || e.Skin.Success).ToList();
        int done = 0;
        foreach (var (entry, shape, skin) in entries)
        {
            var match = shape.Success ? shape : skin; char g = Gender(match); int id = int.Parse(match.Groups[2].Value); var name = $"{g}_{id:D3}";
            try
            {
                var data = GameExtractor.ReadEntry(entry);
                if (shape.Success)
                {
                    if (ReadShape(data, stockHead, out var normal) is { } mesh)
                    {
                        shapes[g][id] = mesh; unfit.Remove((g, id));
                        if (normal != null) WriteTexture(work, name + "_normal", normal);
                    }
                    else if (!shapes[g].ContainsKey(id)) unfit.Add((g, id));
                }
                else
                {
                    var textures = GameExtractor.LoadTextures(data);
                    WriteTexture(work, name + "_skin", textures.FirstOrDefault(t => t.Name.StartsWith("head_diff", StringComparison.OrdinalIgnoreCase)) ?? textures[0]);
                    skins[g].Add(id);
                }
            }
            // One damaged file shouldn't cost the user the whole pack.
            catch (Exception e) when (e is not (IOException or OutOfMemoryException or UnauthorizedAccessException)) { unfit.Add((g, id)); }
            report?.Invoke(++done / (double)entries.Count);
        }

        foreach (var (g, file) in new[] { ('m', "male.bin"), ('f', "female.bin") })
        {
            using var bw = new BinaryWriter(File.Create(Path.Combine(work, file)));
            foreach (var mesh in shapes[g].Values) foreach (var v in mesh) bw.Write(v);
        }
        pack.Male = new() { Shapes = [.. shapes['m'].Keys], Skins = [.. skins['m']] }; pack.Female = new() { Shapes = [.. shapes['f'].Keys], Skins = [.. skins['f']] };
        pack.Unfit = unfit.Count;
        if (pack.Male.Shapes.Length + pack.Male.Skins.Length + pack.Female.Shapes.Length + pack.Female.Skins.Length == 0) pack.Problem = "None of its heads fit the game’s MP head mesh.";
        File.WriteAllText(Path.Combine(work, "pack.json"), JsonSerializer.Serialize(new { stamp = $"v{CacheVersion}:{pack.Stamp}" }, Json.Options));
        if (Directory.Exists(final)) Directory.Delete(final, true);
        Directory.Move(work, final);
    }

    /// <summary>Blending mixes heads point by point, so a head only works if its points are in the stock order. Triangles and texture coordinates may differ: the stock ones are used.</summary>
    static float[]? ReadShape(byte[] data, float[] stockHead, out Texture? normal)
    {
        normal = null; int vertices = stockHead.Length / 3;
        var ydd = new YddFile(); ydd.Load(data);
        var drawable = ydd.Drawables[0]; var vd = drawable.DrawableModels.High[0].Geometries[0].VertexData;
        if (vd.VertexCount != vertices) return null;
        var textures = drawable.ShaderGroup?.TextureDictionary?.Textures?.data_items ?? [];
        normal = textures.FirstOrDefault(t => t.Name.StartsWith("head_normal", StringComparison.OrdinalIgnoreCase)) ?? textures.FirstOrDefault(t => t.Name.Contains("normal", StringComparison.OrdinalIgnoreCase));
        var r = new float[vertices * 6]; double off = 0;
        for (int v = 0; v < vertices; v++)
        {
            var p = vd.GetVector3(v, (int)VertexSemantics.Position); var n = vd.GetVector3(v, (int)VertexSemantics.Normal);
            (r[v * 3], r[v * 3 + 1], r[v * 3 + 2]) = (p.X, p.Y, p.Z);
            off += Math.Sqrt(Math.Pow(p.X - stockHead[v * 3], 2) + Math.Pow(p.Y - stockHead[v * 3 + 1], 2) + Math.Pow(p.Z - stockHead[v * 3 + 2], 2));
            (r[(vertices + v) * 3], r[(vertices + v) * 3 + 1], r[(vertices + v) * 3 + 2]) = (n.X, n.Y, n.Z);
        }
        return r.All(float.IsFinite) && off / vertices < MaxDistance ? r : null;
    }

    static char Gender(Match m) => char.ToLowerInvariant(m.Groups[1].Value[0]);

    /// <summary>Opens an archive. Null when its own table of contents can't be read; a broken archive inside it is just skipped.</summary>
    internal static RpfFile? Read(string archive)
    {
        if (!File.Exists(archive)) return null;
        var rpf = new RpfFile(archive, Path.GetFileName(archive));
        rpf.ScanStructure(null, _ => { });
        return rpf.AllEntries == null || rpf.AllEntries.Any(e => e?.Path == null) ? null : rpf;
    }

    static void WriteTexture(string work, string name, Texture t) => File.WriteAllBytes(Path.Combine(work, "tex", name + ".dds"), ToDds(t, MaxTexture));

    /// <summary>A texture as a .dds the page can read, no bigger than <paramref name="max"/> when it has smaller levels to use.</summary>
    internal static byte[] ToDds(Texture t, int max)
    {
        bool packed = t.Format is TextureFormat.D3DFMT_DXT1 or TextureFormat.D3DFMT_DXT5, big = Math.Max(t.Width, t.Height) > max;
        if (packed && (!big || t.Levels > 1 && HasLevels(t)) || t.Format == TextureFormat.D3DFMT_A8R8G8B8 && !big) return Shrink(DDSIO.GetDDSFile(t), max);
        // CodeWalker can't unpack a few odd sizes. Those stay as they are.
        try { return Uncompressed(t, max); } catch (Exception) when (packed) { return Shrink(DDSIO.GetDDSFile(t), max); }
    }

    /// <summary>Some tools store the smaller levels of odd-sized textures (3300 x 3300, say) with the wrong lengths, so only the full size is readable.</summary>
    internal static bool HasLevels(Texture t)
    {
        long bytes = 0; int block = t.Format == TextureFormat.D3DFMT_DXT1 ? 8 : 16;
        for (int l = 0; l < t.Levels; l++) bytes += (long)Math.Max(1, ((t.Width >> l) + 3) / 4) * Math.Max(1, ((t.Height >> l) + 3) / 4) * block;
        return (t.Data?.FullData?.Length ?? 0) >= bytes - 64;
    }

    /// <summary>Other formats are unpacked to plain 32-bit colour, which the page can always read.</summary>
    static byte[] Uncompressed(Texture t, int max)
    {
        int width = t.Width, height = t.Height; var pixels = DDSIO.GetPixels(t, 0);
        // A graphics card reads this format as black, with the value as how solid it is. CodeWalker gives solid grey.
        if (t.Format == TextureFormat.D3DFMT_A8) for (int i = 0; i < pixels.Length; i += 4) (pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]) = (0, 0, 0, pixels[i]);
        while (Math.Max(width, height) > max && Math.Min(width, height) > 1) (pixels, width, height) = (Halve(pixels, width, height), width / 2, height / 2);
        var dds = new byte[128 + pixels.Length];
        void Put(int at, uint v) => BinaryPrimitives.WriteUInt32LittleEndian(dds.AsSpan(at), v);
        Put(0, 0x20534444); Put(4, 124); Put(8, 0x100F); Put(12, (uint)height); Put(16, (uint)width); Put(20, (uint)width * 4); Put(28, 1);
        Put(76, 32); Put(80, 0x41); Put(88, 32); Put(92, 0xFF0000); Put(96, 0xFF00); Put(100, 0xFF); Put(104, 0xFF000000); Put(108, 0x1000);
        pixels.CopyTo(dds, 128);
        return dds;
    }

    /// <summary>Averages every 2 x 2 pixels. See-through pixels don't count towards the colour, or strands would get dark edges.</summary>
    static byte[] Halve(byte[] px, int width, int height)
    {
        int w = width / 2, h = height / 2; var small = new byte[w * h * 4];
        Parallel.For(0, h, y =>
        {
            for (int x = 0; x < w; x++)
            {
                int a = (y * 2 * width + x * 2) * 4, b = a + 4, c = a + width * 4, d = c + 4, at = (y * w + x) * 4, sum = px[a + 3] + px[b + 3] + px[c + 3] + px[d + 3];
                for (int i = 0; i < 3; i++) small[at + i] = (byte)(sum == 0 ? (px[a + i] + px[b + i] + px[c + i] + px[d + i]) / 4 : (px[a + i] * px[a + 3] + px[b + i] * px[b + 3] + px[c + i] * px[c + 3] + px[d + i] * px[d + 3]) / sum);
                small[at + 3] = (byte)(sum / 4);
            }
        });
        return small;
    }

    /// <summary>Drops the largest mip levels until the texture is no bigger than <paramref name="max"/>. Without smaller levels it stays as it is.</summary>
    public static byte[] Shrink(byte[] dds, int max)
    {
        uint Get(int at) => BinaryPrimitives.ReadUInt32LittleEndian(dds.AsSpan(at));
        int height = (int)Get(12), width = (int)Get(16), levels = Math.Max(1, (int)Get(28)), skip = 0;
        var code = Encoding.ASCII.GetString(dds, 84, 4);
        if (code is not ("DXT1" or "DXT5")) return dds;
        int Size(int w, int h) => Math.Max(1, (w + 3) / 4) * Math.Max(1, (h + 3) / 4) * (code == "DXT1" ? 8 : 16);
        while (Math.Max(width, height) > max && levels > 1) { skip += Size(width, height); width = Math.Max(1, width / 2); height = Math.Max(1, height / 2); levels--; }
        if (skip == 0) return dds;
        var small = new byte[dds.Length - skip];
        dds.AsSpan(0, 128).CopyTo(small); dds.AsSpan(128 + skip).CopyTo(small.AsSpan(128));
        void Put(int at, int v) => BinaryPrimitives.WriteInt32LittleEndian(small.AsSpan(at), v);
        Put(12, height); Put(16, width); Put(20, Size(width, height)); Put(28, levels);
        return small;
    }
}
