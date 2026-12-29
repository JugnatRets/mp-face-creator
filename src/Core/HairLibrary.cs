using System.Text;
using System.Text.RegularExpressions;
using CodeWalker.GameFiles;

namespace MpFaceCreator;

/// <summary>One hair number: its mesh (none for an empty slot) and its textures in letter order.</summary>
public sealed class HairStyle
{
    public PackFile? Mesh { get; set; }
    public PackFile?[] Textures { get; set; } = [];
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
public sealed partial class PackLibrary
{
    /// <summary>One hairstyle packed for the page (see <see cref="HairModel"/>). Null when the number is empty or not in the list.</summary>
    public byte[]? ReadHair(bool male, int id, int texture, int maxTexture)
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

    // ---------- building the list ----------

    static readonly Regex Mesh = new(@"\\(mp_[mf]_freemode_01[^\\]*)\\hair_(\d{3})_[a-z]\.ydd$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static readonly Regex Skin = new(@"\\(mp_[mf]_freemode_01[^\\]*)\\hair_diff_(\d{3})_([a-z])_\w+\.ytd$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static readonly Regex Variations = new(@"^mp_[mf]_freemode_01.*\.ymt$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    static void TakeHair(Pack pack, RpfFileEntry entry)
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

    /// <summary>Lines the sets up the way the game does. When packs share a set or a file, the one loaded last is used.</summary>
    static HairSet[] Number(List<Pack> packs, char gender)
    {
        var own = $"mp_{gender}_freemode_01"; var counts = new Dictionary<string, int[]>(StringComparer.OrdinalIgnoreCase); var files = new Dictionary<string, PackFile>(StringComparer.OrdinalIgnoreCase);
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
}
