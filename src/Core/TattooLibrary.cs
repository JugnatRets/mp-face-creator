using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using CodeWalker.GameFiles;

namespace MpFaceCreator;

/// <summary>A tattoo on the head. The game also stores hair fades and baby hairs this way.</summary>
public sealed class Tattoo
{
    /// <summary>Its list and its name in that list, as the two hashes a saved outfit has, in hexadecimal.</summary>
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Pack { get; set; } = "";
    /// <summary>The middle, in parts of the head's texture. Y counts from the bottom.</summary>
    public float X { get; set; }
    public float Y { get; set; }
    /// <summary>In the game's own units: 0.6 is as wide as the head's texture and 0.5 as tall. Below zero is mirrored.</summary>
    public float Width { get; set; }
    public float Height { get; set; }
    public float Degrees { get; set; }
    /// <summary>The texture is a mask that takes the hair colours.</summary>
    public bool Tint { get; set; }
    public string Texture { get; set; } = "";
    /// <summary>Null when no pack has the texture. The tattoo then shows nothing.</summary>
    public PackFile? File { get; set; }
}

/// <summary>What the packs' tattoo lists say. Only the ones on the head are kept in full; for the rest it is enough to know that they exist.</summary>
public sealed class TattooList
{
    public Tattoo[] Head { get; set; } = [];
    public string[] Body { get; set; } = [];
}

/// <summary>Tattoos come from lists called something_overlays.xml. A saved outfit names the list and the tattoo, not the texture or its place.</summary>
public sealed partial class PackLibrary
{
    object TattooView()
    {
        var stamp = index == null ? "" : StampId(index.Stamp); var list = index?.Tattoos ?? new();
        return new { head = list.Head.Select(t => new { t.Id, t.Title, t.Pack, file = t.File == null ? null : $"tattoo/{stamp}/{t.Id}", t.X, t.Y, t.Width, t.Height, t.Degrees, t.Tint }), list.Body };
    }

    /// <summary>A head tattoo's texture as a DDS file. Null when no list has it.</summary>
    public byte[]? ReadTattoo(string id)
    {
        Tattoo? item; lock (gate) item = index?.Tattoos.Head.FirstOrDefault(t => t.Id == id);
        if (item?.File == null) return null;
        try { return Pick(Load<YtdFile>(item.File), item.Texture, "") is { } t ? HeadPacks.ToDds(t, MaxOverlay) : null; }
        catch (Exception e) when (e is not OutOfMemoryException) { throw new InvalidDataException($"The tattoo “{item.Title}” couldn’t be read from {item.Pack}. Its file may be damaged, or the pack changed while the app was open.", e); }
    }

    public static string TattooId(uint list, uint name) => $"{list:x8}{name:x8}";

    // ---------- building the list ----------

    static void TakeTattoos(Pack pack, RpfFileEntry entry)
    {
        var name = entry.NameLower ?? entry.Name.ToLowerInvariant();
        if (name.EndsWith("_overlays.xml")) pack.Tattoos[name] = GameExtractor.Text(entry.File.ExtractFile(entry) ?? []);
    }

    static TattooList BuildTattoos(List<Pack> packs, Dictionary<string, (PackFile File, string Pack)> textures)
    {
        var head = new Dictionary<string, Tattoo?>();   // null for one on the body
        foreach (var pack in packs) foreach (var xml in pack.Tattoos.Values)
            foreach (var (id, tattoo, file) in ParseTattoos(xml))
            {
                if (tattoo != null) { tattoo.Pack = pack.Name; if (textures.TryGetValue(file, out var from)) tattoo.File = from.File; }
                head[id] = tattoo;
            }
        return new TattooList { Head = [.. head.Values.OfType<Tattoo>()], Body = [.. head.Where(t => t.Value == null).Select(t => t.Key)] };
    }

    /// <summary>Every tattoo in a list, with the name of its texture file. The tattoo itself is null when it isn't on the head. A list that can't be read is empty.</summary>
    public static List<(string Id, Tattoo? Tattoo, string File)> ParseTattoos(string xml)
    {
        var found = new List<(string, Tattoo?, string)>(); var seen = new HashSet<string>(); XElement root;
        try { root = XDocument.Parse(xml.TrimStart('\uFEFF', ' ', '\r', '\n', '\t')).Root!; } catch (XmlException) { return found; }
        if (root.Name != "PedDecorationCollection" || root.Element("nameHash")?.Value.Trim() is not { Length: > 0 } list) return found;
        foreach (var item in root.Element("presets")?.Elements() ?? [])
        {
            string Text(string tag) => item.Element(tag)?.Value.Trim() ?? "";
            float Number(string tag, string part) => float.TryParse(item.Element(tag)?.Attribute(part)?.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0;
            var name = Text("nameHash"); if (name.Length == 0) continue;
            var id = TattooId(HashOf(list), HashOf(name)); if (!seen.Add(id)) continue;
            found.Add((id, !Text("zone").Equals("ZONE_HEAD", StringComparison.OrdinalIgnoreCase) ? null : new Tattoo
            {
                Id = id, Title = TattooTitle(name), Texture = Text("txtHash").ToLowerInvariant(), X = Number("uvPos", "x"), Y = Number("uvPos", "y"), Width = Number("scale", "x"), Height = Number("scale", "y"), Degrees = Number("rotation", "value"),
                Tint = item.Element("usesTintColor")?.Attribute("value")?.Value.Trim().Equals("true", StringComparison.OrdinalIgnoreCase) == true,
            }, Text("txdHash").ToLowerInvariant()));
        }
        return found;
    }

    static uint HashOf(string name) => name.StartsWith("0x", StringComparison.OrdinalIgnoreCase) && uint.TryParse(name.AsSpan(2), NumberStyles.HexNumber, null, out var hash) ? hash : JenkHash.GenHash(name.ToLowerInvariant());

    /// <summary>MP_Tuner_Hair_001_M becomes "Tuner hair 1". The M or F only says which character it is for.</summary>
    public static string TattooTitle(string name) => TitleOf(Regex.Replace(name.ToLowerInvariant(), "_[mf](?=_|$)", ""));
}
