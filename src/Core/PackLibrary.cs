using System.Collections.Concurrent;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using CodeWalker.GameFiles;

namespace MpFaceCreator;

/// <summary>Where a file sits inside an archive, so it can be read again without opening the archive's table of contents.</summary>
public sealed record PackFile(string Archive, long Offset, int Size, uint System, uint Graphics);

/// <summary>
/// What the packs the game loads add to faces: hair and masks (GarmentLibrary.cs), makeup, beards and eyebrows (MakeupLibrary.cs), and tattoos (TattooLibrary.cs).
/// All of it depends on the load order, so it is worked out in one pass through the packs and kept until one of them changes.
/// </summary>
public sealed partial class PackLibrary
{
    /// <summary>Raise when the index layout or the rules for numbers and load order change.</summary>
    const int IndexVersion = 6;

    sealed class Index
    {
        public string Stamp { get; set; } = "";
        public GarmentSet[] Male { get; set; } = [];
        public GarmentSet[] Female { get; set; } = [];
        public GarmentSet[] MaleMasks { get; set; } = [];
        public GarmentSet[] FemaleMasks { get; set; } = [];
        public string[] Unreadable { get; set; } = [];
        /// <summary>The user's choice in Settings, kept when the rest is worked out again.</summary>
        public bool MakeupOn { get; set; } = true;
        /// <summary>One list for each overlay category. Null when the game's list couldn't be read.</summary>
        public MakeupItem[][]? Makeup { get; set; }
        public TattooList Tattoos { get; set; } = new();
    }

    readonly object gate = new();
    readonly string file, gameCache;
    Index? index;
    bool busy; string step = ""; double fraction; string? error;

    public PackLibrary(string dataDir, string gameCache)
    {
        file = Path.Combine(dataDir, "packs.json"); this.gameCache = gameCache;
        try { if (File.Exists(file)) index = JsonSerializer.Deserialize<Index>(File.ReadAllText(file), Json.Options); }
        catch (Exception e) when (e is JsonException or IOException) { index = null; }
        try { File.Delete(Path.Combine(dataDir, "hair.json")); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }   // this app's list from before makeup was added
    }

    public object View()
    {
        lock (gate)
        {
            // For the page each style is just its number of textures, or 0 for a slot without a mesh.
            object Sets(GarmentSet[]? sets) => (sets ?? []).Select(s => new { s.Name, s.Pack, s.Stock, s.Start, styles = s.Styles.Select(h => h.Mesh == null ? 0 : Math.Max(1, h.Textures.Length)), standardHead = s.Styles.Select(h => h.StandardHead) });
            return new { busy, step, fraction, error, ready = index != null, stamp = index == null ? "" : StampId(index.Stamp), unreadable = index?.Unreadable ?? [], male = Sets(index?.Male), female = Sets(index?.Female), masks = new { male = Sets(index?.MaleMasks), female = Sets(index?.FemaleMasks) }, makeup = MakeupView(), tattoos = TattooView() };
        }
    }

    static string StampId(string stamp) => JenkHash.GenHash(stamp).ToString("x8");

    /// <summary>Works everything out again if a pack, the load order or the game changed since last time.</summary>
    public void Refresh(string gameDir)
    {
        lock (gate) { if (busy) return; busy = true; error = null; (step, fraction) = ("Checking your packs", 0); }
        Task.Run(() =>
        {
            string? failure = null;
            try
            {
                var stamp = StampOf(gameDir);
                if (index?.Stamp != stamp)
                {
                    GTA5Keys.LoadFromPath(gameDir, false, null);
                    var fresh = Build(gameDir, (s, f) => { lock (gate) (step, fraction) = (s, f); }); fresh.Stamp = stamp;
                    lock (gate) { fresh.MakeupOn = index?.MakeupOn ?? true; index = fresh; Save(); }
                }
            }
            catch (Exception e) { failure = "Couldn’t read what your packs add. " + (e is AggregateException a ? a.Flatten().InnerExceptions[0] : e).Message; }
            lock (gate) { busy = false; error = failure; }
        });
    }

    void Save() { File.WriteAllText(file + ".tmp", JsonSerializer.Serialize(index, Json.Options)); File.Move(file + ".tmp", file, true); }

    static T Load<T>(PackFile f) where T : class, PackedFile, new()
    {
        using var stream = new FileStream(f.Archive, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        stream.Position = f.Offset + 16;   // a resource starts with a 16-byte header, then compressed data
        var packed = new byte[f.Size - 16]; stream.ReadExactly(packed);
        using var plain = new MemoryStream(); using (var inflate = new DeflateStream(new MemoryStream(packed), CompressionMode.Decompress)) inflate.CopyTo(plain);
        var r = new T(); r.Load(plain.ToArray(), new RpfResourceFileEntry { Name = "", NameLower = "", SystemFlags = f.System, GraphicsFlags = f.Graphics });
        return r;
    }

    sealed class Pack
    {
        public string Name = ""; public int Position, Order; public bool Stock, Bad;
        public string Setup = "", Content = "";
        public readonly Dictionary<string, string> Metas = new(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, int[]> Sets = new(StringComparer.OrdinalIgnoreCase);     // "hair\set": textures per style
        public readonly Dictionary<string, PackFile> Files = new(StringComparer.OrdinalIgnoreCase); // "hair\set\012" or "hair\set\012\a"
        public readonly Dictionary<string, PackFile> Faces = new(StringComparer.OrdinalIgnoreCase); // textures that aren't clothes, by name
        public readonly Dictionary<string, string> Tattoos = new(StringComparer.OrdinalIgnoreCase);  // tattoo lists by file name
    }

    /// <summary>What the game's main archives are called in the list of packs.</summary>
    const string Base = "GTA V";

    Index Build(string gameDir, Action<string, double> report)
    {
        string? First(params string[] paths) => paths.Select(p => Path.Combine(gameDir, p)).FirstOrDefault(File.Exists);
        report("Reading the game’s pack list", 0);
        var update = HeadPacks.Read(First(@"mods\update\update.rpf", @"update\update.rpf") ?? "") ?? throw new InvalidDataException("update.rpf couldn’t be opened.");
        var patches = GameExtractor.Entries(update).ToList();
        var listed = patches.FirstOrDefault(e => e.Path.EndsWith(@"\common\data\dlclist.xml", StringComparison.OrdinalIgnoreCase)) ?? throw new InvalidDataException("update.rpf has no dlclist.xml.");
        var names = LoadList(Encoding.UTF8.GetString(listed.File.ExtractFile(listed)));

        var overlays = ReadOverlayList(patches, First(@"mods\common.rpf", "common.rpf"));
        static void Take(Pack pack, RpfFileEntry e) { TakeGarments(pack, e); TakeOverlay(pack, e); TakeTattoos(pack, e); }

        // The oldest packs and the first hair of all are in the game's main archives.
        var basic = new Pack { Name = Base, Position = -1, Order = int.MinValue, Stock = true };
        var main = new[] { "x64v.rpf", "x64w.rpf" }.Select(n => HeadPacks.Read(First(Path.Combine("mods", n), n) ?? "")).SelectMany(r => GameExtractor.Entries(r)).ToList();
        foreach (var e in main.Where(e => !e.Path.Contains(@"\dlcpacks\", StringComparison.OrdinalIgnoreCase))) Take(basic, e);
        foreach (var e in patches.Where(e => !e.Path.Contains(@"\dlc_patch\", StringComparison.OrdinalIgnoreCase))) TakeTattoos(basic, e);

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
            report($"Reading packs: {name}", Interlocked.Increment(ref done) / (double)names.Count);
        });

        var ordered = packs.OrderBy(p => p.Order).ThenBy(p => p.Position).Prepend(basic).ToList();
        report("Reading makeup, beards and eyebrows", 1);
        // When packs share a texture's name, the one loaded last is used.
        var textures = new Dictionary<string, (PackFile File, string Pack)>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in ordered) foreach (var (name, f) in p.Faces) textures[name] = (f, p.Name);
        return new Index { Male = Number(ordered, 'm', "hair"), Female = Number(ordered, 'f', "hair"), MaleMasks = Number(ordered, 'm', "berd"), FemaleMasks = Number(ordered, 'f', "berd"), Unreadable = [.. packs.Where(p => p.Bad).Select(p => p.Name)], Makeup = overlays == null ? null : BuildMakeup(overlays, textures, Path.Combine(gameDir, "mods")), Tattoos = BuildTattoos(ordered, textures, TattooNames(gameDir)) };
    }

    /// <summary>The packs in dlclist.xml. "platform:" means the pack is inside x64w.rpf.</summary>
    public static List<(string Name, bool InMain)> LoadList(string xml) =>
        [.. Regex.Matches(Regex.Replace(xml, "<!--.*?-->", "", RegexOptions.Singleline), @"(platform:[\\/]+)?dlcpacks:?[\\/]+([^\\/<\s]+)", RegexOptions.IgnoreCase).Select(m => (m.Groups[2].Value, m.Groups[1].Success))];

    /// <summary>A pack's archives. The mods folder replaces them one by one, so the others still come from the game's own folder.</summary>
    static IEnumerable<string> Archives(string gameDir, string pack) =>
        HeadPacks.Archives(Path.Combine(HeadPacks.ModsFolder(gameDir), pack)).Concat(HeadPacks.Archives(Path.Combine(gameDir, "update", "x64", "dlcpacks", pack)))
            .DistinctBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase);

    static PackFile? Locate(RpfFileEntry e) => e is RpfResourceFileEntry { FileSize: > 16 } r
        ? new PackFile(r.File.GetPhysicalFilePath(), r.File.StartPos + r.FileOffset * 512L, (int)r.FileSize, r.SystemFlags, r.GraphicsFlags) : null;

    /// <summary>Menyoo's list of tattoos, which has readable names for many of them.</summary>
    static string TattooNames(string gameDir) => Path.Combine(gameDir, "menyooStuff", "PedDecalOverlays.xml");

    /// <summary>Changes when any archive that can hold hair, masks, makeup or tattoos, the load order, Menyoo's tattoo names or the app's cache changes.</summary>
    static string StampOf(string gameDir)
    {
        var folders = new[] { HeadPacks.ModsFolder(gameDir), Path.Combine(gameDir, "update", "x64", "dlcpacks") }.Where(Directory.Exists).SelectMany(Directory.GetDirectories).SelectMany(HeadPacks.Archives);
        var main = new[] { "x64v.rpf", "x64w.rpf", "common.rpf", @"update\update.rpf" }.SelectMany(f => new[] { Path.Combine(gameDir, "mods", f), Path.Combine(gameDir, f) }).Where(File.Exists);
        var all = string.Join("|", folders.Concat(main).Concat(new[] { TattooNames(gameDir) }.Where(File.Exists)).Select(f => new FileInfo(f)).Select(f => $"{Path.GetRelativePath(gameDir, f.FullName).ToLowerInvariant()}:{f.Length:x}:{f.LastWriteTimeUtc.Ticks:x}").Order(StringComparer.Ordinal));
        return $"v{IndexVersion}.{GameExtractor.CacheVersion}:{Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(gameDir.ToLowerInvariant() + all)))}";
    }
}
