using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace MpFaceCreator;

public sealed class OverlayValue
{
    /// <summary>255 means "none".</summary>
    public int Index { get; set; } = 255;
    public int Colour { get; set; }
    public int Colour2 { get; set; }
    public float Opacity { get; set; }
}

/// <summary>A tattoo an outfit puts on. The name is only Menyoo's label; the ID says which one it is.</summary>
public sealed record OutfitTattoo(string Id, string Name);

/// <summary>Every value the game's face natives take. Array order is the native index order.</summary>
public sealed class Face
{
    public bool Male { get; set; }
    public int[] Shape { get; set; } = new int[3];
    public int[] Skin { get; set; } = new int[3];
    public float ShapeMix { get; set; }
    public float SkinMix { get; set; }
    public float ThirdMix { get; set; }
    public int IsParent { get; set; }
    /// <summary>Colour numbers, not the style.</summary>
    public int Hair { get; set; }
    public int HairStreaks { get; set; }
    /// <summary>The hairstyle's number in the game's list. Null when the outfit doesn't set one.</summary>
    public int? Style { get; set; }
    public int StyleTexture { get; set; }
    public int Eye { get; set; }
    public float[] Features { get; set; } = new float[20];
    public OverlayValue[] Overlays { get; set; } = [.. Enumerable.Range(0, 13).Select(_ => new OverlayValue())];
    /// <summary>For the preview only. Saving leaves the outfit's own list as it is.</summary>
    public OutfitTattoo[] Tattoos { get; set; } = [];

    public void Validate()
    {
        if (Shape.Length != 3 || Skin.Length != 3 || Features.Length != 20 || Overlays.Length != 13) throw new InvalidDataException("The face data is incomplete.");
        if (Shape.Concat(Skin).Any(i => i is < 0 or > 255)) throw new InvalidDataException("A parent ID is out of range.");
        if (Style is < -1 or > 65535 || StyleTexture is < -1 or > 255) throw new InvalidDataException("The hair number is out of range.");
        if (Features.Append(ShapeMix).Append(SkinMix).Append(ThirdMix).Concat(Overlays.Select(o => o.Opacity)).Any(f => !float.IsFinite(f))) throw new InvalidDataException("A slider value is not a number.");
    }
}

/// <summary>
/// Reads and writes the face part of a Menyoo outfit file. Works on the text rather than an XML tree: Menyoo writes
/// tag names an XML parser rejects (such as &lt;:anonymous&gt;), and everything outside the face block must stay untouched.
/// </summary>
public static partial class MenyooOutfit
{
    // Menyoo files are single-byte text. Latin-1 maps every byte to one character and back, so nothing is lost.
    static readonly Encoding Enc = Encoding.Latin1;
    const string FemaleHash = "0x9c9effd8", MaleHash = "0x705e61f2";

    public static Face? Read(string path) => Parse(Enc.GetString(File.ReadAllBytes(path)));

    public static Face? Parse(string text)
    {
        var (start, end) = FindBlock(text);
        if (start < 0) return null;
        var block = text[start..end];
        var face = new Face { Male = IsMale(text) };
        face.Shape = [Int(block, "ShapeFatherId"), Int(block, "ShapeMotherId"), Int(block, "ShapeOverrideId")];
        face.Skin = [Int(block, "ToneFatherId"), Int(block, "ToneMotherId"), Int(block, "ToneOverrideId")];
        face.ShapeMix = Float(block, "ShapeVal"); face.SkinMix = Float(block, "ToneVal"); face.ThirdMix = Float(block, "OverrideVal");
        face.IsParent = Int(block, "IsP");
        face.Hair = Int(block, "HairColour"); face.HairStreaks = Int(block, "HairColourStreaks"); face.Eye = Int(block, "EyeColour");

        if (HairNode(text) is { } hair) { face.Style = Clothing(hair, 2); face.StyleTexture = Clothing(hair, 3); }

        face.Tattoos = [.. TattooNodes(text)];

        int i = 0;
        foreach (var value in FeatureNodes(block).Take(20)) face.Features[i++] = Number(value.Groups[2].Value);
        i = 0;
        foreach (var node in OverlayNodes(block).Take(13))
        {
            string Attr(string name) => Regex.Match(node.Value, $"\\b{name}=\"([^\"]*)\"").Groups[1].Value;
            face.Overlays[i++] = new OverlayValue { Index = (int)Number(Attr("index")), Colour = (int)Number(Attr("colour")), Colour2 = (int)Number(Attr("colourSecondary")), Opacity = Number(Attr("opacity")) };
        }
        return face;
    }

    /// <summary>Returns the outfit text with only its face block replaced, plus the hair number and the model when those changed.</summary>
    public static string Replace(string text, Face face)
    {
        face.Validate();
        text = SetHair(text, face);
        var (start, end) = FindBlock(text);
        var newline = text.Contains("\r\n") ? "\r\n" : "\n";
        string block;
        if (start >= 0)
        {
            var old = text[start..end];
            var sliders = FeatureNodes(old).Select(m => m.Groups[1].Value).ToArray();
            var overlays = OverlayNodes(old).Select(m => m.Groups[1].Value).ToArray();
            int line = text.LastIndexOf('\n', start) + 1;
            var indent = text[line..start]; if (indent.Trim().Length > 0) indent = "\t\t";
            if (!old.Contains('\n') && sliders.Length > 0) newline = "";   // Menyoo writes everything on one line
            block = Build(face, indent, newline, sliders.Length == 20 ? sliders : null, overlays.Length == 13 ? overlays : null);
        }
        else
        {
            start = end = text.IndexOf("</PedProperties>", 0, MainPedEnd(text), StringComparison.Ordinal);
            if (start < 0) throw new InvalidDataException("This file has no ped section to put a face in.");
            block = "\t" + Build(face, "\t\t", newline, null, null) + newline + "\t";
        }
        var result = text[..start] + block + text[end..];
        return IsMale(text) == face.Male && ModelTag().IsMatch(text) ? result : SetModel(result, face.Male);
    }

    /// <summary>A minimal outfit: model and face only. Menyoo hides the ped unless IsVisible is present, so it is written.</summary>
    public static string Create(Face face)
    {
        face.Validate();
        var hash = face.Male ? MaleHash : FemaleHash;
        return string.Join("\n",
            "<?xml version=\"1.0\" encoding=\"ISO-8859-1\"?>", "<OutfitPedData>",
            "\t<ClearDecalOverlays>true</ClearDecalOverlays>", $"\t<ModelHash>{hash}</ModelHash>", "\t<Type>1</Type>", "\t<Dynamic>true</Dynamic>",
            $"\t<HashName>{hash}</HashName>", "\t<PedProperties>" + (face.Style is { } style ? "\n\t\t" + HairOnly(style, face.StyleTexture) : ""), "\t\t" + Build(face, "\t\t", "\n", null, null), "\t</PedProperties>",
            "\t<OpacityLevel>255</OpacityLevel>", "\t<IsVisible>true</IsVisible>", "\t<Attachment isAttached=\"false\" />",
            "\t<SpoonerAttachments SetAttachmentsPersistentAndAddToSpoonerDatabase=\"false\" StartTaskSequencesOnLoad=\"true\" />", "</OutfitPedData>", "");
    }

    /// <summary>Saves into an existing outfit. The first save keeps the original next to it as .bak.</summary>
    public static void Save(string path, Face face)
    {
        var original = File.ReadAllBytes(path);
        var updated = Enc.GetBytes(Replace(Enc.GetString(original), face));
        if (!File.Exists(path + ".bak")) File.WriteAllBytes(path + ".bak", original);
        WriteSafely(path, updated);
    }

    /// <summary>Writes a new outfit. With <paramref name="from"/>, it is a copy of that outfit (clothes and all) wearing the new face.</summary>
    public static void SaveNew(string path, Face face, string? from = null)
    {
        var data = Enc.GetBytes(from == null ? Create(face) : Replace(Enc.GetString(File.ReadAllBytes(from)), face));
        if (File.Exists(path) && !File.Exists(path + ".bak")) File.Copy(path, path + ".bak");
        WriteSafely(path, data);
    }

    static void WriteSafely(string path, byte[] data)
    {
        var temp = path + ".tmp";
        File.WriteAllBytes(temp, data);
        File.Move(temp, path, overwrite: true);
    }

    // Menyoo reads the clothes by their place in the list and ignores the tag names, which changed between versions. Hair is the third.
    static Match? HairNode(string text)
    {
        const string close = "</PedComps>";
        int limit = MainPedEnd(text), start = text.IndexOf("<PedComps", 0, limit, StringComparison.Ordinal), end = start < 0 ? -1 : text.IndexOf(close, start, limit - start, StringComparison.Ordinal);
        if (end < 0) return null;
        var m = ClothingTag().Match(text, start, end - start);
        for (int i = 0; i < 2 && m.Success; i++) m = m.NextMatch();
        return m.Success ? m : null;
    }

    static IEnumerable<OutfitTattoo> TattooNodes(string text)
    {
        const string close = "</TattooLogoDecals>";
        int limit = MainPedEnd(text), start = text.IndexOf("<TattooLogoDecals", 0, limit, StringComparison.Ordinal), end = start < 0 ? -1 : text.IndexOf(close, start, limit - start, StringComparison.Ordinal);
        if (end < 0) yield break;
        foreach (Match m in TattooTag().Matches(text[start..end]))
        {
            string Attr(string name) => Regex.Match(m.Value, $"\\b{name}=\"([^\"]*)\"").Groups[1].Value;
            if (Hash(Attr("collection")) is { } list && Hash(Attr("value")) is { } name) yield return new(PackLibrary.TattooId(list, name), System.Net.WebUtility.HtmlDecode(Attr("name")));
        }
    }

    /// <summary>Menyoo writes hashes as 0x1a2b3c4d. Older files can have plain numbers, also negative ones.</summary>
    static uint? Hash(string s) => s.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? uint.TryParse(s.AsSpan(2), NumberStyles.HexNumber, null, out var hex) ? hex : null
        : long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && n is >= int.MinValue and <= uint.MaxValue ? unchecked((uint)n) : null;

    static int Clothing(Match node, int group) => int.TryParse(node.Groups[group].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : 0;

    /// <summary>Clothes after the third place are left out, so Menyoo leaves them as they are.</summary>
    static string HairOnly(int style, int texture) => $"<PedComps><_0>0,0</_0><_1>0,0</_1><_2>{style},{texture}</_2></PedComps>";

    static string SetHair(string text, Face face)
    {
        if (face.Style is not { } style) return text;
        if (HairNode(text) is { } node)
            return Clothing(node, 2) == style && Clothing(node, 3) == face.StyleTexture ? text
                : string.Concat(text.AsSpan(0, node.Groups[2].Index), $"{style},{face.StyleTexture}", text.AsSpan(node.Groups[3].Index + node.Groups[3].Length));
        int limit = MainPedEnd(text), at = text.IndexOf("<HeadFeatures", 0, limit, StringComparison.Ordinal); if (at < 0) at = text.IndexOf("</PedProperties>", 0, limit, StringComparison.Ordinal);
        if (at < 0 || text.IndexOf("<PedComps", 0, limit, StringComparison.Ordinal) >= 0) return text;
        return text.Insert(at, HairOnly(style, face.StyleTexture) + (text.Contains('\n') ? (text.Contains("\r\n") ? "\r\n" : "\n") + "\t\t" : ""));
    }

    // Attached entities can be peds with faces of their own; the outfit's ped always comes before them.
    static int MainPedEnd(string text)
    {
        int i = text.IndexOf("<SpoonerAttachments", StringComparison.Ordinal);
        return i < 0 ? text.Length : i;
    }

    static (int Start, int End) FindBlock(string text)
    {
        const string close = "</HeadFeatures>";
        int limit = MainPedEnd(text), start = text.IndexOf("<HeadFeatures", 0, limit, StringComparison.Ordinal);
        int end = start < 0 ? -1 : text.IndexOf(close, start, limit - start, StringComparison.Ordinal);
        return end < 0 ? (-1, -1) : (start, end + close.Length);
    }

    static bool IsMale(string text)
    {
        var m = ModelTag().Match(text);
        if (!m.Success) return false;
        var v = m.Groups[2].Value.Trim();
        bool ok = v.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? uint.TryParse(v.AsSpan(2), NumberStyles.HexNumber, null, out var hash) : uint.TryParse(v, out hash);
        return ok && hash == 0x705E61F2;
    }

    static string SetModel(string text, bool male)
    {
        var hash = male ? MaleHash : FemaleHash;
        text = ModelTag().Replace(text, m => m.Groups[1].Value + hash + m.Groups[3].Value, 1);
        return NameTag().Replace(text, m => m.Groups[1].Value + hash + m.Groups[3].Value, 1);
    }

    static string Build(Face f, string indent, string newline, string[]? sliderTags, string[]? overlayTags)
    {
        var sb = new StringBuilder();
        void Line(int depth, string s)
        {
            if (newline.Length > 0) sb.Append(newline).Append(indent).Append('\t', depth);
            sb.Append(s);
        }
        void Tag(int depth, string name, object value) => Line(depth, $"<{name}>{(value is float v ? Num(v) : value)}</{name}>");
        sb.Append("<HeadFeatures WasInArray=\"true\">");
        Line(1, "<ShapeAndSkinTone>");
        Tag(2, "ShapeFatherId", f.Shape[0]); Tag(2, "ShapeMotherId", f.Shape[1]); Tag(2, "ShapeOverrideId", f.Shape[2]);
        Tag(2, "ToneFatherId", f.Skin[0]); Tag(2, "ToneMotherId", f.Skin[1]); Tag(2, "ToneOverrideId", f.Skin[2]);
        Tag(2, "ShapeVal", f.ShapeMix); Tag(2, "ToneVal", f.SkinMix); Tag(2, "OverrideVal", f.ThirdMix); Tag(2, "IsP", f.IsParent);
        Line(1, "</ShapeAndSkinTone>");
        Tag(1, "HairColour", f.Hair); Tag(1, "HairColourStreaks", f.HairStreaks); Tag(1, "EyeColour", f.Eye);
        Line(1, "<FacialFeatures>");
        for (int i = 0; i < 20; i++) { var t = sliderTags?[i] ?? $"_{i}"; Line(2, $"<{t}>{f.Features[i].ToString("F6", CultureInfo.InvariantCulture)}</{t}>"); }
        Line(1, "</FacialFeatures>");
        Line(1, "<Overlays>");
        for (int i = 0; i < 13; i++)
        {
            var o = f.Overlays[i];
            Line(2, $"<{overlayTags?[i] ?? $"_{i}"} index=\"{o.Index}\" colour=\"{o.Colour}\" colourSecondary=\"{o.Colour2}\" opacity=\"{Num(o.Opacity)}\" />");
        }
        Line(1, "</Overlays>");
        Line(0, "</HeadFeatures>");
        return sb.ToString();
    }

    static string Num(float v) => v.ToString(CultureInfo.InvariantCulture);   // shortest text that reads back as the same float
    static float Number(string s) => float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0;
    static float Float(string block, string tag) => Number(Regex.Match(block, $"<{tag}>([^<]*)<").Groups[1].Value);
    static int Int(string block, string tag) => (int)Float(block, tag);

    static string Section(string block, string tag)
    {
        int a = block.IndexOf($"<{tag}>", StringComparison.Ordinal), b = block.IndexOf($"</{tag}>", StringComparison.Ordinal);
        return a < 0 || b < a ? "" : block[(a + tag.Length + 2)..b];
    }
    static IEnumerable<Match> FeatureNodes(string block) => FeatureTag().Matches(Section(block, "FacialFeatures"));
    static IEnumerable<Match> OverlayNodes(string block) => OverlayTag().Matches(Section(block, "Overlays"));

    [GeneratedRegex(@"<(\w+)>([^<]*)</\w+>")] private static partial Regex FeatureTag();
    [GeneratedRegex(@"<(\w+)\s[^>]*>")] private static partial Regex OverlayTag();
    [GeneratedRegex(@"<(\w+)>\s*(-?\d+)\s*,\s*(-?\d+)\s*</\w+>")] private static partial Regex ClothingTag();
    [GeneratedRegex(@"<Decal\s[^>]*>")] private static partial Regex TattooTag();
    [GeneratedRegex(@"(<ModelHash>)([^<]*)(</ModelHash>)")] private static partial Regex ModelTag();
    [GeneratedRegex(@"(<HashName>)([^<]*)(</HashName>)")] private static partial Regex NameTag();
}
