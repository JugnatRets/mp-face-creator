using System.Text;
using System.Text.RegularExpressions;
using CodeWalker.GameFiles;

namespace MpFaceCreator;

/// <summary>One hair or mask number: its mesh (none for an empty slot) and its textures in letter order.</summary>
public sealed class Garment
{
    public PackFile? Mesh { get; set; }
    public PackFile?[] Textures { get; set; } = [];
    /// <summary>One bit for each texture GTA Online puts a standard head under, so that faces don't stick out of the mask.</summary>
    public uint StandardHead { get; set; }
}

/// <summary>A run of hair or mask numbers that comes from one clothing set.</summary>
public sealed class GarmentSet
{
    /// <summary>The set's name in the game, such as mp_m_freemode_01_mp_m_bikerdlc_01.</summary>
    public string Name { get; set; } = "";
    public string Pack { get; set; } = "";
    /// <summary>Comes with the game rather than from a mod.</summary>
    public bool Stock { get; set; }
    /// <summary>The number of the first style.</summary>
    public int Start { get; set; }
    public Garment[] Styles { get; set; } = [];
}

/// <summary>
/// Hair numbers are positions in one long list: the game's own hair, then the hair of every clothing set the installed packs register, in load order. Masks work the same way.
/// So the same number can mean another style on another PC. This works the list out from the user's own packs and reads single styles from them.
/// </summary>
public sealed partial class PackLibrary
{
    /// <summary>One hairstyle or mask packed for the page (see <see cref="GarmentModel"/>). Null when the number is empty or not in the list.</summary>
    public byte[]? ReadGarment(bool mask, bool male, int id, int texture, int maxTexture)
    {
        Garment? style;
        lock (gate) style = Find((mask, male) switch { (false, true) => index?.Male, (false, false) => index?.Female, (true, true) => index?.MaleMasks, _ => index?.FemaleMasks }, id);
        if (style?.Mesh == null) return null;
        var skin = style.Textures.ElementAtOrDefault(texture) ?? style.Textures.FirstOrDefault(t => t != null);
        try { return GarmentModel.Pack(Load<YddFile>(style.Mesh), skin == null ? null : Load<YtdFile>(skin), maxTexture, hair: !mask); }
        // A pack that was changed while the app is open no longer has its files where the index says.
        catch (Exception e) when (e is not OutOfMemoryException) { throw new InvalidDataException($"{(mask ? "Mask" : "Hair")} {id} couldn’t be read. Its file may be damaged, or the pack changed while the app was open.", e); }
    }

    static Garment? Find(GarmentSet[]? sets, int id) => sets?.FirstOrDefault(s => id >= s.Start && id < s.Start + s.Styles.Length) is { } set ? set.Styles[id - set.Start] : null;

    // ---------- building the list ----------

    static readonly Regex Mesh = new(@"\\(mp_[mf]_freemode_01[^\\]*)\\(hair|berd)_(\d{3})_[a-z]\.ydd$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static readonly Regex Skin = new(@"\\(mp_[mf]_freemode_01[^\\]*)\\(hair|berd)_diff_(\d{3})_([a-z])_\w+\.ytd$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static readonly Regex Variations = new(@"^mp_[mf]_freemode_01.*\.ymt$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>Files too small to hold anything: what is only on the newest consoles is a file of 497 bytes, and the "no mask" slots (0, 73 and 120) have a speck of up to 2840 bytes.</summary>
    const int Placeholder = 600, NoMask = 4096;

    /// <summary>What the two are called in file names, and their place in a clothing set. "berd" is for beards, but the game keeps masks there.</summary>
    static readonly (string Name, int Component)[] Kinds = [("hair", 2), ("berd", 1)];

    static void TakeGarments(Pack pack, RpfFileEntry entry)
    {
        string Text() => Encoding.UTF8.GetString(entry.File.ExtractFile(entry) ?? []);
        var name = entry.NameLower ?? entry.Name.ToLowerInvariant();
        if (name.EndsWith(".ydd") && Mesh.Match(entry.Path) is { Success: true } m) { if (Locate(entry) is { } f && f.Size >= (m.Groups[2].Value[0] is 'b' or 'B' ? NoMask : Placeholder)) pack.Files[$@"{m.Groups[2].Value}\{m.Groups[1].Value}\{m.Groups[3].Value}"] = f; }
        else if (name.EndsWith(".ytd") && Skin.Match(entry.Path) is { Success: true } t) { if (Locate(entry) is { } f) pack.Files[$@"{t.Groups[2].Value}\{t.Groups[1].Value}\{t.Groups[3].Value}\{t.Groups[4].Value}"] = f; }
        else if (name == "setup2.xml") pack.Setup = Text();
        else if (name == "content.xml") pack.Content = Text();
        else if (name.EndsWith(".meta") && name.Contains("freemode_01")) pack.Metas[name] = Text();
        else if (Variations.IsMatch(name))
            try
            {
                var ped = new PedFile(); ped.Load(entry.File.ExtractFile(entry), entry);
                foreach (var (kind, component) in Kinds) pack.Sets[$@"{kind}\{Path.GetFileNameWithoutExtension(name)}"] = [.. (ped.VariationInfo?.GetComponentData(component)?.DrawblData3 ?? []).Select(d => d.TexData?.Length ?? 0)];
            }
            catch (Exception e) when (e is not OutOfMemoryException) { pack.Bad = true; }
    }

    /// <summary>Lines the sets up the way the game does. When packs share a set or a file, the one loaded last is used.</summary>
    static GarmentSet[] Number(List<Pack> packs, char gender, string kind)
    {
        var own = $"mp_{gender}_freemode_01"; var counts = new Dictionary<string, int[]>(StringComparer.OrdinalIgnoreCase); var files = new Dictionary<string, PackFile>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in packs) { foreach (var (k, v) in p.Sets) counts[k] = v; foreach (var (k, v) in p.Files) files[k] = v; }
        var heads = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase); if (kind == "berd") foreach (var p in packs) foreach (var shop in p.Metas.Values) TakeStandardHeads(heads, shop);
        var sets = new List<GarmentSet>(); int next = 0;
        void Add(string set, Pack pack)
        {
            var textures = counts.GetValueOrDefault($@"{kind}\{set}") ?? []; if (textures.Length == 0) return;
            sets.Add(new GarmentSet
            {
                Name = set, Pack = pack.Name, Stock = pack.Stock, Start = next,
                Styles = [.. textures.Select((n, i) => new Garment { Mesh = files.GetValueOrDefault($@"{kind}\{set}\{i:D3}"), StandardHead = heads.GetValueOrDefault($@"{set}\{i}"), Textures = [.. Enumerable.Range(0, Math.Min(n, 26)).Select(t => files.GetValueOrDefault($@"{kind}\{set}\{i:D3}\{(char)('a' + t)}"))] })],
            });
            next += textures.Length;
        }
        Add(own, packs[0]);
        foreach (var pack in packs) foreach (var set in Registered(pack)) if (set.StartsWith(own + "_", StringComparison.OrdinalIgnoreCase)) Add(set, pack);
        return [.. sets];
    }

    /// <summary>Notes the masks a shop file marks with SHRINK_HEAD. A few masks have the mark on some of their textures only.</summary>
    static void TakeStandardHeads(Dictionary<string, uint> heads, string shop)
    {
        if (Regex.Match(shop, @"<fullDlcName>\s*([^<]*?)\s*</fullDlcName>") is not { Success: true } set || !shop.Contains("SHRINK_HEAD")) return;
        // Tags sit in items of their own inside each garment, so the text is cut where the next garment starts.
        foreach (var item in shop.Split("<lockHash").Where(s => s.Contains("SHRINK_HEAD") && s.Contains("PV_COMP_BERD")))
        {
            int Number(string tag) => Regex.Match(item, $@"<{tag} value=""(\d+)""") is { Success: true } m && int.TryParse(m.Groups[1].Value, out int v) ? v : -1;
            int drawable = Number("localDrawableIndex"), texture = Number("textureIndex"); if (drawable < 0 || texture is < 0 or > 31) continue;
            var key = $@"{set.Groups[1].Value}\{drawable}"; heads[key] = heads.GetValueOrDefault(key) | 1u << texture;
        }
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
