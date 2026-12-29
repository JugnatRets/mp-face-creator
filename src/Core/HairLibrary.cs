using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using CodeWalker.GameFiles;

namespace MpFaceCreator;

/// <summary>Where a file sits inside an archive, so it can be read again without opening the archive's table of contents.</summary>
public sealed record HairFile(string Archive, long Offset, int Size, uint System, uint Graphics);

/// <summary>One hair number: its mesh (none for an empty slot) and its textures in letter order.</summary>
public sealed class HairStyle
{
    public HairFile? Mesh { get; set; }
    public HairFile?[] Textures { get; set; } = [];
}

/// <summary>A run of hair numbers that comes from one clothing set.</summary>
public sealed class HairSet
{
    /// <summary>The set's name in the game, such as mp_m_freemode_01_mp_m_bikerdlc_01.</summary>
    public string Name { get; set; } = "";
    public string Pack { get; set; } = "";
    /// <summary>Comes with the game rather than from a mod.</summary>
    public bool Stock { get; set; }
    /// <summary>The hair number of the first style.</summary>
    public int Start { get; set; }
    public HairStyle[] Styles { get; set; } = [];
}

/// <summary>
/// Hair numbers are positions in one long list: the game's own hair, then the hair of every clothing set the installed packs register, in load order.
/// So the same number can mean another style on another PC. This works the list out from the user's own packs and reads single styles from them.
/// </summary>
public sealed class HairLibrary
{
    /// <summary>Raise when the index layout or the numbering rules change.</summary>
    const int IndexVersion = 1;

    sealed class Index
    {
        public string Stamp { get; set; } = "";
        public HairSet[] Male { get; set; } = [];
        public HairSet[] Female { get; set; } = [];
        public string[] Unreadable { get; set; } = [];
    }

    readonly object gate = new();
    readonly string file;
    Index? index;
    bool busy; string step = ""; double fraction; string? error;

    public HairLibrary(string dataDir)
    {
        file = Path.Combine(dataDir, "hair.json");
        try { if (File.Exists(file)) index = JsonSerializer.Deserialize<Index>(File.ReadAllText(file), Json.Options); }
        catch (Exception e) when (e is JsonException or IOException) { index = null; }
    }

    public object View()
    {
        lock (gate)
        {
            // For the page each style is just its number of textures, or 0 for a slot without a mesh.
            object Sets(HairSet[]? sets) => (sets ?? []).Select(s => new { s.Name, s.Pack, s.Stock, s.Start, styles = s.Styles.Select(h => h.Mesh == null ? 0 : Math.Max(1, h.Textures.Length)) });
            return new { busy, step, fraction, error, ready = index != null, stamp = index == null ? "" : StampId(index.Stamp), unreadable = index?.Unreadable ?? [], male = Sets(index?.Male), female = Sets(index?.Female) };
        }
    }

    static string StampId(string stamp) => JenkHash.GenHash(stamp).ToString("x8");

    /// <summary>Works the list out again if a pack, the load order or the game changed since last time.</summary>
    public void Refresh(string gameDir)
    {
        lock (gate) { if (busy) return; busy = true; error = null; (step, fraction) = ("Checking hair", 0); }
        Task.Run(() =>
        {
            string? failure = null;
            try
            {
                var stamp = StampOf(gameDir);
                if (index?.Stamp != stamp)
                {
                    GTA5Keys.LoadFromPath(gameDir, false, null);
                    var (male, female, bad) = Build(gameDir, (s, f) => { lock (gate) (step, fraction) = (s, f); });
                    var fresh = new Index { Stamp = stamp, Male = male, Female = female, Unreadable = bad };
                    File.WriteAllText(file + ".tmp", JsonSerializer.Serialize(fresh, Json.Options)); File.Move(file + ".tmp", file, true);
                    lock (gate) index = fresh;
                }
            }
            catch (Exception e) { failure = "Couldn’t read the hair list. " + (e is AggregateException a ? a.Flatten().InnerExceptions[0] : e).Message; }
            lock (gate) { busy = false; error = failure; }
        });
    }

    /// <summary>One hairstyle packed for the page (see <see cref="HairModel"/>). Null when the number is empty or not in the list.</summary>
    public byte[]? Read(bool male, int id, int texture, int maxTexture)
    {
        HairStyle? style;
        lock (gate) style = Find(male ? index?.Male : index?.Female, id);
        if (style?.Mesh == null) return null;
        var skin = style.Textures.ElementAtOrDefault(texture) ?? style.Textures.FirstOrDefault(t => t != null);
        try { return HairModel.Pack(Load<YddFile>(style.Mesh), skin == null ? null : Load<YtdFile>(skin), maxTexture); }
        // A pack that was changed while the app is open no longer has its files where the index says.
        catch (Exception e) when (e is not OutOfMemoryException) { throw new InvalidDataException($"Hair {id} couldn’t be read. Its file may be damaged, or the pack changed while the app was open.", e); }
    }

    static HairStyle? Find(HairSet[]? sets, int id) => sets?.FirstOrDefault(s => id >= s.Start && id < s.Start + s.Styles.Length) is { } set ? set.Styles[id - set.Start] : null;

    static T Load<T>(HairFile f) where T : class, PackedFile, new()
    {
        using var stream = new FileStream(f.Archive, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        stream.Position = f.Offset + 16;   // a resource starts with a 16-byte header, then compressed data
        var packed = new byte[f.Size - 16]; stream.ReadExactly(packed);
        using var plain = new MemoryStream(); using (var inflate = new DeflateStream(new MemoryStream(packed), CompressionMode.Decompress)) inflate.CopyTo(plain);
        var r = new T(); r.Load(plain.ToArray(), new RpfResourceFileEntry { Name = "", NameLower = "", SystemFlags = f.System, GraphicsFlags = f.Graphics });
        return r;
    }

    // ---------- building the list ----------

    static readonly Regex Mesh = new(@"\\(mp_[mf]_freemode_01[^\\]*)\\hair_(\d{3})_[a-z]\.ydd$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static readonly Regex Skin = new(@"\\(mp_[mf]_freemode_01[^\\]*)\\hair_diff_(\d{3})_([a-z])_\w+\.ytd$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static readonly Regex Variations = new(@"^mp_[mf]_freemode_01.*\.ymt$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    sealed class Pack
    {
        public string Name = ""; public int Position, Order; public bool Stock, Bad;
        public string Setup = "", Content = "";
        public readonly Dictionary<string, string> Metas = new(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, int[]> Sets = new(StringComparer.OrdinalIgnoreCase);     // set name: textures per hair
        public readonly Dictionary<string, HairFile> Files = new(StringComparer.OrdinalIgnoreCase); // "set\012" or "set\012\a"
    }

    static (HairSet[] Male, HairSet[] Female, string[] Unreadable) Build(string gameDir, Action<string, double> report)
    {
        string? First(params string[] paths) => paths.Select(p => Path.Combine(gameDir, p)).FirstOrDefault(File.Exists);
        report("Reading the game’s pack list", 0);
        var update = HeadPacks.Read(First(@"mods\update\update.rpf", @"update\update.rpf") ?? "") ?? throw new InvalidDataException("update.rpf couldn’t be opened.");
        var patches = GameExtractor.Entries(update).ToList();
        var listed = patches.FirstOrDefault(e => e.Path.EndsWith(@"\common\data\dlclist.xml", StringComparison.OrdinalIgnoreCase)) ?? throw new InvalidDataException("update.rpf has no dlclist.xml.");
        var names = LoadList(Encoding.UTF8.GetString(listed.File.ExtractFile(listed)));

        // The oldest packs and the first hair of all are in the game's main archives.
        var basic = new Pack { Name = "GTA V", Position = -1, Order = int.MinValue, Stock = true };
        var main = new[] { "x64v.rpf", "x64w.rpf" }.Select(n => HeadPacks.Read(First(Path.Combine("mods", n), n) ?? "")).SelectMany(r => GameExtractor.Entries(r)).ToList();
        foreach (var e in main.Where(e => !e.Path.Contains(@"\dlcpacks\", StringComparison.OrdinalIgnoreCase))) Take(basic, e);

        var packs = new Pack[names.Count]; int done = 0;
        // Two at a time: more only makes a hard drive jump around.
        Parallel.For(0, names.Count, new ParallelOptions { MaxDegreeOfParallelism = 2 }, i =>
        {
            var (name, inMain) = names[i]; var pack = packs[i] = new Pack { Name = name, Position = i };
            var stockFolder = Path.Combine(gameDir, "update", "x64", "dlcpacks", name);
            pack.Stock = inMain || Directory.Exists(stockFolder) && Regex.IsMatch(name, "^(mp|patch|sp)", RegexOptions.IgnoreCase);
            if (inMain) foreach (var e in main.Where(e => e.Path.Contains($@"\dlcpacks\{name}\", StringComparison.OrdinalIgnoreCase))) lock (main) Take(pack, e);
            if (!inMain)
                foreach (var archive in Archives(gameDir, name))
                {
                    var rpf = HeadPacks.Read(archive);
                    if (rpf == null) pack.Bad = true; else foreach (var e in GameExtractor.Entries(rpf)) Take(pack, e);
                }
            // update.rpf holds newer copies of some packs' lists. They come last, so they replace the pack's own.
            foreach (var e in patches.Where(e => e.Path.Contains($@"\dlc_patch\{name}\", StringComparison.OrdinalIgnoreCase))) lock (update) Take(pack, e);
            pack.Order = HeadPacks.ReadOrder(pack.Setup);
            report($"Reading hair: {name}", Interlocked.Increment(ref done) / (double)names.Count);
        });

        var ordered = packs.OrderBy(p => p.Order).ThenBy(p => p.Position).Prepend(basic).ToList();
        return (Number(ordered, 'm'), Number(ordered, 'f'), [.. packs.Where(p => p.Bad).Select(p => p.Name)]);
    }

    /// <summary>The packs in dlclist.xml. "platform:" means the pack is inside x64w.rpf.</summary>
    public static List<(string Name, bool InMain)> LoadList(string xml) =>
        [.. Regex.Matches(Regex.Replace(xml, "<!--.*?-->", "", RegexOptions.Singleline), @"(platform:[\\/]+)?dlcpacks:?[\\/]+([^\\/<\s]+)", RegexOptions.IgnoreCase).Select(m => (m.Groups[2].Value, m.Groups[1].Success))];

    /// <summary>A pack's archives. The mods folder replaces them one by one, so the others still come from the game's own folder.</summary>
    static IEnumerable<string> Archives(string gameDir, string pack) =>
        HeadPacks.Archives(Path.Combine(HeadPacks.ModsFolder(gameDir), pack)).Concat(HeadPacks.Archives(Path.Combine(gameDir, "update", "x64", "dlcpacks", pack)))
            .DistinctBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase);

    static void Take(Pack pack, RpfFileEntry entry)
    {
        string Text() => Encoding.UTF8.GetString(entry.File.ExtractFile(entry) ?? []);
        var name = entry.NameLower ?? entry.Name.ToLowerInvariant();
        if (name.EndsWith(".ydd") && Mesh.Match(entry.Path) is { Success: true } m) { if (Locate(entry) is { } f) pack.Files[$@"{m.Groups[1].Value}\{m.Groups[2].Value}"] = f; }
        else if (name.EndsWith(".ytd") && Skin.Match(entry.Path) is { Success: true } t) { if (Locate(entry) is { } f) pack.Files[$@"{t.Groups[1].Value}\{t.Groups[2].Value}\{t.Groups[3].Value}"] = f; }
        else if (name == "setup2.xml") pack.Setup = Text();
        else if (name == "content.xml") pack.Content = Text();
        else if (name.EndsWith(".meta") && name.Contains("freemode_01")) pack.Metas[name] = Text();
        else if (Variations.IsMatch(name))
            try
            {
                var ped = new PedFile(); ped.Load(entry.File.ExtractFile(entry), entry);
                pack.Sets[Path.GetFileNameWithoutExtension(name)] = [.. (ped.VariationInfo?.GetComponentData(2)?.DrawblData3 ?? []).Select(d => d.TexData?.Length ?? 0)];
            }
            catch (Exception e) when (e is not OutOfMemoryException) { pack.Bad = true; }
    }

    static HairFile? Locate(RpfFileEntry e) => e is RpfResourceFileEntry { FileSize: > 16 } r
        ? new HairFile(r.File.GetPhysicalFilePath(), r.File.StartPos + r.FileOffset * 512L, (int)r.FileSize, r.SystemFlags, r.GraphicsFlags) : null;

    /// <summary>Lines the sets up the way the game does. When packs share a set or a file, the one loaded last is used.</summary>
    static HairSet[] Number(List<Pack> packs, char gender)
    {
        var own = $"mp_{gender}_freemode_01"; var counts = new Dictionary<string, int[]>(StringComparer.OrdinalIgnoreCase); var files = new Dictionary<string, HairFile>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in packs) { foreach (var (k, v) in p.Sets) counts[k] = v; foreach (var (k, v) in p.Files) files[k] = v; }
        var sets = new List<HairSet>(); int next = 0;
        void Add(string set, Pack pack)
        {
            var textures = counts.GetValueOrDefault(set) ?? []; if (textures.Length == 0) return;
            sets.Add(new HairSet
            {
                Name = set, Pack = pack.Name, Stock = pack.Stock, Start = next,
                Styles = [.. textures.Select((n, i) => new HairStyle { Mesh = files.GetValueOrDefault($@"{set}\{i:D3}"), Textures = [.. Enumerable.Range(0, Math.Min(n, 26)).Select(t => files.GetValueOrDefault($@"{set}\{i:D3}\{(char)('a' + t)}"))] })],
            });
            next += textures.Length;
        }
        Add(own, packs[0]);
        foreach (var pack in packs) foreach (var set in Registered(pack)) if (set.StartsWith(own + "_", StringComparison.OrdinalIgnoreCase)) Add(set, pack);
        return [.. sets];
    }

    /// <summary>The clothing sets a pack adds: content.xml names shop files, and each shop file names its set.</summary>
    static IEnumerable<string> Registered(Pack pack)
    {
        foreach (Match item in Regex.Matches(pack.Content, "<Item>(.*?)</Item>", RegexOptions.Singleline))
        {
            if (!item.Value.Contains("SHOP_PED_APPAREL", StringComparison.OrdinalIgnoreCase)) continue;
            var shop = Regex.Match(item.Value, @"<filename>\s*([^<]*?)\s*</filename>", RegexOptions.IgnoreCase).Groups[1].Value.Split('/', '\\')[^1];
            if (pack.Metas.TryGetValue(shop, out var meta) && Regex.Match(meta, @"<fullDlcName>\s*([^<]*?)\s*</fullDlcName>") is { Success: true } full) yield return full.Groups[1].Value.ToLowerInvariant();
        }
    }

    /// <summary>Changes when any archive that can hold hair or the load order changes.</summary>
    static string StampOf(string gameDir)
    {
        var folders = new[] { HeadPacks.ModsFolder(gameDir), Path.Combine(gameDir, "update", "x64", "dlcpacks") }.Where(Directory.Exists).SelectMany(Directory.GetDirectories).SelectMany(HeadPacks.Archives);
        var main = new[] { "x64v.rpf", "x64w.rpf", @"update\update.rpf" }.SelectMany(f => new[] { Path.Combine(gameDir, "mods", f), Path.Combine(gameDir, f) }).Where(File.Exists);
        var all = string.Join("|", folders.Concat(main).Select(f => new FileInfo(f)).Select(f => $"{Path.GetRelativePath(gameDir, f.FullName).ToLowerInvariant()}:{f.Length:x}:{f.LastWriteTimeUtc.Ticks:x}").Order(StringComparer.Ordinal));
        return $"v{IndexVersion}:{Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(gameDir.ToLowerInvariant() + all)))}";
    }
}
