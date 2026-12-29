using System.Text;
using System.Text.RegularExpressions;
using MpFaceCreator;

// Plain console tests, no packages. Optional arguments: a folder of real Menyoo outfits (only read, never written).
int failed = 0, passed = 0;
void Check(string name, bool ok) { if (ok) passed++; else { failed++; Console.WriteLine("FAIL  " + name); } }

var face = new Face { Male = true, Shape = [42, 31, 0], Skin = [2, 45, 7], ShapeMix = 0.38f, SkinMix = 0.85f, ThirdMix = 0.59f, Hair = 3, HairStreaks = 5, Eye = 12 };
for (int i = 0; i < 20; i++) face.Features[i] = (i - 10) / 10f;
for (int i = 0; i < 13; i++) face.Overlays[i] = new OverlayValue { Index = i == 4 ? 255 : i, Colour = i * 2, Colour2 = i, Opacity = i / 13f };

bool Same(Face a, Face b) => a.Male == b.Male && a.Shape.SequenceEqual(b.Shape) && a.Skin.SequenceEqual(b.Skin) && a.ShapeMix == b.ShapeMix && a.SkinMix == b.SkinMix && a.ThirdMix == b.ThirdMix
    && a.IsParent == b.IsParent && a.Hair == b.Hair && a.HairStreaks == b.HairStreaks && a.Eye == b.Eye && a.Features.Zip(b.Features).All(p => Math.Abs(p.First - p.Second) < 1e-6)
    && a.Overlays.Zip(b.Overlays).All(p => p.First.Index == p.Second.Index && p.First.Colour == p.Second.Colour && p.First.Colour2 == p.Second.Colour2 && p.First.Opacity == p.Second.Opacity);

var created = MenyooOutfit.Create(face);
Check("new outfit reads back the same", Same(face, MenyooOutfit.Parse(created)!));
Check("new outfit is visible in Menyoo", created.Contains("<IsVisible>true</IsVisible>"));

// Replacing keeps everything around the face, including tags an XML parser rejects and a face on an attached ped.
var odd = "<OutfitPedData>\r\n\t<ModelHash>0x9c9effd8</ModelHash>\r\n\t<PedProperties>\r\n\t\t<HeadFeatures WasInArray=\"false\"></HeadFeatures>\r\n\t\t<TattooLogoDecals>\r\n\t\t\t<:anonymous value=\"\u00e9\" />\r\n\t\t</TattooLogoDecals>\r\n\t</PedProperties>\r\n\t<SpoonerAttachments><Attachment><HeadFeatures WasInArray=\"true\"><EyeColour>9</EyeColour></HeadFeatures></Attachment></SpoonerAttachments>\r\n</OutfitPedData>";
var patched = MenyooOutfit.Replace(odd, face);
Check("patched outfit reads back the same", Same(face, MenyooOutfit.Parse(patched)!));
Check("odd tags and accents survive", patched.Contains("<:anonymous value=\"\u00e9\" />"));
Check("attached ped keeps its own face", patched.Contains("<HeadFeatures WasInArray=\"true\"><EyeColour>9</EyeColour></HeadFeatures>"));
Check("line endings stay as they were", !Regex.IsMatch(patched, "(?<!\r)\n"));
Check("gender change updates the model", patched.Contains("<ModelHash>0x705e61f2</ModelHash>"));
Check("outfit with only an attached face has none itself", MenyooOutfit.Parse(odd.Replace("<HeadFeatures WasInArray=\"false\"></HeadFeatures>", "")) == null);
Check("a face can be added to an outfit without one", Same(face, MenyooOutfit.Parse(MenyooOutfit.Replace(odd.Replace("<HeadFeatures WasInArray=\"false\"></HeadFeatures>\r\n\t\t", ""), face))!));
Check("bad values are refused", Throws(() => MenyooOutfit.Create(new Face { ShapeMix = float.NaN })) && Throws(() => MenyooOutfit.Create(new Face { Features = new float[3] })));

var dir = Directory.CreateTempSubdirectory("mpface").FullName;
try
{
    var file = Path.Combine(dir, "a.xml"); var before = Encoding.Latin1.GetBytes(odd); File.WriteAllBytes(file, before);
    MenyooOutfit.Save(file, face); face.Eye = 4; MenyooOutfit.Save(file, face);
    Check("first save keeps the original as .bak", File.ReadAllBytes(file + ".bak").SequenceEqual(before));
    Check("second save is the current face", MenyooOutfit.Read(file)!.Eye == 4);

    var copied = Path.Combine(dir, "b.xml"); MenyooOutfit.SaveNew(copied, face, file);
    Check("a copy keeps the rest of the outfit", File.ReadAllText(copied, Encoding.Latin1).Contains("<:anonymous") && Same(face, MenyooOutfit.Read(copied)!));
    var flat = "<OutfitPedData><ModelHash>0x705e61f2</ModelHash><PedProperties>" + Regex.Replace(created[created.IndexOf("<HeadFeatures")..(created.IndexOf("</HeadFeatures>") + 15)], @"\n\t*", "") + "</PedProperties></OutfitPedData>";
    Check("one-line outfits stay on one line", !MenyooOutfit.Replace(flat, face).Contains('\n') && Same(face, MenyooOutfit.Parse(MenyooOutfit.Replace(flat, face))!));

    var backend = new Backend(dir, Path.Combine(dir, "data"), null);
    async Task<int> Status(string method, string path, string? body = null) => (await backend.Handle(method, path, body == null ? null : new MemoryStream(Encoding.UTF8.GetBytes(body)))).Status;
    Check("files outside the web folder are not served", await Status("GET", "/..%2f..%2fdata/settings.json") == 404 && await Status("GET", "/cache/..%5c..%5ca.xml") == 404);
    Check("outfits outside the outfit folder are refused", await Status("POST", "/api/outfit/open", "{\"path\":\"C:\\\\Windows\\\\win.xml\"}") == 400);
    Check("unknown requests are 404", await Status("GET", "/api/nope") == 404);
}
finally { Directory.Delete(dir, true); }

if (args.Length > 0)
{
    int files = 0, same = 0, outside = 0;
    foreach (var f in Directory.EnumerateFiles(args[0], "*.xml", SearchOption.AllDirectories))
    {
        var text = Encoding.Latin1.GetString(File.ReadAllBytes(f)); var original = MenyooOutfit.Parse(text);
        if (original == null) continue;
        files++;
        var rewritten = MenyooOutfit.Replace(text, original);
        if (Same(original, MenyooOutfit.Parse(rewritten)!)) same++; else if (files - same < 5) Console.WriteLine("  value changed: " + f);
        string Rest(string t) { int a = t.IndexOf("<HeadFeatures"), b = t.IndexOf("</HeadFeatures>"); return t[..a] + t[b..]; }
        if (Rest(text) == Rest(rewritten)) outside++; else if (files - outside < 5) Console.WriteLine("  other text changed: " + f);
    }
    Console.WriteLine($"real outfits: {files} read, {same} keep every value, {outside} unchanged outside the face");
    Check("real outfits survive a round trip", files > 0 && same == files && outside == files);
}
Console.WriteLine($"{passed} passed, {failed} failed");
return failed == 0 ? 0 : 1;

static bool Throws(Action a) { try { a(); return false; } catch (InvalidDataException) { return true; } }
