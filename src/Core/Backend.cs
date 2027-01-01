using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MpFaceCreator;

public sealed record Reply(int Status, string ContentType, byte[] Body);

/// <summary>Native file dialogs, supplied by the desktop window. Null when running with --serve.</summary>
public interface IDialogs
{
    string? PickGameFolder(string? current);
    string? OpenOutfit(string? folder);
    string? SaveOutfit(string? folder, string name);
    string[] PickHeadPacks(string? folder);
}

/// <summary>Answers the page's requests. The window calls it in-process, so the app opens no network port.</summary>
public sealed class Backend
{
    readonly string webDir, dataDir, settingsPath;
    readonly string? outfitOverride;
    readonly IDialogs? dialogs;
    readonly HeadLibrary heads;
    readonly PackLibrary packs;
    readonly object gate = new();
    string? gameDir, error;
    string step = ""; double fraction; bool working;
    // Files the user picked in a dialog this session. Saving elsewhere is refused.
    readonly HashSet<string> allowed = new(StringComparer.OrdinalIgnoreCase);

    public bool Dirty { get; private set; }
    string CacheDir => Path.Combine(dataDir, "cache");
    string? OutfitDir => outfitOverride ?? (gameDir == null ? null : Path.Combine(gameDir, "menyooStuff", "Outfit"));

    public Backend(string webDir, string dataDir, IDialogs? dialogs, string? gameOverride = null, string? outfitOverride = null)
    {
        this.webDir = Path.GetFullPath(webDir); this.dataDir = Path.GetFullPath(dataDir); this.dialogs = dialogs; this.outfitOverride = outfitOverride == null ? null : Path.GetFullPath(outfitOverride);
        settingsPath = Path.Combine(this.dataDir, "settings.json");
        Directory.CreateDirectory(this.dataDir);
        heads = new HeadLibrary(this.dataDir, CacheDir);
        packs = new PackLibrary(this.dataDir, CacheDir);
        gameDir = GameExtractor.IsGameFolder(gameOverride) ? gameOverride : LoadGameDir() ?? GameLocator.Find();
    }

    public async Task<Reply> Handle(string method, string pathAndQuery, Stream? body)
    {
        try
        {
            var uri = new Uri("http://app" + pathAndQuery);
            var path = Uri.UnescapeDataString(uri.AbsolutePath);
            if ((path.StartsWith("/hair/") || path.StartsWith("/mask/")) && method == "GET") return await Task.Run(() => GarmentFile(path, uri.Query));
            if (path.StartsWith("/makeup/") && method == "GET") return await Task.Run(() => MakeupFile(path));
            if (path.StartsWith("/tattoo/") && method == "GET") return await Task.Run(() => TattooFile(path));
            if (!path.StartsWith("/api/"))
                return method != "GET" ? Error(405, "Not allowed.")
                    : path.StartsWith("/cache/") ? ServeFile(CacheDir, path[7..]) : path.StartsWith("/heads/") ? ServeFile(heads.CacheDir, path[7..]) : ServeFile(webDir, path == "/" ? "index.html" : path[1..]);

            JsonElement json = default;
            if (method == "POST" && body != null)
            {
                using var ms = new MemoryStream(); await body.CopyToAsync(ms);
                if (ms.Length > 0) json = JsonDocument.Parse(ms.ToArray()).RootElement;
            }
            string Arg(string name) => json.GetProperty(name).GetString() ?? throw new InvalidDataException($"Missing {name}.");
            Face FaceArg() => json.GetProperty("face").Deserialize<Face>(Json.Options) ?? throw new InvalidDataException("Missing face.");

            switch (method, path)
            {
                case ("GET", "/api/status"): return Ok(Status());
                case ("POST", "/api/game"): SetGame(Arg("path")); return Ok(Status());
                case ("POST", "/api/game/browse"):
                    if (dialogs?.PickGameFolder(gameDir) is { } dir) SetGame(dir);
                    return Ok(Status());
                case ("POST", "/api/extract"): StartExtract(); return Ok(Status());
                case ("POST", "/api/dirty"): Dirty = json.GetProperty("dirty").GetBoolean(); return Ok(new { });
                case ("GET", "/api/heads"): return Ok(heads.View());
                case ("POST", "/api/heads/detect"): heads.Detect(ReadyGame()); return Ok(heads.View());
                case ("POST", "/api/heads/refresh"): heads.Refresh(ReadyGame()); return Ok(heads.View());
                case ("POST", "/api/heads/set"):
                    if (json.TryGetProperty("enabled", out var enabled)) heads.SetEnabled(enabled.GetBoolean(), ReadyGame());
                    else heads.SetPack(Arg("id"), json.GetProperty("on").GetBoolean(), ReadyGame());
                    return Ok(heads.View());
                case ("POST", "/api/heads/remove"): heads.Remove(Arg("id")); return Ok(heads.View());
                case ("POST", "/api/heads/add"):
                    // The window asks with a folder dialog. Without a window (--serve) the page sends the path.
                    var folders = dialogs?.PickHeadPacks(PacksFolder()) ?? [Path.GetFullPath(Arg("path"))];
                    if (folders.Length > 0) heads.Add(folders, ReadyGame());
                    return Ok(heads.View());
                case ("GET", "/api/packs"): return Ok(packs.View());
                case ("POST", "/api/packs/refresh"): packs.Refresh(ReadyGame()); return Ok(packs.View());
                case ("POST", "/api/packs/makeup"): packs.SetMakeup(json.GetProperty("on").GetBoolean()); return Ok(packs.View());
                case ("GET", "/api/outfits"): return Ok(await Task.Run(ListOutfits));
                case ("POST", "/api/outfit/open"): return Ok(Open(Resolve(Arg("path"))));
                case ("POST", "/api/outfit/browse"):
                    if (dialogs?.OpenOutfit(OutfitDir) is not { } picked) return Ok(new { cancelled = true });
                    allowed.Add(Path.GetFullPath(picked));
                    return Ok(Open(Path.GetFullPath(picked)));
                case ("POST", "/api/outfit/save"): { var p = Resolve(Arg("path")); MenyooOutfit.Save(p, FaceArg()); return Ok(Describe(p)); }
                case ("POST", "/api/outfit/new"): return Ok(SaveNew(Arg("name"), FaceArg(), json.TryGetProperty("from", out var from) && from.GetString() is { } source ? Resolve(source) : null));
                default: return Error(404, "Unknown request.");
            }
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return Error(400, e.Message);
        }
    }

    object Status()
    {
        lock (gate) return new
        {
            gameDir, gameFound = gameDir != null, ready = !working && gameDir != null && GameExtractor.IsCacheReady(gameDir, CacheDir),
            working, step, fraction, error, desktop = dialogs != null, outfits = OutfitDir != null && Directory.Exists(OutfitDir),
        };
    }

    string ReadyGame()
    {
        lock (gate) return !working && gameDir != null && GameExtractor.IsCacheReady(gameDir, CacheDir) ? gameDir : throw new InvalidOperationException("The game files have to be read first.");
    }

    string? PacksFolder() => gameDir == null ? null : new[] { HeadPacks.ModsFolder(gameDir), Path.Combine(gameDir, "mods"), gameDir }.FirstOrDefault(Directory.Exists);

    void SetGame(string dir)
    {
        if (!GameExtractor.IsGameFolder(dir)) throw new InvalidDataException("That folder has no GTA5.exe and x64v.rpf. Pick the folder GTA V (Legacy) is installed in.");
        lock (gate) { if (working) throw new InvalidOperationException("Still reading the game files."); gameDir = Path.GetFullPath(dir); error = null; }
        File.WriteAllText(settingsPath, JsonSerializer.Serialize(new { gameDir }, Json.Options));
    }

    void StartExtract()
    {
        string dir;
        lock (gate)
        {
            if (working) return;
            dir = gameDir ?? throw new InvalidOperationException("Pick your GTA V folder first.");
            working = true; error = null; step = "Starting"; fraction = 0;
        }
        Task.Run(() =>
        {
            string? failure = null;
            try { new GameExtractor(dir, CacheDir).Run(new Direct(p => { lock (gate) (step, fraction) = p; })); }
            catch (Exception e) { failure = (e is AggregateException a ? a.Flatten().InnerExceptions[0] : e).Message; }
            lock (gate) { working = false; error = failure; }
        });
    }

    sealed class Direct(Action<(string, double)> act) : IProgress<(string Step, double Fraction)> { public void Report((string Step, double Fraction) v) => act(v); }

    List<object> ListOutfits()
    {
        var list = new List<object>();
        if (OutfitDir == null || !Directory.Exists(OutfitDir)) return list;
        foreach (var file in Directory.EnumerateFiles(OutfitDir, "*.xml", SearchOption.AllDirectories).Order(StringComparer.OrdinalIgnoreCase))
        {
            Face? face;
            try { face = MenyooOutfit.Read(file); } catch (IOException) { continue; }
            if (face == null) continue;
            list.Add(new { path = Path.GetRelativePath(OutfitDir, file), name = Path.GetFileNameWithoutExtension(file), folder = Path.GetDirectoryName(Path.GetRelativePath(OutfitDir, file)), male = face.Male, addon = face.Shape.Concat(face.Skin).Any(i => i >= GameExtractor.HeadCount) });
        }
        return list;
    }

    object Open(string path) => new { path = Describe(path).Path, name = Path.GetFileNameWithoutExtension(path), face = MenyooOutfit.Read(path) ?? throw new InvalidDataException("This outfit has no face in it. Only MP characters save one.") };

    sealed record OutfitRef(string Path, string Name);
    OutfitRef Describe(string p) => new(OutfitDir != null && Inside(OutfitDir, p) ? Path.GetRelativePath(OutfitDir, p) : p, Path.GetFileNameWithoutExtension(p));

    object SaveNew(string name, Face face, string? from)
    {
        name = name.Trim();
        if (name.Length == 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) throw new InvalidDataException("That name can't be used for a file.");
        string path;
        if (dialogs != null)
        {
            var picked = dialogs.SaveOutfit(OutfitDir, name + ".xml");
            if (picked == null) return new { cancelled = true };
            path = Path.GetFullPath(picked); allowed.Add(path);   // the dialog already asked about overwriting
        }
        else
        {
            path = Path.Combine(OutfitDir ?? throw new InvalidOperationException("Pick your GTA V folder first."), name + ".xml");
            if (File.Exists(path)) throw new InvalidDataException("An outfit with that name already exists.");
        }
        MenyooOutfit.SaveNew(path, face, from);
        return Describe(path);
    }

    string Resolve(string path)
    {
        var full = Path.GetFullPath(Path.Combine(OutfitDir ?? dataDir, path));
        if (!(OutfitDir != null && Inside(OutfitDir, full)) && !allowed.Contains(full)) throw new InvalidDataException("That file is outside the outfit folder.");
        if (!full.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Outfits are .xml files.");
        return full;
    }

    static bool Inside(string root, string full) => full.StartsWith(Path.GetFullPath(root) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    /// <summary>/hair/m/31/0?max=512 is texture 0 of male hair 31, with textures up to 512 pixels. /mask/f/12/0 is a mask.</summary>
    Reply GarmentFile(string path, string query)
    {
        var m = Regex.Match(path, @"^/(hair|mask)/([mf])/(\d{1,5})/(\d{1,3})$"); var max = Regex.Match(query, @"[?&]max=(\d{2,4})(&|$)");
        if (!m.Success) return Error(404, "Not found.");
        var data = packs.ReadGarment(m.Groups[1].Value == "mask", m.Groups[2].Value == "m", int.Parse(m.Groups[3].Value), int.Parse(m.Groups[4].Value), max.Success ? int.Parse(max.Groups[1].Value) : 2048);
        return data == null ? Error(404, "That slot is empty.") : new Reply(200, "application/octet-stream", data);
    }

    /// <summary>/makeup/1a2b3c4d/name.dds is a mod's makeup texture. The part before the name only changes with the packs, so nothing old is reused.</summary>
    Reply MakeupFile(string path)
    {
        var m = Regex.Match(path, @"^/makeup/[0-9a-f]{8}/([^/\\]+)\.dds$");
        return m.Success && packs.ReadOverlay(m.Groups[1].Value) is { } data ? new Reply(200, "application/octet-stream", data) : Error(404, "Not found.");
    }

    /// <summary>/tattoo/1a2b3c4d/0123456789abcdef.dds is a head tattoo's texture. The first part changes with the packs, the second is its ID.</summary>
    Reply TattooFile(string path)
    {
        var m = Regex.Match(path, @"^/tattoo/[0-9a-f]{8}/([0-9a-f]{16})\.dds$");
        return m.Success && packs.ReadTattoo(m.Groups[1].Value) is { } data ? new Reply(200, "application/octet-stream", data) : Error(404, "Not found.");
    }

    static Reply ServeFile(string root, string relative)
    {
        var full = Path.GetFullPath(Path.Combine(root, relative));
        if (!Inside(root, full) || !File.Exists(full)) return Error(404, "Not found.");
        var type = Path.GetExtension(full).ToLowerInvariant() switch
        {
            ".html" => "text/html; charset=utf-8", ".js" => "text/javascript; charset=utf-8", ".css" => "text/css; charset=utf-8",
            ".json" => "application/json", ".svg" => "image/svg+xml", ".png" => "image/png", _ => "application/octet-stream",
        };
        return new Reply(200, type, File.ReadAllBytes(full));
    }

    string? LoadGameDir()
    {
        try
        {
            if (!File.Exists(settingsPath)) return null;
            var dir = JsonDocument.Parse(File.ReadAllText(settingsPath)).RootElement.GetProperty("gameDir").GetString();
            return GameExtractor.IsGameFolder(dir) ? dir : null;
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or IOException) { return null; }
    }

    static Reply Ok(object value) => new(200, "application/json", JsonSerializer.SerializeToUtf8Bytes(value, Json.Options));
    static Reply Error(int status, string message) => new(status, "application/json", Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { error = message })));
}
