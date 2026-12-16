using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace GameTools.Core;

// Finds a game's executable on disk while the game is not running, by its file name (the profile
// key), in the Steam, Epic and GOG libraries and in X:\Games style folders on every drive.
public static class GameLocator
{
    static List<string>? roots;
    static readonly Dictionary<string, string?> cache = new(StringComparer.OrdinalIgnoreCase);
    static readonly object gate = new();

    static Dictionary<string, List<string>>? index;
    static DateTime indexBuilt;

    // All .exe files under the library roots, by file name. Built once (a few seconds), then reused;
    // a name that is not in it triggers one rebuild in case the game was installed since.
    static Dictionary<string, List<string>> BuildIndex()
    {
        var idx = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var opts = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 7 };
        foreach (var root in Roots())
        {
            try
            {
                foreach (var f in Directory.EnumerateFiles(root, "*.exe", opts))
                {
                    var n = Path.GetFileName(f);
                    if (!idx.TryGetValue(n, out var l)) idx[n] = l = [];
                    l.Add(f);
                }
            }
            catch { }
        }
        return idx;
    }

    public static string? Find(string exeName)
    {
        lock (gate)
        {
            bool stale = DateTime.UtcNow - indexBuilt > TimeSpan.FromMinutes(5);
            if (cache.TryGetValue(exeName, out var hit) && (hit != null ? File.Exists(hit) : !stale)) return hit;
            // A miss with an index older than a few minutes rescans once: the game may have been installed since.
            if (index == null || (stale && !index.ContainsKey(exeName)))
            {
                index = BuildIndex();
                indexBuilt = DateTime.UtcNow;
            }
            index.TryGetValue(exeName, out var found);
            // Prefer the real binary folder (Unreal's Binaries\Win64) over a launcher stub.
            string? best = (found ?? [])
                .Where(File.Exists)
                .OrderByDescending(p => Regex.IsMatch(p, @"\\(Win64|x64|Binaries)\\", RegexOptions.IgnoreCase))
                .ThenBy(p => p.Length)
                .FirstOrDefault();
            cache[exeName] = best;
            return best;
        }
    }

    // The game's install folder: the folder right under the library root that holds the exe
    // (e.g. ...\steamapps\common\Frostpunk2 for ...\Frostpunk2\Frostpunk2\Binaries\Win64\x.exe).
    // Outside a known library, up to two levels above the exe folder.
    public static string GameRoot(string exePath)
    {
        var exeDir = Path.GetDirectoryName(exePath)!;
        foreach (var root in Roots())
        {
            var rel = Path.GetRelativePath(root, exeDir);
            if (rel.StartsWith("..") || Path.IsPathRooted(rel) || rel == ".") continue;
            return Path.Combine(root, rel.Split(Path.DirectorySeparatorChar)[0]);
        }
        var d = new DirectoryInfo(exeDir);
        for (int i = 0; i < 2 && d.Parent?.Parent != null; i++) d = d.Parent; // never climb to a drive root
        return d.FullName;
    }

    static List<string> Roots()
    {
        lock (gate) if (roots != null) return roots;
        var list = new List<string>();
        void Add(string? p)
        {
            if (string.IsNullOrWhiteSpace(p)) return;
            try
            {
                p = Path.GetFullPath(p.Replace('/', '\\'));
                if (Directory.Exists(p) && !list.Contains(p, StringComparer.OrdinalIgnoreCase)) list.Add(p);
            }
            catch { }
        }

        // Steam: every library in libraryfolders.vdf.
        try
        {
            var steam = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string;
            if (steam != null)
            {
                var vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
                Add(Path.Combine(steam, "steamapps", "common"));
                if (File.Exists(vdf))
                    foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s*\"([^\"]+)\""))
                        Add(Path.Combine(m.Groups[1].Value.Replace(@"\\", @"\"), "steamapps", "common"));
            }
        }
        catch { }

        // Epic: InstallLocation of each manifest; its parent is the library folder.
        try
        {
            var dir = @"C:\ProgramData\Epic\EpicGamesLauncher\Data\Manifests";
            if (Directory.Exists(dir))
                foreach (var f in Directory.GetFiles(dir, "*.item"))
                {
                    var m = Regex.Match(File.ReadAllText(f), "\"InstallLocation\"\\s*:\\s*\"([^\"]+)\"");
                    if (m.Success) Add(Path.GetDirectoryName(m.Groups[1].Value.Replace(@"\\", @"\").TrimEnd('\\')));
                }
        }
        catch { }

        // GOG: each game's path in the registry; its parent is the library folder.
        try
        {
            using var gog = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\GOG.com\Games");
            if (gog != null)
                foreach (var id in gog.GetSubKeyNames())
                {
                    using var k = gog.OpenSubKey(id);
                    if (k?.GetValue("path") is string p) Add(Path.GetDirectoryName(p.TrimEnd('\\')));
                }
        }
        catch { }

        // Common hand-made folders on every fixed drive.
        foreach (var d in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady))
            foreach (var n in new[] { "Games", "Epic Games", "GOG Games", "XboxGames", @"Program Files\Epic Games" })
                Add(Path.Combine(d.RootDirectory.FullName, n));

        lock (gate) roots = list;
        return list;
    }
}
