using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace MpFaceCreator;

/// <summary>Finds the GTA V (Legacy) folder from Rockstar's, Steam's and Epic's own records.</summary>
public static class GameLocator
{
    public static string? Find() => Candidates().FirstOrDefault(GameExtractor.IsGameFolder);

    static IEnumerable<string> Candidates()
    {
        if (!OperatingSystem.IsWindows()) yield break;
        foreach (var key in new[] { @"SOFTWARE\WOW6432Node\Rockstar Games\Grand Theft Auto V", @"SOFTWARE\WOW6432Node\Rockstar Games\GTAV", @"SOFTWARE\Rockstar Games\Grand Theft Auto V" })
            foreach (var value in new[] { "InstallFolder", "InstallFolderSteam", "InstallFolderEpic" })
                if (Registry.GetValue($@"HKEY_LOCAL_MACHINE\{key}", value, null) is string dir)
                {
                    yield return dir;
                    if (Path.GetDirectoryName(dir.TrimEnd('\\')) is { } parent) yield return parent;   // Steam's value points at a GTAV subfolder
                }
        if (Registry.GetValue(@"HKEY_CURRENT_USER\SOFTWARE\Valve\Steam", "SteamPath", null) is string steam)
        {
            var libraries = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
            if (File.Exists(libraries))
                foreach (Match m in Regex.Matches(File.ReadAllText(libraries), "\"path\"\\s+\"([^\"]+)\""))
                    yield return Path.Combine(m.Groups[1].Value.Replace(@"\\", @"\"), "steamapps", "common", "Grand Theft Auto V");
        }
    }
}
