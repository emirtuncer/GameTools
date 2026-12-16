using System.Diagnostics;

namespace GameTools.Core;

// Swaps a game's own DLSS runtimes (super resolution, ray reconstruction, frame generation) for the
// newer ones that ship in the DLSS 5 package (OptiScaler\streamline), and puts the originals back.
// Each replaced file keeps its original beside it as "<name>.gametools-original".
public static class DlssUpdater
{
    public static readonly string[] Names = ["nvngx_dlss.dll", "nvngx_dlssd.dll", "nvngx_dlssg.dll"];
    const string BackupSuffix = ".gametools-original";

    public record GameDll(string Path, string Name, Version Current, Version? Available, Version? Original)
    {
        public bool Updated => Original != null;
        public bool CanUpdate => Available != null && Available > Current;
    }

    public static string? PackageFile(string name)
    {
        var p = System.IO.Path.Combine(Dlss5Loader.PackageDir, "OptiScaler", "streamline", name);
        return File.Exists(p) ? p : null;
    }

    public static Version? VersionOf(string path)
    {
        try
        {
            var v = FileVersionInfo.GetVersionInfo(path);
            return new Version(v.FileMajorPart, v.FileMinorPart, v.FileBuildPart, v.FilePrivatePart);
        }
        catch { return null; }
    }

    public static string Short(Version v) => v.Revision > 0 ? v.ToString() : v.ToString(3);

    // The game's own DLSS DLLs anywhere in its install folder (not the copies a DLSS 5 install brought).
    public static List<GameDll> Scan(string exePath)
    {
        var result = new List<GameDll>();
        string root = GameLocator.GameRoot(exePath);
        var opts = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 10 };
        IEnumerable<string> files;
        try { files = Directory.EnumerateFiles(root, "nvngx_dlss*.dll", opts).ToList(); }
        catch { return result; }

        foreach (var f in files)
        {
            if (f.Contains(@"\OptiScaler\", StringComparison.OrdinalIgnoreCase) || f.Contains(".gametools_dlss5", StringComparison.OrdinalIgnoreCase)) continue;
            var name = System.IO.Path.GetFileName(f);
            if (!Names.Contains(name, StringComparer.OrdinalIgnoreCase)) continue;
            var cur = VersionOf(f);
            if (cur == null) continue;

            Version? orig = null;
            var bak = f + BackupSuffix;
            if (File.Exists(bak))
            {
                orig = VersionOf(bak);
                // A store "verify files" put the original back: the backup is stale.
                if (orig != null && orig == cur) { TryDelete(bak); orig = null; }
            }
            var pkg = PackageFile(name);
            result.Add(new GameDll(f, name, cur, pkg != null ? VersionOf(pkg) : null, orig));
        }
        return result;
    }

    public static void Update(IEnumerable<GameDll> dlls, IProgress<string>? progress = null)
    {
        foreach (var d in dlls.Where(d => d.CanUpdate))
        {
            var src = PackageFile(d.Name) ?? throw new FileNotFoundException("Package has no " + d.Name);
            progress?.Report($"{d.Name} {Short(d.Current)} -> {Short(d.Available!)}");
            var bak = d.Path + BackupSuffix;
            if (!File.Exists(bak)) File.Copy(d.Path, bak);
            File.Copy(src, d.Path, true);
        }
    }

    public static void Restore(IEnumerable<GameDll> dlls, IProgress<string>? progress = null)
    {
        foreach (var d in dlls.Where(d => d.Updated))
        {
            progress?.Report($"Restoring {d.Name} {Short(d.Original!)}");
            File.Move(d.Path + BackupSuffix, d.Path, true);
        }
    }

    static void TryDelete(string p) { try { File.Delete(p); } catch { } }
}
