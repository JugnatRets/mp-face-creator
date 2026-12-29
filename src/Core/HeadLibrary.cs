using System.Text.Json;
using CodeWalker.GameFiles;

namespace MpFaceCreator;

/// <summary>The user's add-on head packs: which are known, which are on, and the background work of finding and reading them.</summary>
public sealed class HeadLibrary
{
    sealed class Saved
    {
        public bool Enabled { get; set; } = true;
        /// <summary>Set after the first automatic search, so it only runs by itself once.</summary>
        public bool Detected { get; set; }
        public List<HeadPack> Packs { get; set; } = [];
        /// <summary>Folders without heads and their stamps, so searching again only opens archives that changed.</summary>
        public Dictionary<string, string> Empty { get; set; } = [];
        public List<string> Unreadable { get; set; } = [];
    }

    readonly object gate = new();
    readonly string file, gameCache;
    readonly Saved saved;
    bool busy; string step = ""; double fraction; string? error; int found;

    /// <summary>One folder per pack, named after its ID.</summary>
    public string CacheDir { get; }

    public HeadLibrary(string dataDir, string gameCache)
    {
        file = Path.Combine(dataDir, "heads.json"); CacheDir = Path.Combine(dataDir, "heads"); this.gameCache = gameCache;
        try { saved = File.Exists(file) ? JsonSerializer.Deserialize<Saved>(File.ReadAllText(file), Json.Options) ?? new() : new(); }
        catch (Exception e) when (e is JsonException or IOException) { saved = new(); }
    }

    public object View()
    {
        lock (gate)
        {
            var ready = saved.Packs.Where(p => HeadPacks.IsCached(p, CacheDir)).ToHashSet();
            var usable = saved.Enabled ? saved.Packs.Where(p => p.On && ready.Contains(p)).ToList() : [];
            object Sources(bool male) { var (shapes, skins) = HeadPacks.Resolve(usable, male); return new { shapes, skins }; }
            return new
            {
                enabled = saved.Enabled, detected = saved.Detected, busy, step, fraction, error, found, unreadable = saved.Unreadable,
                packs = saved.Packs.Select(p => new { p.Id, p.Name, p.Folder, p.Stamp, p.Manual, p.On, p.Loaded, p.AddsHeads, p.Unfit, p.Problem, p.Male, p.Female, ready = ready.Contains(p), missing = !Directory.Exists(p.Folder) }),
                male = Sources(true), female = Sources(false),
            };
        }
    }

    public void SetEnabled(bool on, string gameDir) { lock (gate) { Idle(); saved.Enabled = on; Save(); } if (on) Refresh(gameDir); }

    public void SetPack(string id, bool on, string gameDir)
    {
        lock (gate) { Idle(); Find(id).On = on; Save(); }
        if (on) Refresh(gameDir);
    }

    /// <summary>Forgets a pack added by hand and deletes the app's own copy of its heads. The dlcpack isn't touched.</summary>
    public void Remove(string id)
    {
        lock (gate)
        {
            Idle(); var pack = Find(id);
            if (!pack.Manual) throw new InvalidOperationException("Packs found automatically can only be switched off.");
            saved.Packs.Remove(pack); Save();
            var copy = Path.Combine(CacheDir, pack.Id);
            if (Directory.Exists(copy)) Directory.Delete(copy, true);
        }
    }

    /// <summary>Looks through the mods folder. Packs the game loads that add heads start switched on; the user's own choices are kept.</summary>
    public void Detect(string gameDir) => Work(() =>
    {
        Report("Reading the game’s mod list", 0);
        GTA5Keys.LoadFromPath(gameDir, false, null);
        var order = HeadPacks.LoadList(gameDir); var folders = HeadPacks.Candidates(gameDir);
        List<HeadPack> before; Dictionary<string, string> empty;
        lock (gate) { before = [.. saved.Packs]; empty = new(saved.Empty, StringComparer.OrdinalIgnoreCase); }
        var scanned = new HeadPack?[folders.Count]; var stamps = new string[folders.Count]; var bad = new List<string>(); int done = 0;
        // Two at a time: more only makes a hard drive jump around.
        Parallel.For(0, folders.Count, new ParallelOptions { MaxDegreeOfParallelism = 2 }, i =>
        {
            stamps[i] = HeadPacks.StampOf(folders[i]);
            var known = before.FirstOrDefault(p => p.Id == HeadPacks.IdOf(folders[i]) && p.Stamp == stamps[i]);
            if (known != null) scanned[i] = known;
            else if (empty.GetValueOrDefault(folders[i]) != stamps[i])
                try { scanned[i] = HeadPacks.Scan(folders[i]); }
                catch (Exception e) when (Unreadable(e))
                {
                    lock (bad) bad.Add(Path.GetFileName(folders[i]));
                    // A pack that was fine before keeps its entry and the app's copy, in case the drive only hiccuped.
                    stamps[i] = ""; scanned[i] = before.FirstOrDefault(p => p.Id == HeadPacks.IdOf(folders[i]));
                }
            Report($"Checking mods: {Path.GetFileName(folders[i])}", Interlocked.Increment(ref done) / (double)folders.Count);
        });
        lock (gate)
        {
            var packs = scanned.OfType<HeadPack>().ToList(); int news = 0;
            foreach (var p in packs)
            {
                Place(p, order);
                var old = before.FirstOrDefault(b => b.Id == p.Id);
                if (old == null) { news++; p.On = p.Loaded && p.AddsHeads && p.Problem == null; }
                else { p.On = old.On; p.Manual = old.Manual; }
            }
            foreach (var p in before.Where(b => b.Manual && packs.All(p => p.Id != b.Id))) { Place(p, order); packs.Add(p); }
            saved.Packs = Sorted(packs); saved.Detected = true; saved.Unreadable = [.. bad.Order(StringComparer.OrdinalIgnoreCase)]; found = news;
            saved.Empty = Enumerable.Range(0, folders.Count).Where(i => scanned[i] == null && stamps[i] != "").ToDictionary(i => folders[i], i => stamps[i]);
            Save();
            var keep = saved.Packs.Select(p => p.Id).ToHashSet();
            if (Directory.Exists(CacheDir)) foreach (var copy in Directory.GetDirectories(CacheDir).Where(d => !keep.Contains(Path.GetFileName(d)))) Directory.Delete(copy, true);
        }
        ExtractMissing();
    });

    /// <summary>Adds dlcpack folders the user picked. Picking the folder that holds the dlcpacks adds every pack in it that has heads.</summary>
    public void Add(IReadOnlyList<string> picked, string gameDir) => Work(() =>
    {
        GTA5Keys.LoadFromPath(gameDir, false, null);
        var order = HeadPacks.LoadList(gameDir); var none = new List<string>(); int added = 0;
        foreach (var top in picked)
        {
            bool direct = HeadPacks.Archives(top).Length > 0;
            var folders = direct ? [top] : Directory.Exists(top) ? Directory.GetDirectories(top).Where(d => HeadPacks.Archives(d).Length > 0).ToArray() : [];
            int here = 0;
            for (int i = 0; i < folders.Length; i++)
            {
                Report($"Checking {Path.GetFileName(folders[i])}", i / (double)folders.Length);
                HeadPack? pack;
                try { pack = HeadPacks.Scan(folders[i]); } catch (Exception e) when (!direct && Unreadable(e)) { continue; }
                if (pack == null) continue;
                here++; added++; Place(pack, order);
                lock (gate)
                {
                    var old = saved.Packs.FirstOrDefault(p => p.Id == pack.Id);
                    // A pack picked by itself is meant to be used. A whole folder of packs starts out like a search does.
                    pack.On = pack.Problem == null && (direct || (old?.On ?? pack.Loaded && pack.AddsHeads)); pack.Manual = old?.Manual ?? true;
                    if (old != null) saved.Packs.Remove(old);
                    saved.Packs = Sorted(saved.Packs.Append(pack)); Save();
                }
            }
            if (here == 0) none.Add(Path.GetFileName(top.TrimEnd('\\', '/')));
        }
        found = added;
        ExtractMissing();
        if (none.Count > 0) throw new InvalidDataException($"No MP heads were found in {string.Join(", ", none)}.");
    });

    /// <summary>Reads packs that are on but not cached yet, or that changed since.</summary>
    public void Refresh(string gameDir)
    {
        List<HeadPack> changed;
        lock (gate)
        {
            if (busy || !saved.Enabled) return;
            changed = [.. saved.Packs.Where(p => p.On && HeadPacks.StampOf(p.Folder) is var now && now != "" && now != p.Stamp)];
            if (changed.Count == 0 && !saved.Packs.Any(NeedsReading)) return;
        }
        Work(() =>
        {
            GTA5Keys.LoadFromPath(gameDir, false, null);
            var failed = new List<string>();
            foreach (var old in changed)
            {
                HeadPack now;
                try { now = HeadPacks.Scan(old.Folder) ?? new HeadPack { Id = old.Id, Name = old.Name, Folder = old.Folder, Stamp = HeadPacks.StampOf(old.Folder), Problem = "This pack no longer has any MP heads." }; }
                catch (Exception e) when (Unreadable(e)) { failed.Add(old.Name); continue; }
                (now.On, now.Manual, now.Loaded, now.Position) = (old.On, old.Manual, old.Loaded, old.Position);
                lock (gate) { saved.Packs = Sorted(saved.Packs.Select(p => p == old ? now : p)); Save(); }
            }
            ExtractMissing(failed);
        });
    }

    bool NeedsReading(HeadPack p) => p.On && p.Problem == null && Directory.Exists(p.Folder) && !HeadPacks.IsCached(p, CacheDir);

    static bool Unreadable(Exception e) => e is InvalidDataException or IOException or UnauthorizedAccessException;

    /// <summary>One pack that can't be read doesn't stop the others; it is named at the end.</summary>
    void ExtractMissing(List<string>? failed = null)
    {
        failed ??= []; List<HeadPack> todo; lock (gate) todo = saved.Enabled ? [.. saved.Packs.Where(NeedsReading)] : [];
        if (todo.Count > 0) Extract(todo, failed);
        if (failed.Count > 0) throw new InvalidDataException($"Couldn’t read {string.Join(", ", failed)}. If the game is running or the pack is being copied, try again in a moment.");
    }

    void Extract(List<HeadPack> todo, List<string> failed)
    {
        var stock = GameExtractor.ReadStockHead(gameCache);
        Directory.CreateDirectory(CacheDir);
        for (int i = 0; i < todo.Count; i++)
        {
            var pack = todo[i]; int n = i;
            Report($"Reading heads from {pack.Name}", n / (double)todo.Count);
            // Work on a copy: the page may ask for the list while this runs.
            var copy = JsonSerializer.Deserialize<HeadPack>(JsonSerializer.Serialize(pack, Json.Options), Json.Options)!;
            try { HeadPacks.Extract(copy, CacheDir, stock, f => Report($"Reading heads from {pack.Name}", (n + f) / todo.Count)); }
            catch (Exception e) when (Unreadable(e)) { failed.Add(pack.Name); continue; }
            lock (gate) { (pack.Male, pack.Female, pack.Unfit, pack.Problem) = (copy.Male, copy.Female, copy.Unfit, copy.Problem); Save(); }
        }
    }

    static void Place(HeadPack p, List<string> order)
    {
        int at = order.FindIndex(n => n.Equals(p.Name, StringComparison.OrdinalIgnoreCase));
        p.Loaded = at >= 0; p.Position = at >= 0 ? at : int.MaxValue;
    }

    static List<HeadPack> Sorted(IEnumerable<HeadPack> packs) => [.. packs.OrderBy(p => p.Order).ThenBy(p => p.Position).ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)];
    HeadPack Find(string id) => saved.Packs.FirstOrDefault(p => p.Id == id) ?? throw new InvalidDataException("That head pack isn’t in the list any more.");
    void Idle() { if (busy) throw new InvalidOperationException("Still reading head packs."); }
    void Report(string what, double f) { lock (gate) (step, fraction) = (what, f); }

    void Save()
    {
        var temp = file + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(saved, Json.Options)); File.Move(temp, file, true);
    }

    void Work(Action act)
    {
        lock (gate) { Idle(); busy = true; error = null; found = 0; (step, fraction) = ("Starting", 0); }
        Task.Run(() =>
        {
            string? failure = null;
            try { act(); }
            catch (Exception e) { failure = (e is AggregateException a ? a.Flatten().InnerExceptions[0] : e).Message; }
            lock (gate) { busy = false; error = failure; }
        });
    }
}
