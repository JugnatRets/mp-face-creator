using System.Text;
using System.Text.RegularExpressions;
using MpFaceCreator;

// Plain console tests, no packages. Optional arguments: a folder of real Menyoo outfits, then the game folder and the app's cache folder to try real head packs. All are only read.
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

// Hair: Menyoo takes the third entry of the clothes list, whatever it is called.
var dressed = "<OutfitPedData>\r\n\t<ModelHash>0x9c9effd8</ModelHash>\r\n\t<PedProperties>\r\n\t\t<PedProps><_0>-1,-1</_0></PedProps>\r\n\t\t<PedComps>\r\n\t\t\t<_0>0,0</_0>\r\n\t\t\t<_1>5,1</_1>\r\n\t\t\t<_2>636,2</_2>\r\n\t\t\t<_3>7,0</_3>\r\n\t\t</PedComps>\r\n\t\t<HeadFeatures WasInArray=\"false\"><EyeColour>1</EyeColour></HeadFeatures>\r\n\t</PedProperties>\r\n\t<SpoonerAttachments><Attachment><PedComps><_0>0,0</_0><_1>0,0</_1><_2>9,9</_2></PedComps></Attachment></SpoonerAttachments>\r\n</OutfitPedData>";
var worn = MenyooOutfit.Parse(dressed)!;
Check("hair style and texture are read", worn is { Style: 636, StyleTexture: 2 });
Check("tag names don't matter", MenyooOutfit.Parse(dressed.Replace("<_2>636,2</_2>", "<hair>636,2</hair>")) is { Style: 636, StyleTexture: 2 });
Check("unchanged hair leaves the clothes alone", Clothes(MenyooOutfit.Replace(dressed, worn)) == Clothes(dressed));
worn.Style = 12; worn.StyleTexture = 0; var restyled = MenyooOutfit.Replace(dressed, worn);
Check("a new hairstyle changes only the hair entry", Clothes(restyled) == Clothes(dressed).Replace("636,2", "12,0"));
Check("an attached ped keeps its own hair", restyled.Contains("<_2>9,9</_2>"));
Check("an outfit without clothes has no hairstyle and gets none", MenyooOutfit.Parse(odd)!.Style == null && !MenyooOutfit.Replace(odd, MenyooOutfit.Parse(odd)!).Contains("PedComps") && !created.Contains("PedComps"));
Check("an attached ped's hair isn't taken for the main one", MenyooOutfit.Parse(Regex.Replace(dressed, @"\t\t<PedComps>[\s\S]*?</PedComps>\r\n", "", RegexOptions.None, TimeSpan.FromSeconds(5)).Replace("<PedComps><_0>0,0</_0><_1>0,0</_1><_2>9,9</_2></PedComps>", "<PedComps><_2>9,9</_2></PedComps>"))!.Style == null);
var bald = MenyooOutfit.Parse(odd)!; bald.Style = 31; bald.StyleTexture = 1; var added = MenyooOutfit.Replace(odd, bald);
Check("hair can be added to an outfit without clothes", MenyooOutfit.Parse(added) is { Style: 31, StyleTexture: 1 } && !Regex.IsMatch(added, "(?<!\r)\n"));
face.Style = 7; face.StyleTexture = 3; Check("a new outfit keeps the hairstyle", MenyooOutfit.Parse(MenyooOutfit.Create(face)) is { Style: 7, StyleTexture: 3 }); face.Style = null; face.StyleTexture = 0;
Check("bad hair numbers are refused", Throws(() => MenyooOutfit.Create(new Face { Style = 70000 })) && Throws(() => MenyooOutfit.Create(new Face { Style = 1, StyleTexture = 999 })));
string Clothes(string t) => t[t.IndexOf("<PedComps>")..t.IndexOf("<HeadFeatures")];

// Masks: the second entry. The app only shows it, so nothing may ever write it.
Check("the outfit's mask is read", MenyooOutfit.Parse(dressed) is { Mask: 5, MaskTexture: 1 } && MenyooOutfit.Parse(dressed.Replace("<_1>5,1</_1>", "<berd>5,1</berd>")) is { Mask: 5, MaskTexture: 1 });
var masked = MenyooOutfit.Parse(dressed)!; masked.Mask = 77; masked.MaskTexture = 3; Check("another mask in the preview never reaches the outfit", Clothes(MenyooOutfit.Replace(dressed, masked)) == Clothes(dressed) && !MenyooOutfit.Create(masked).Contains("77,3"));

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
    Check("the head pack list opens before anything is read", await Status("GET", "/api/heads") == 200);
    Check("head packs can't be read before the game files", await Status("POST", "/api/heads/detect", "{}") is >= 400 and < 500 && await Status("POST", "/api/heads/set", "{\"enabled\":true}") is >= 400 and < 500);
    Check("the hair and makeup lists open before anything is read", await Status("GET", "/api/packs") == 200 && await Status("POST", "/api/packs/refresh", "{}") is >= 400 and < 500 && await Status("POST", "/api/packs/makeup", "{\"on\":false}") is >= 400 and < 500);
    Check("makeup that isn't there is 404", await Status("GET", "/makeup/00000000/nothing.dds") == 404 && await Status("GET", "/makeup/00000000/..%2f..%2fsettings.json") == 404 && await Status("GET", "/makeup/nothing.dds") == 404);
    Check("a tattoo that isn't there is 404", await Status("GET", "/tattoo/00000000/0123456789abcdef.dds") == 404 && await Status("GET", "/tattoo/00000000/..%2f..%2fsettings.json") == 404);
    Check("hair that isn't there is 404", await Status("GET", "/hair/m/3/0") == 404 && await Status("GET", "/hair/m/..%2f..%2fsettings.json") == 404 && await Status("GET", "/hair/x/1/0") == 404 && await Status("GET", "/hair/f/99999/999?max=99999") == 404);
    Check("a mask that isn't there is 404", await Status("GET", "/mask/m/3/0") == 404 && await Status("GET", "/mask/m/..%2f..%2fsettings.json") == 404 && await Status("GET", "/mask/x/1/0") == 404 && await Status("GET", "/mask/f/99999/999?max=99999") == 404);
    Check("files outside the head cache are not served", await Status("GET", "/heads/..%2fsettings.json") == 404 && await Status("GET", "/heads/..%5c..%5ca.xml") == 404);
}
finally { Directory.Delete(dir, true); }

// Head packs: which ones the game loads, and which one supplies a head when several have it.
var list = HeadPacks.ReadLoadList("<SMandatoryPacksData><Paths>\n<Item>dlcpacks:/mpheist/</Item>\n<!-- <Item>dlcpacks:/off/</Item> -->\n<Item>dlcpacks:\\\\head\\\\</Item>\n<!--\n<Item>dlcpacks:/off2/</Item>\n-->\n</Paths></SMandatoryPacksData>");
Check("load list skips commented-out packs", list.SequenceEqual(["mpheist", "head"]));
Check("load order is read from setup2.xml", HeadPacks.ReadOrder("<order value=\"999\" />") == 999 && HeadPacks.ReadOrder("<name>x</name>") == 0);

HeadPack Pack(string id, int order, int position, int[] shapes, int[] skins) => new() { Id = id, Name = id, On = true, Order = order, Position = position, Male = new() { Shapes = shapes, Skins = skins } };
var first = Pack("a", 5, 9, [46, 47], [46, 47]); var second = Pack("b", 5, 10, [47], []); var third = Pack("c", 9, 1, [], [46]);
var (byShape, bySkin) = HeadPacks.Resolve([third, second, first], true);
Check("the last loaded pack supplies a shared shape", byShape[46] == "a" && byShape[47] == "b");
Check("shapes and skins are resolved separately", bySkin[46] == "c" && bySkin[47] == "a");
second.On = false; third.Problem = "x"; (byShape, bySkin) = HeadPacks.Resolve([third, second, first], true);
Check("packs that are off or unreadable supply nothing", byShape[47] == "a" && bySkin[46] == "a");
Check("the other character is not affected", HeadPacks.Resolve([first], false) is { Shapes.Count: 0, Skins.Count: 0 });

byte[] Dds(int size, int levels)
{
    int bytes = 0; for (int i = 0, s = size; i < levels; i++, s = Math.Max(1, s / 2)) bytes += Math.Max(1, (s + 3) / 4) * Math.Max(1, (s + 3) / 4) * 8;
    var dds = new byte[128 + bytes]; BitConverter.GetBytes(size).CopyTo(dds, 12); BitConverter.GetBytes(size).CopyTo(dds, 16); BitConverter.GetBytes(levels).CopyTo(dds, 28); "DXT1"u8.CopyTo(dds.AsSpan(84)); dds[^1] = 77;
    return dds;
}
var small = HeadPacks.Shrink(Dds(2048, 12), 1024);
Check("large textures lose their biggest level", BitConverter.ToInt32(small, 12) == 1024 && BitConverter.ToInt32(small, 28) == 11 && small.Length == Dds(1024, 11).Length && small[^1] == 77);
Check("a large texture without smaller levels is kept", HeadPacks.Shrink(Dds(2048, 1), 1024).Length == Dds(2048, 1).Length);

if (args.Length > 2)
{
    // Real packs: the game folder is only read, everything is written to a temporary folder.
    string game = args[1], temp = Path.Combine(Path.GetTempPath(), "mpface-test-" + Guid.NewGuid().ToString("N")[..8]); Directory.CreateDirectory(temp);
    try
    {
        var library = new HeadLibrary(temp, args[2]);
        System.Text.Json.JsonElement Wait()
        {
            while (true) { var v = System.Text.Json.JsonSerializer.SerializeToElement(library.View(), new System.Text.Json.JsonSerializerOptions { PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase }); if (!v.GetProperty("busy").GetBoolean()) return v; Thread.Sleep(50); }
        }
        library.Detect(game); var view = Wait(); var packs = view.GetProperty("packs").EnumerateArray().ToList();
        Console.WriteLine($"found {packs.Count} head packs: " + string.Join(", ", packs.Select(p => p.GetProperty("name").GetString() + (p.GetProperty("on").GetBoolean() ? " (on)" : ""))));
        Check("search finishes without an error", view.GetProperty("error").ValueKind == System.Text.Json.JsonValueKind.Null && packs.Count > 0);
        Check("only packs the game loads that add heads start on", packs.All(p => p.GetProperty("on").GetBoolean() == (p.GetProperty("loaded").GetBoolean() && p.GetProperty("addsHeads").GetBoolean())));
        Check("packs that are on are ready to use", packs.Where(p => p.GetProperty("on").GetBoolean()).All(p => p.GetProperty("ready").GetBoolean()));

        // A pack picked by hand, from a copy outside the game folder, which then gets damaged.
        var smallest = packs.Where(p => p.GetProperty("addsHeads").GetBoolean()).Select(p => p.GetProperty("folder").GetString()!).MinBy(f => HeadPacks.Archives(f).Sum(a => new FileInfo(a).Length))!;
        var mine = Path.Combine(temp, "picked", "my heads"); Directory.CreateDirectory(mine); foreach (var a in HeadPacks.Archives(smallest)) File.Copy(a, Path.Combine(mine, Path.GetFileName(a)));
        System.Text.Json.JsonElement Mine(System.Text.Json.JsonElement v) => v.GetProperty("packs").EnumerateArray().Single(p => p.GetProperty("name").GetString() == "my heads");
        library.Add([mine], game); var one = Mine(Wait()); var id = one.GetProperty("id").GetString()!;
        Check("a pack picked by hand is on and ready", one.GetProperty("on").GetBoolean() && one.GetProperty("ready").GetBoolean() && one.GetProperty("manual").GetBoolean());
        library.Detect(game); Check("searching again keeps it", Mine(Wait()).GetProperty("ready").GetBoolean());
        foreach (var a in HeadPacks.Archives(mine)) File.WriteAllBytes(a, new byte[4096]);
        library.Refresh(game); view = Wait(); one = Mine(view);
        Check("a pack that turns unreadable is named and keeps working from the app's copy", (view.GetProperty("error").GetString() ?? "").Contains("my heads") && one.GetProperty("on").GetBoolean() && one.GetProperty("ready").GetBoolean());
        library.SetPack(id, false, game); Wait(); library = new HeadLibrary(temp, args[2]);
        Check("choices survive a restart", !Mine(Wait()).GetProperty("on").GetBoolean());
        library.Remove(id); Check("removing deletes only the app's copy", !Directory.Exists(Path.Combine(library.CacheDir, id)) && HeadPacks.Archives(mine).Length > 0 && Wait().GetProperty("packs").GetArrayLength() == packs.Count);
        library.Add([Path.Combine(temp, "picked")], game); Check("a folder without heads says so", (Wait().GetProperty("error").GetString() ?? "").Contains("No MP heads"));
    }
    finally { Directory.Delete(temp, true); }
}

// Tattoos: the outfit names a list and a tattoo by hash, and the lists say where on the head it goes.
var inked = "<OutfitPedData><ModelHash>0x9c9effd8</ModelHash><PedProperties><HeadFeatures WasInArray=\"true\"></HeadFeatures><TattooLogoDecals><Decal collection=\"0x0000000a\" value=\"-1\" name=\"Tom &amp; Jerry\" /><Decal collection=\"12\" value=\"0xBC614E\" /><Decal collection=\"?\" value=\"1\" /></TattooLogoDecals></PedProperties><SpoonerAttachments><TattooLogoDecals><Decal collection=\"1\" value=\"1\" /></TattooLogoDecals></SpoonerAttachments></OutfitPedData>";
Check("an outfit's tattoos are read, without those of attached peds", MenyooOutfit.Parse(inked)!.Tattoos!.SequenceEqual([new("0000000affffffff", "Tom & Jerry"), new("0000000c00bc614e", "")]));
Check("tattoos in the form older Menyoo versions wrote are read", MenyooOutfit.Parse(inked.Replace("<Decal ", "<:anonymous "))!.Tattoos!.SequenceEqual(MenyooOutfit.Parse(inked)!.Tattoos!));
string Inked(string text, params OutfitTattoo[]? tattoos) { var f = MenyooOutfit.Parse(text)!; f.Tattoos = tattoos; return MenyooOutfit.Replace(text, f); }
string List(string text) => Regex.Match(text, "<TattooLogoDecals.*?(?=<DamagePacks|</PedProperties>)", RegexOptions.Singleline).Value;
OutfitTattoo tom = new("0000000affffffff", "Tom & Jerry"), plain = new("0000000c00bc614e", ""), extra = new("8a885d38e72aa018", "A \"b\" <c>");
Check("a face without a tattoo list leaves the outfit's alone", List(Inked(inked, null)) == List(inked) && List(Inked(inked, tom, plain)) == List(inked) && MenyooOutfit.Parse(created)!.Tattoos!.Length == 0);
Check("removing a tattoo leaves the others and what can't be read", List(Inked(inked, plain)) == List(inked).Replace("<Decal collection=\"0x0000000a\" value=\"-1\" name=\"Tom &amp; Jerry\" />", ""));
Check("a new tattoo goes at the end, the way Menyoo writes it", List(Inked(inked, tom, plain, extra)) == List(inked).Replace("</Tattoo", "<Decal collection=\"0x8a885d38\" value=\"0xe72aa018\" name=\"A &quot;b&quot; &lt;c&gt;\" /></Tattoo") && MenyooOutfit.Parse(Inked(inked, tom, plain, extra))!.Tattoos![2] == extra);
Check("the order the page shows is the order saved", MenyooOutfit.Parse(Inked(inked, plain, tom))!.Tattoos!.SequenceEqual([plain, tom]) && MenyooOutfit.Parse(Inked(inked, extra, plain, tom))!.Tattoos!.SequenceEqual([extra, plain, tom]));
Check("an attached ped keeps its own tattoos", Inked(inked, extra).EndsWith(inked[inked.IndexOf("<SpoonerAttachments")..]));
const string Lined = "<OutfitPedData>\r\n\t<PedProperties>\r\n\t\t<HeadFeatures WasInArray=\"true\"></HeadFeatures>\r\n\t\t<TattooLogoDecals>\r\n\t\t\t<:anonymous collection=\"0x1\" value=\"0x2\" />\r\n\t\t</TattooLogoDecals>\r\n\t\t<DamagePacks />\r\n\t</PedProperties>\r\n</OutfitPedData>"; OutfitTattoo old = new("0000000100000002", "");
var two = Lined.Replace("\t\t</Tattoo", "\t\t\t<Decal collection=\"0x8a885d38\" value=\"0xe72aa018\" name=\"x\" />\r\n\t\t</Tattoo"); extra = extra with { Name = "x" };
Check("lines and indents stay tidy", List(Inked(Lined, old, extra)) == List(two) && List(Inked(two, old)) == List(Lined) && List(Inked(two, extra)) == List(two).Replace("\t\t\t<:anonymous collection=\"0x1\" value=\"0x2\" />\r\n", ""));
Check("an emptied list is written the way Menyoo writes one", List(Inked(two)) == "<TattooLogoDecals />\r\n\t\t" && List(Inked(Inked(two), old with { Name = "" })) == List(Lined).Replace(":anonymous collection=\"0x1\" value=\"0x2\"", "Decal collection=\"0x00000001\" value=\"0x00000002\""));
var unlisted = Regex.Replace(Lined, "\\s*<TattooLogoDecals>.*</TattooLogoDecals>", "", RegexOptions.Singleline).Replace("</PedProperties>", "</PedProperties>\r\n\t<TattooLogoDecals/>");
Check("a missing list is added where Menyoo looks for it", List(Inked(unlisted, extra)) == List(two).Replace("\t\t\t<:anonymous collection=\"0x1\" value=\"0x2\" />\r\n", "") && Inked(unlisted, extra).EndsWith("</PedProperties>\r\n\t<TattooLogoDecals/>\r\n</OutfitPedData>"));
face.Tattoos = [tom, extra]; Check("a new outfit keeps the tattoos", MenyooOutfit.Parse(MenyooOutfit.Create(face))!.Tattoos!.SequenceEqual(face.Tattoos)); face.Tattoos = null;
Check("damaged tattoo IDs are refused", new[] { "", "12", "0000000AFFFFFFFF", "0000000a\" /><x a=\"", "0000000affffffff\n" }.All(id => Throws(() => Inked(inked, new OutfitTattoo(id, "")))));
string Item(string name, string zone, string more = "") => $"<Item><uvPos x=\"0.250000\" y=\"0.7\" /><scale x=\"-0.1\" y=\"0.2\" /><rotation value=\"-12.5\" /><nameHash>{name}</nameHash><txdHash>File_1</txdHash><txtHash>Picture_1</txtHash><zone>{zone}</zone>{more}</Item>";
var inks = PackLibrary.ParseTattoos("\uFEFF<?xml version=\"1.0\"?>\n<PedDecorationCollection><presets>" + Item("MP_Ab_Hair_001_M", "ZONE_HEAD", "<usesTintColor value=\"true\" /><gender>GENDER_MALE</gender>") + Item("arm", "ZONE_LEFT_ARM") + Item("0x0000002A", "ZONE_HEAD") + Item("ARM", "ZONE_HEAD") + "</presets><nameHash>some_overlays</nameHash></PedDecorationCollection>");
Check("a tattoo list is read, first of a name only", inks.Count == 3 && inks[1].Tattoo == null && inks[2].Id.EndsWith("0000002a") && inks.All(t => t.Id[..8] == inks[0].Id[..8]) && inks[0].File == "file_1");
Check("a tattoo's place, size and colour are read", inks[0].Tattoo is { X: 0.25f, Y: 0.7f, Width: -0.1f, Height: 0.2f, Degrees: -12.5f, Tint: true, Texture: "picture_1", Title: "Ab hair 1" } && inks[2].Tattoo is { Tint: false });
Check("a tattoo's name and who it is for are read", inks[0].Tattoo is { Name: "MP_Ab_Hair_001_M", Sex: "m", Fade: true } && inks[2].Tattoo is { Name: "", Sex: null, Fade: false });
var titles = PackLibrary.MenyooTitles("<PedDecalOverlays><Ped><T><Z><OVERLAY collection=\"SOME_overlays\" name=\"ARM\" caption=\"Tom &amp; Jerry\" /><OVERLAY collection=\"some_overlays\" name=\"mp_x_1\" caption=\"mp_x_1\" /></Z></T></Ped></PedDecalOverlays>");
Check("Menyoo's names are read, without the ones that only repeat the internal name", titles.Count == 1 && titles[inks[1].Id] == "Tom & Jerry" && PackLibrary.MenyooTitles("<PedDecalOverlays>").Count == 0);
Check("a broken tattoo list is skipped", PackLibrary.ParseTattoos("<PedDecorationCollection><presets>").Count == 0 && PackLibrary.ParseTattoos("<Other />").Count == 0);

// Makeup lists: the position counts, whatever the entry's tag is called and whichever categories are missing.
var overlayList = PackLibrary.ParseOverlayList("<?xml version=\"1.0\"?>\n<X><eyebrow><Item> MP_Brow_0 </Item><item>brow_1</item><Item>brow_2</Item></eyebrow><blemishes><Item>spots</Item></blemishes></X>");
Check("a makeup list keeps its order", overlayList is { Length: 13 } && overlayList[2].SequenceEqual(["mp_brow_0", "brow_1", "brow_2"]) && overlayList[0].SequenceEqual(["spots"]) && overlayList[4].Length == 0);
Check("a broken makeup list is refused", PackLibrary.ParseOverlayList("<X><eyebrow>") == null);
Check("makeup without a name gets a readable one", PackLibrary.TitleOf("ng_jane_faov_makeup_027") == "Jane makeup 27" && PackLibrary.TitleOf("mp_fm_faov_blush_000") == "Blush 0" && PackLibrary.TitleOf("mp_fm") == "mp_fm");

if (args.Length > 2)
{
    // The real hair and makeup lists: the game folder is only read.
    var temp = Directory.CreateTempSubdirectory("mpface-hair").FullName;
    try
    {
        var options = new System.Text.Json.JsonSerializerOptions { PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase };
        System.Text.Json.JsonElement View(PackLibrary l) { while (true) { var v = System.Text.Json.JsonSerializer.SerializeToElement(l.View(), options); if (!v.GetProperty("busy").GetBoolean()) return v; Thread.Sleep(50); } }
        var library = new PackLibrary(temp, args[2]); Check("no hair before the list is made", library.ReadGarment(false, true, 1, 0, 64) == null); library.Refresh(args[1]); var view = View(library);
        Check("the hair list is made without an error", view.GetProperty("ready").GetBoolean() && view.GetProperty("error").ValueKind == System.Text.Json.JsonValueKind.Null);
        foreach (var sex in new[] { "male", "female" })
        {
            var sets = view.GetProperty(sex).EnumerateArray().ToList(); int next = 0; bool joined = sets.All(s => { bool ok = s.GetProperty("start").GetInt32() == next; next += s.GetProperty("styles").GetArrayLength(); return ok; });
            Console.WriteLine($"{sex} hair: {next} numbers in {sets.Count} sets");
            Check($"{sex} hair numbers follow on without gaps", joined && next > 16 && sets[0].GetProperty("stock").GetBoolean() && sets[0].GetProperty("styles").GetArrayLength() == 16);
            Check($"{sex} hair past the end isn't there", library.ReadGarment(false, sex == "male", next, 0, 64) == null && library.ReadGarment(false, sex == "male", -1, 0, 64) == null);
            var block = library.ReadGarment(false, sex == "male", 2, 0, 256)!; int length = BitConverter.ToInt32(block, 0); var header = System.Text.Json.JsonDocument.Parse(block.AsMemory(4, length)).RootElement; int start = (length + 7) / 4 * 4; bool inside = true;
            foreach (var p in header.GetProperty("parts").EnumerateArray()) { int count = p.GetProperty("vertices").GetInt32(), order = start + p.GetProperty("order").GetInt32(); for (int i = 0; i < p.GetProperty("indices").GetInt32(); i++) inside &= BitConverter.ToUInt16(block, order + i * 2) < count; }
            Check($"{sex} hair 2 is a sound, colourable mesh", inside && header.GetProperty("parts").GetArrayLength() > 0 && header.GetProperty("textures")[0].GetProperty("mask").GetBoolean());
        }
        foreach (var sex in new[] { "male", "female" })
        {
            var sets = view.GetProperty("masks").GetProperty(sex).EnumerateArray().ToList(); int next = 0, damaged = 0, swapped = 0; var there = new List<int>();
            bool joined = sets.All(s => { bool ok = s.GetProperty("start").GetInt32() == next; next += s.GetProperty("styles").GetArrayLength(); return ok; });
            foreach (var s in sets) { int i = s.GetProperty("start").GetInt32(); foreach (var n in s.GetProperty("styles").EnumerateArray()) { if (n.GetInt32() > 0) there.Add(i); i++; } swapped += s.GetProperty("standardHead").EnumerateArray().Count(h => h.GetUInt32() != 0); }
            Parallel.ForEach(there, new ParallelOptions { MaxDegreeOfParallelism = 3 }, i => { try { if (library.ReadGarment(true, sex == "male", i, 0, 16) is { Length: > 200 }) return; } catch (Exception e) when (e is InvalidDataException or IOException) { } Interlocked.Increment(ref damaged); Console.WriteLine($"  unreadable {sex} mask: {i}"); });
            Console.WriteLine($"{sex} masks: {there.Count} in {next} numbers, {swapped} with a standard head in GTA Online");
            Check($"{sex} mask numbers follow on without gaps", joined && next > 200 && sets[0].GetProperty("stock").GetBoolean()); Check($"every {sex} mask in the list can be read", there.Count > 200 && damaged == 0);
            Check($"blank {sex} masks are empty slots", new[] { 0, 73, 120 }.All(i => !there.Contains(i)) && there.Contains(30) && there.Contains(108)); Check($"{sex} masks that get a standard head are marked", swapped > 100 && library.ReadGarment(true, sex == "male", next, 0, 64) == null);
        }
        var makeup = view.GetProperty("makeup"); var lists = makeup.GetProperty("lists").EnumerateArray().Select(l => l.EnumerateArray().ToList()).ToList(); string Name(System.Text.Json.JsonElement i) => i.GetProperty("name").GetString()!;
        Console.WriteLine($"makeup lists: {string.Join(", ", lists.Select(l => l.Count))}; {lists.SelectMany(l => l).Count(i => Name(i).StartsWith("makeup/"))} read from packs");
        Check("all makeup lists are there", lists.Count == 13 && lists.All(l => l.Count > 0) && makeup.GetProperty("on").GetBoolean());
        int broken = 0, cached = 0;
        foreach (var i in lists.SelectMany(l => l).Where(i => i.GetProperty("kind").ValueKind == System.Text.Json.JsonValueKind.String).DistinctBy(Name))
            foreach (var map in new[] { "", "_n", "_s" }.Where(m => m == "" || i.GetProperty(m == "_n" ? "normal" : "spec").GetBoolean()))
                if (!Name(i).StartsWith("makeup/")) { if (File.Exists(Path.Combine(args[2], "tex", Name(i) + map + ".dds"))) cached++; else { broken++; Console.WriteLine("  not in the cache: " + Name(i) + map); } }
                else if (library.ReadOverlay(Name(i).Split('/')[^1] + map) is not { Length: > 128 } dds || BitConverter.ToUInt32(dds, 0) != 0x20534444) { broken++; Console.WriteLine("  unreadable: " + Name(i) + map); }
        Check("every texture in the makeup lists can be read", broken == 0 && cached > 0);
        var tattoos = view.GetProperty("tattoos"); var onHead = tattoos.GetProperty("head").EnumerateArray().ToList(); var known = onHead.Select(t => t.GetProperty("id").GetString()!).Concat(tattoos.GetProperty("body").EnumerateArray().Select(t => t.GetString()!)).ToHashSet(); int unread = 0, blocks = 0;
        Parallel.ForEach(onHead.Where(t => t.GetProperty("file").ValueKind == System.Text.Json.JsonValueKind.String), new ParallelOptions { MaxDegreeOfParallelism = 2 }, t => { if (library.ReadTattoo(t.GetProperty("id").GetString()!) is not { Length: > 128 } dds || BitConverter.ToUInt32(dds, 0) != 0x20534444) { Interlocked.Increment(ref unread); Console.WriteLine("  unreadable tattoo: " + t); } else if (BitConverter.ToUInt32(dds, 84) == 0 && !Enumerable.Range(0, (dds.Length - 128) / 4).Any(i => dds[131 + i * 4] < 255)) { Interlocked.Increment(ref blocks); Console.WriteLine("  a solid block: " + t); } });
        var saved = Directory.EnumerateFiles(args[0], "*.xml", SearchOption.AllDirectories).Select(MenyooOutfit.Read).SelectMany(f => f?.Tattoos ?? []).ToList();
        Console.WriteLine($"tattoos: {onHead.Count} on the head, {known.Count - onHead.Count} on the body; outfits wear {saved.Count}, {saved.Count(t => !known.Contains(t.Id))} of them not in any pack");
        Check("no head tattoo has lost its transparency", blocks == 0); Check("every head tattoo's texture can be read", onHead.Count > 100 && unread == 0 && onHead.All(t => t.GetProperty("file").ValueKind == System.Text.Json.JsonValueKind.String)); Check("the tattoos in real outfits are found, apart from ones a pack no longer has", saved.Count(t => !known.Contains(t.Id)) <= saved.Count / 20);
        Check("the game's own head tattoos are there for both", new[] { "m", "f" }.All(sex => new[] { true, false }.All(fade => onHead.Count(t => t.GetProperty("stock").GetBoolean() && t.GetProperty("fade").GetBoolean() == fade && (t.GetProperty("sex").GetString() ?? sex) == sex) > 10)));
        library.SetMakeup(false); Check("the makeup switch is remembered", !View(new PackLibrary(temp, args[2])).GetProperty("makeup").GetProperty("on").GetBoolean());
        var again = new PackLibrary(temp, args[2]); Check("the hair list is there at once next time", System.Text.Json.JsonSerializer.SerializeToElement(again.View(), options) is var v2 && v2.GetProperty("ready").GetBoolean() && v2.GetProperty("stamp").GetString() == view.GetProperty("stamp").GetString());
    }
    finally { Directory.Delete(temp, true); }
}

if (args.Length > 0)
{
    int styled = 0, hairWrong = 0, inkWrong = 0, inkedFiles = 0, files = 0, same = 0, outside = 0;
    foreach (var f in Directory.EnumerateFiles(args[0], "*.xml", SearchOption.AllDirectories))
    {
        var text = Encoding.Latin1.GetString(File.ReadAllBytes(f)); var original = MenyooOutfit.Parse(text);
        if (original == null) continue;
        files++; if (original.Style != null) styled++;
        var rewritten = MenyooOutfit.Replace(text, original);
        if (original.Style is { } style)
        {
            // Changing the hair must change nothing but the hair entry.
            var other = MenyooOutfit.Parse(text)!; other.Style = style + 1; other.StyleTexture = 3; var changed = MenyooOutfit.Replace(text, other);
            int at = Enumerable.Range(0, Math.Min(changed.Length, rewritten.Length)).FirstOrDefault(i => changed[i] != rewritten[i], -1), tail = 1; while (changed[^tail] == rewritten[^tail]) tail++;
            if (MenyooOutfit.Parse(changed) is not { StyleTexture: 3 } c || c.Style != style + 1 || changed.Length - tail - at > 12) { hairWrong++; Console.WriteLine("  hair change touched more than the hair: " + f); }
        }
        // Adding a tattoo and taking it off again must bring back the same file. With one of the outfit's own taken off, everything else must stay.
        var tattoo = new OutfitTattoo("0123456789abcdef", "test"); string With(params OutfitTattoo[] tattoos) { var f2 = MenyooOutfit.Parse(text)!; f2.Tattoos = tattoos; return MenyooOutfit.Replace(text, f2); }
        string Back(string t) { var f2 = MenyooOutfit.Parse(t)!; f2.Tattoos = original.Tattoos; return MenyooOutfit.Replace(t, f2); }
        var own = original.Tattoos!; var more = With([.. own, tattoo]); string Loose(string t) => Regex.Replace(t, @"\s*<TattooLogoDecals ?/>", "");
        bool right = MenyooOutfit.Parse(more)!.Tattoos!.SequenceEqual([.. own, tattoo]) && more.IndexOf("0x89abcdef") < more.IndexOf("</PedProperties>") && (own.Length > 0 ? Back(more) == rewritten : Loose(Back(more)) == Loose(rewritten));
        if (own.Length > 0) { inkedFiles++; var less = With(own[1..]); right &= MenyooOutfit.Parse(less)!.Tattoos!.SequenceEqual(own[1..]) && Regex.Replace(less, @"\s*<TattooLogoDecals(?: ?/>|>.*?</TattooLogoDecals>)", "", RegexOptions.Singleline) == Regex.Replace(rewritten, @"\s*<TattooLogoDecals(?: ?/>|>.*?</TattooLogoDecals>)", "", RegexOptions.Singleline); }
        if (!right) { inkWrong++; if (inkWrong < 5) Console.WriteLine("  tattoo change went wrong: " + f); }
        if (Same(original, MenyooOutfit.Parse(rewritten)!) && MenyooOutfit.Parse(rewritten)!.Style == original.Style) same++; else if (files - same < 5) Console.WriteLine("  value changed: " + f);
        string Rest(string t) { int a = t.IndexOf("<HeadFeatures"), b = t.IndexOf("</HeadFeatures>"); return t[..a] + t[b..]; }
        if (Rest(text) == Rest(rewritten)) outside++; else if (files - outside < 5) Console.WriteLine("  other text changed: " + f);
    }
    Console.WriteLine($"real outfits: {files} read, {same} keep every value, {outside} unchanged outside the face, {styled} with a hairstyle");
    Check("changing the hair of real outfits touches only the hair", styled > 0 && hairWrong == 0);
    Console.WriteLine($"{inkedFiles} real outfits have tattoos");
    Check("changing the tattoos of real outfits touches only that list", inkedFiles > 0 && inkWrong == 0);
    Check("real outfits survive a round trip", files > 0 && same == files && outside == files);
}
Console.WriteLine($"{passed} passed, {failed} failed");
return failed == 0 ? 0 : 1;

static bool Throws(Action a) { try { a(); return false; } catch (InvalidDataException) { return true; } }
