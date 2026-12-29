using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using CodeWalker.GameFiles;

namespace MpFaceCreator;

/// <summary>One number in one of the game's 13 overlay lists.</summary>
public sealed class MakeupItem
{
    /// <summary>The texture's name in the game.</summary>
    public string Name { get; set; } = "";
    public string Title { get; set; } = "";
    /// <summary>Some pack or the game has this texture. If not, the number shows nothing.</summary>
    public bool Found { get; set; }
    public bool Normal { get; set; }
    public bool Spec { get; set; }
    /// <summary>Makeup that is stored as a mask, so it takes the hair colours instead of its own.</summary>
    public bool Mask { get; set; }
    /// <summary>The mod it comes from, and where. Null for Rockstar's own texture, which is in the app's cache.</summary>
    public string? Pack { get; set; }
    public PackFile? File { get; set; }
}

/// <summary>
/// Makeup, beards, eyebrows and skin details are numbered by facial_overlays.meta, which mods replace to add their own. The names in it are texture files,
/// and when several packs have a file with the same name, the game uses the one it loads last.
/// </summary>
public sealed partial class PackLibrary
{
    const string OverlayList = @"\common\data\effects\peds\facial_overlays.meta";
    const int MaxOverlay = 2048;

    object MakeupView()
    {
        var lists = index?.Makeup; var stamp = index == null ? "" : StampId(index.Stamp);
        return new
        {
            on = index?.MakeupOn ?? true,
            packs = (lists ?? []).SelectMany(l => l).Where(i => i.Pack != null).DistinctBy(i => i.Name).GroupBy(i => i.Pack).Select(g => new { name = g.Key, count = g.Count() }),
            // Rockstar left many styles without a name. Those are called after their number, which is another one in a changed list.
            lists = lists?.Select((l, k) => l.Select((i, n) => new { name = i.File == null ? i.Name : $"makeup/{stamp}/{i.Name}", title = Regex.IsMatch(i.Title, @"^Style \d+$") ? $"Style {n + 1}" : i.Title, kind = !i.Found ? null : i.Mask && GameExtractor.Overlays[k].Kind == "colour" ? "mask" : GameExtractor.Overlays[k].Kind, i.Normal, i.Spec, i.Pack })),
        };
    }

    public void SetMakeup(bool on)
    {
        lock (gate) { if (busy || index == null) throw new InvalidOperationException("Still reading your packs."); index.MakeupOn = on; Save(); }
    }

    /// <summary>A mod's overlay texture as a DDS file. A name ending in _n or _s is its surface or shine map. Null when no list uses it.</summary>
    public byte[]? ReadOverlay(string name)
    {
        MakeupItem? item = null; string map = "";
        lock (gate) foreach (var end in new[] { "", "_n", "_s" })
            if (item == null && name.EndsWith(end, StringComparison.Ordinal)) { item = index?.Makeup?.SelectMany(l => l).FirstOrDefault(i => i.File != null && i.Name == name[..^end.Length]); map = end; }
        if (item == null) return null;
        try { return Pick(Load<YtdFile>(item.File!), item.Name, map) is { } t ? HeadPacks.ToDds(t, MaxOverlay) : null; }
        catch (Exception e) when (e is not OutOfMemoryException) { throw new InvalidDataException($"“{item.Title}” couldn’t be read from {item.Pack ?? "the game’s files"}. Its file may be damaged, or the pack changed while the app was open.", e); }
    }

    static Texture? Pick(YtdFile file, string name, string map)
    {
        var all = file.TextureDict?.Textures?.data_items ?? [];
        return all.FirstOrDefault(t => t.Name.Equals(name + map, StringComparison.OrdinalIgnoreCase)) ?? (map == "" ? all.FirstOrDefault() : null);
    }

    // ---------- building the lists ----------

    /// <summary>The names in the game's list, one array for each category. The copy in update.rpf is used before the one in common.rpf. Null when it can't be read.</summary>
    static string[][]? ReadOverlayList(List<RpfFileEntry> update, string? common)
    {
        var entry = update.FirstOrDefault(e => e.Path.EndsWith(OverlayList, StringComparison.OrdinalIgnoreCase) && !e.Path.Contains(@"\dlc_patch\", StringComparison.OrdinalIgnoreCase))
            ?? GameExtractor.Entries(HeadPacks.Read(common ?? "")).FirstOrDefault(e => e.Path.EndsWith(OverlayList[7..], StringComparison.OrdinalIgnoreCase));
        return entry == null ? null : ParseOverlayList(GameExtractor.Text(entry.File.ExtractFile(entry) ?? []));
    }

    public static string[][]? ParseOverlayList(string xml)
    {
        try
        {
            var root = XDocument.Parse(xml.TrimStart()).Root!;
            // The list mixes <Item> and <item>; both count towards the number.
            return [.. GameExtractor.Overlays.Select(o => root.Element(o.Category)?.Elements().Select(e => e.Value.Trim().ToLowerInvariant()).ToArray() ?? [])];
        }
        catch (XmlException) { return null; }
    }

    static void TakeOverlay(Pack pack, RpfFileEntry entry, HashSet<string> wanted)
    {
        var name = entry.NameLower ?? entry.Name.ToLowerInvariant();
        // The strm_ archive holds small copies of the same names for other uses.
        if (name.EndsWith(".ytd") && wanted.Contains(name[..^4]) && !entry.Path.Contains(@"\strm_", StringComparison.OrdinalIgnoreCase) && Locate(entry) is { } f) pack.Faces[name[..^4]] = f;
    }

    MakeupItem[][] BuildMakeup(string[][] lists, List<Pack> packs, string mods)
    {
        var last = new Dictionary<string, (PackFile File, string Pack)>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in packs) foreach (var (name, f) in p.Faces) last[name] = (f, p.Name);
        var known = new Dictionary<string, MakeupItem>();
        using (var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(gameCache, "manifest.json"))))
            foreach (var o in manifest.RootElement.GetProperty("overlays").EnumerateArray()) foreach (var i in o.GetProperty("items").EnumerateArray())
                known.TryAdd(i.GetProperty("name").GetString()!, new MakeupItem { Title = i.GetProperty("title").GetString()!, Found = i.GetProperty("kind").ValueKind == JsonValueKind.String, Normal = i.GetProperty("normal").GetBoolean(), Spec = i.GetProperty("spec").GetBoolean() });

        MakeupItem Make(string name)
        {
            var own = known.GetValueOrDefault(name); var item = new MakeupItem { Name = name, Title = own?.Title ?? TitleOf(name) };
            if (!last.TryGetValue(name, out var from)) return item;
            bool mod = from.File.Archive.StartsWith(mods + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
            if (!mod && own is { Found: true }) { (item.Found, item.Normal, item.Spec) = (true, own.Normal, own.Spec); return item; }
            try
            {
                var file = Load<YtdFile>(from.File); if (Pick(file, name, "") is not { } picture) return item;
                item.Found = true;
                // The mods folder often has whole copies of Rockstar's archives. The same picture is no mod.
                if (own is { Found: true } && Path.Combine(gameCache, "tex", name + ".dds") is var copy && File.Exists(copy) && CodeWalker.Utils.DDSIO.GetDDSFile(picture).AsSpan().SequenceEqual(File.ReadAllBytes(copy))) { (item.Normal, item.Spec) = (own.Normal, own.Spec); return item; }
                (item.File, item.Pack, item.Normal, item.Spec) = (from.File, mod ? from.Pack == Base ? Path.GetFileName(from.File.Archive) : from.Pack : null, Pick(file, name, "_n") != null, Pick(file, name, "_s") != null);
                item.Mask = mod && HairModel.IsPureMask(picture);
            }
            catch (Exception e) when (e is not OutOfMemoryException) { }   // a damaged file shows nothing, as if it weren't there
            return item;
        }
        var made = new Dictionary<string, MakeupItem>(); MakeupItem Once(string name) => made.TryGetValue(name, out var i) ? i : made[name] = Make(name);
        return [.. lists.Select(l => l.Select(Once).ToArray())];
    }

    /// <summary>Something readable from a file name: ng_jane_faov_makeup_027 becomes "Jane makeup 27".</summary>
    public static string TitleOf(string name)
    {
        var words = name.Split('_', StringSplitOptions.RemoveEmptyEntries).Where(w => w is not ("mp" or "fm" or "ng" or "faov")).Select(w => Regex.IsMatch(w, @"^\d+$") ? w.TrimStart('0') is { Length: > 0 } n ? n : "0" : w).ToArray();
        var title = string.Join(' ', words); return title.Length == 0 ? name : char.ToUpperInvariant(title[0]) + title[1..];
    }
}
