using System.Diagnostics;

namespace GameTools.Core;

public enum Dlss5State { NotInstalled, Installed, OtherInstall }

// Installs the DLSS 5 package (OptiScaler DLSS-NR build + NGX neural-rendering runtime, e.g. the
// file set DLSS Unlocked puts next to a game) into a game's executable folder, and takes it back out.
//
// The package is a plain folder kept under the GameTools directory. Install copies every file of it
// next to the game exe; a file the game already had is moved into <game>\.gametools_dlss5\backup first.
// A manifest in that folder lists what was copied, backed up and created, so uninstall deletes exactly
// our files and puts the game's own ones back.
public static class Dlss5Loader
{
    public static readonly string PackageDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dlss5", "package");
    const string StateDirName = ".gametools_dlss5";
    const string ManifestName = "manifest.txt";
    public const string IniName = "OptiScaler.ini";
    static readonly string[] RuntimeLeftovers = ["OptiScaler.log", "dlssg_to_fsr3.log"];

    // Installer leftovers that must not be copied into a package.
    static readonly string[] ImportSkip = ["unins000.exe", "unins000.dat", "unins000.msg"];
    // Files whose presence marks a folder as a DLSS 5 / OptiScaler package.
    static readonly string[] PackageMarkers = ["nvngx_dlssnr.dll"];
    static readonly string[] ProxyNames = ["dxgi.dll", "winmm.dll", "version.dll", "dbghelp.dll", "d3d12.dll", "wininet.dll", "winhttp.dll"];

    // ---- Package ---------------------------------------------------------------------------

    public static bool HasPackage => Directory.Exists(PackageDir) && PackageMarkers.All(m => File.Exists(Path.Combine(PackageDir, m))) && ProxyDll(PackageDir) != null;

    // The OptiScaler proxy DLL in a folder (dxgi.dll for DLSS Unlocked), or null.
    static string? ProxyDll(string dir) =>
        ProxyNames.Select(n => Path.Combine(dir, n)).FirstOrDefault(p => File.Exists(p) && IsOptiScaler(p));

    // A raw OptiScaler release ships the DLL as OptiScaler.dll; it is imported as dxgi.dll.
    static string? RawOptiScaler(string dir)
    {
        var p = Path.Combine(dir, "OptiScaler.dll");
        return File.Exists(p) && IsOptiScaler(p) ? p : null;
    }

    static bool IsOptiScaler(string path)
    {
        try { return (FileVersionInfo.GetVersionInfo(path).ProductName ?? "").Contains("OptiScaler", StringComparison.OrdinalIgnoreCase); }
        catch { return false; }
    }

    public static string PackageVersion()
    {
        if (!HasPackage) return "";
        return VersionOf(PackageDir);
    }

    static string VersionOf(string dir)
    {
        var parts = new List<string>();
        var proxy = ProxyDll(dir);
        if (proxy != null) parts.Add("OptiScaler " + FileVersionInfo.GetVersionInfo(proxy).FileVersion);
        var nr = Path.Combine(dir, "nvngx_dlssnr.dll");
        if (File.Exists(nr) && FileVersionInfo.GetVersionInfo(nr).FileVersion is string nv && nv != "")
            parts.Add("DLSS-NR " + nv.Replace(',', '.').Replace(" ", ""));
        return string.Join(" · ", parts);
    }

    // Returns null if `dir` looks like a DLSS 5 install/package, otherwise why not.
    public static string? CheckSource(string dir)
    {
        if (!Directory.Exists(dir)) return "Folder not found.";
        foreach (var m in PackageMarkers)
            if (!File.Exists(Path.Combine(dir, m))) return $"{m} is missing in that folder.";
        if (ProxyDll(dir) == null && RawOptiScaler(dir) == null) return "No OptiScaler DLL (dxgi.dll / winmm.dll / version.dll / OptiScaler.dll) in that folder.";
        return null;
    }

    // Copies a DLSS 5 install (e.g. a game folder DLSS Unlocked was installed into) into the package.
    // Only the package files are taken: the proxy DLL, the nvngx_* runtimes, OptiScaler.ini and the
    // OptiScaler / Licenses folders. Everything else in a game folder is the game's own.
    public static void ImportPackage(string sourceDir, IProgress<string>? progress = null)
    {
        var err = CheckSource(sourceDir);
        if (err != null) throw new InvalidOperationException(err);

        var files = PackageFilesIn(sourceDir).ToList();
        string tmp = PackageDir + ".new";
        if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
        int i = 0;
        foreach (var (rel, as_) in files)
        {
            progress?.Report($"Copying {++i}/{files.Count}: {rel}");
            var dst = Path.Combine(tmp, as_);
            Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
            File.Copy(Path.Combine(sourceDir, rel), dst, true);
        }
        if (Directory.Exists(PackageDir)) Directory.Delete(PackageDir, true);
        Directory.Move(tmp, PackageDir);
    }

    // Package files inside an install folder: (path there, path in the package).
    static IEnumerable<(string Rel, string As)> PackageFilesIn(string dir)
    {
        if (ProxyDll(dir) == null && RawOptiScaler(dir) != null) yield return ("OptiScaler.dll", "dxgi.dll");
        foreach (var f in Directory.GetFiles(dir))
        {
            var name = Path.GetFileName(f);
            if (ImportSkip.Contains(name, StringComparer.OrdinalIgnoreCase)) continue;
            bool take = name.StartsWith("nvngx", StringComparison.OrdinalIgnoreCase)
                || name.Equals(IniName, StringComparison.OrdinalIgnoreCase)
                || (ProxyNames.Contains(name, StringComparer.OrdinalIgnoreCase) && IsOptiScaler(f));
            if (take) yield return (name, name);
        }
        foreach (var sub in new[] { "OptiScaler", "Licenses" })
        {
            var sd = Path.Combine(dir, sub);
            if (!Directory.Exists(sd)) continue;
            foreach (var f in Directory.GetFiles(sd, "*", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(dir, f);
                yield return (rel, rel);
            }
        }
    }

    // ---- Game folder state -----------------------------------------------------------------

    class Manifest
    {
        public string Version = "";
        public List<string> Files = [], Backups = [], Dirs = [];

        public static Manifest? Load(string gameDir)
        {
            var path = Path.Combine(gameDir, StateDirName, ManifestName);
            if (!File.Exists(path)) return null;
            var m = new Manifest();
            foreach (var line in File.ReadAllLines(path))
            {
                int tab = line.IndexOf('\t');
                if (tab < 1) continue;
                string kind = line[..tab], val = line[(tab + 1)..];
                switch (kind)
                {
                    case "V": m.Version = val; break;
                    case "F": m.Files.Add(val); break;
                    case "B": m.Backups.Add(val); break;
                    case "D": m.Dirs.Add(val); break;
                }
            }
            return m;
        }

        public void Save(string gameDir)
        {
            var dir = Path.Combine(gameDir, StateDirName);
            Directory.CreateDirectory(dir);
            var lines = new List<string> { "V\t" + Version };
            lines.AddRange(Files.Select(f => "F\t" + f));
            lines.AddRange(Backups.Select(f => "B\t" + f));
            lines.AddRange(Dirs.Select(f => "D\t" + f));
            File.WriteAllLines(Path.Combine(dir, ManifestName), lines);
        }
    }

    public static Dlss5State GetState(string gameDir, out string version)
    {
        version = "";
        if (string.IsNullOrEmpty(gameDir) || !Directory.Exists(gameDir)) return Dlss5State.NotInstalled;
        var m = Manifest.Load(gameDir);
        if (m != null) { version = m.Version; return Dlss5State.Installed; }
        if (ProxyDll(gameDir) != null || File.Exists(Path.Combine(gameDir, "nvngx_dlssnr.dll")))
        {
            version = VersionOf(gameDir);
            return Dlss5State.OtherInstall;
        }
        return Dlss5State.NotInstalled;
    }

    // Path of the OptiScaler.ini the settings page edits, or null when there is none.
    public static string? IniPath(string gameDir)
    {
        if (string.IsNullOrEmpty(gameDir)) return null;
        var p = Path.Combine(gameDir, IniName);
        return File.Exists(p) ? p : null;
    }

    // Whether the game has an upscaler OptiScaler can take over: OptiScaler does not add one, it hooks
    // the game's own DLSS, FSR 2/3 or XeSS calls (and DLSS 5 runs on that upscaler's output), so a game
    // with none of them gives it nothing to work with. Looks through the whole install folder for their
    // runtimes, skipping files a DLSS 5 install brought along (the OptiScaler folder ships its own copies).
    // An upscaler linked into the exe itself has no DLL and is not seen.
    public record DlssSupport(bool Supported, bool HasDlss, string Detail);

    static readonly Dictionary<string, DlssSupport> dlssCache = new(StringComparer.OrdinalIgnoreCase);

    // Drops the cached answer, e.g. after the game's DLSS files were swapped.
    public static void ForgetDlss(string exePath) { lock (dlssCache) dlssCache.Remove(exePath); }

    static string? UpscalerOf(string fileName)
    {
        var n = fileName.ToLowerInvariant();
        if (n == "nvngx_dlss.dll") return "DLSS";
        if (n == "sl.dlss.dll") return "DLSS (Streamline)";
        if (n.StartsWith("ffx_fsr2")) return "FSR 2";
        if (n.StartsWith("ffx_fsr3") || n.StartsWith("ffx_frameinterpolation")) return "FSR 3";
        if (n.StartsWith("amd_fidelityfx_dx12") || n.StartsWith("amd_fidelityfx_upscaler") || n.StartsWith("amd_fidelityfx_vk")) return "FSR 3.1+";
        if (n == "libxess.dll" || n == "libxess_dx11.dll") return "XeSS";
        return null;
    }

    public static DlssSupport DetectDlss(string exePath)
    {
        lock (dlssCache) if (dlssCache.TryGetValue(exePath, out var c)) return c;

        string root = GameLocator.GameRoot(exePath);
        var opts = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 10 };
        var found = new List<string>();      // upscaler names, in the order DLSS, FSR, XeSS
        string? dlssDll = null;
        try
        {
            foreach (var f in Directory.EnumerateFiles(root, "*.dll", opts))
            {
                if (f.Contains(@"\OptiScaler\", StringComparison.OrdinalIgnoreCase) || f.Contains(StateDirName, StringComparison.OrdinalIgnoreCase)) continue;
                var kind = UpscalerOf(Path.GetFileName(f));
                if (kind == null) continue;
                if (kind == "DLSS") dlssDll ??= f;
                if (!found.Contains(kind)) found.Add(kind);
            }
        }
        catch (Exception ex) { Debug.WriteLine("DetectDlss: " + ex.Message); }

        bool hasDlss = found.Any(k => k.StartsWith("DLSS"));
        var parts = new List<string>();
        foreach (var k in found.OrderBy(k => k.StartsWith("DLSS") ? 0 : k.StartsWith("FSR") ? 1 : 2))
        {
            if (k == "DLSS" && dlssDll != null)
            {
                string v = "";
                try { v = FileVersionInfo.GetVersionInfo(dlssDll).FileVersion?.Replace(',', '.').Replace(" ", "") ?? ""; } catch { }
                parts.Add(v != "" ? "DLSS " + v : "DLSS");
            }
            else parts.Add(k);
        }
        // "FSR 3" and "FSR 3.1+" both found: keep the newer only.
        if (parts.Contains("FSR 3.1+")) parts.Remove("FSR 3");

        var result = parts.Count > 0
            ? new DlssSupport(true, hasDlss, string.Join(" · ", parts))
            : new DlssSupport(false, false, "No DLSS, FSR 2/3 or XeSS in the game files");

        lock (dlssCache) dlssCache[exePath] = result;
        return result;
    }

    // Anti-cheat folders/files in the game folder or up to three levels above it.
    public static string? DetectAntiCheat(string gameDir)
    {
        string[] dirs = ["EasyAntiCheat", "EasyAntiCheat_EOS", "BattlEye", "BattlEye_EOS"];
        string[] files = ["start_protected_game.exe", "BEService_x64.exe", "EasyAntiCheat_EOS_Setup.exe", "vgc.exe", "faceit.exe"];
        var d = new DirectoryInfo(gameDir);
        for (int i = 0; i < 4 && d != null; i++, d = d.Parent)
        {
            foreach (var n in dirs) if (Directory.Exists(Path.Combine(d.FullName, n))) return n.Split('_')[0];
            foreach (var n in files) if (File.Exists(Path.Combine(d.FullName, n))) return Path.GetFileNameWithoutExtension(n);
        }
        return null;
    }

    // ---- Install / uninstall ---------------------------------------------------------------

    // Copies the package next to the game exe. Reinstalling over our own install keeps the game's
    // current OptiScaler.ini (the user's settings).
    public static void Install(string gameDir, IProgress<string>? progress = null)
    {
        if (!HasPackage) throw new InvalidOperationException("No DLSS 5 package imported yet.");
        if (!Directory.Exists(gameDir)) throw new DirectoryNotFoundException(gameDir);

        string? keptIni = null;
        if (Manifest.Load(gameDir) != null)
        {
            var ini = Path.Combine(gameDir, IniName);
            if (File.Exists(ini)) keptIni = File.ReadAllText(ini);
            progress?.Report("Removing the previous install...");
            Uninstall(gameDir);
        }

        var m = new Manifest { Version = PackageVersion() };
        string backupRoot = Path.Combine(gameDir, StateDirName, "backup");
        var files = Directory.GetFiles(PackageDir, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(PackageDir, f)).ToList();

        try
        {
            int i = 0;
            foreach (var rel in files)
            {
                progress?.Report($"Copying {++i}/{files.Count}: {rel}");
                var dst = Path.Combine(gameDir, rel);
                var parent = Path.GetDirectoryName(dst)!;
                CreateDirs(gameDir, parent, m);
                if (File.Exists(dst))
                {
                    var bak = Path.Combine(backupRoot, rel);
                    Directory.CreateDirectory(Path.GetDirectoryName(bak)!);
                    File.Move(dst, bak, true);
                    m.Backups.Add(rel);
                }
                File.Copy(Path.Combine(PackageDir, rel), dst, false);
                m.Files.Add(rel);
            }
            if (keptIni != null) File.WriteAllText(Path.Combine(gameDir, IniName), keptIni);
            m.Save(gameDir);
        }
        catch
        {
            // Leave the folder as it was: save what we did so far, then roll it back.
            try { m.Save(gameDir); Uninstall(gameDir); } catch (Exception ex) { Debug.WriteLine("DLSS5 rollback: " + ex.Message); }
            throw;
        }
    }

    static void CreateDirs(string gameDir, string dir, Manifest m)
    {
        var missing = new Stack<string>();
        for (var d = dir; !Directory.Exists(d) && d.Length > gameDir.Length; d = Path.GetDirectoryName(d)!)
            missing.Push(d);
        foreach (var d in missing)
        {
            Directory.CreateDirectory(d);
            m.Dirs.Add(Path.GetRelativePath(gameDir, d));
        }
    }

    // Deletes our files, puts the game's backed-up files back and removes the folders we created.
    public static void Uninstall(string gameDir, IProgress<string>? progress = null)
    {
        var m = Manifest.Load(gameDir) ?? throw new InvalidOperationException("DLSS 5 was not installed by GameTools in this folder.");
        string stateDir = Path.Combine(gameDir, StateDirName);
        string backupRoot = Path.Combine(stateDir, "backup");
        var errors = new List<string>();

        foreach (var rel in m.Files)
        {
            progress?.Report("Removing " + rel);
            try { var p = Path.Combine(gameDir, rel); if (File.Exists(p)) File.Delete(p); }
            catch (Exception ex) { errors.Add($"{rel}: {ex.Message}"); }
        }
        foreach (var rel in m.Backups)
        {
            progress?.Report("Restoring " + rel);
            try
            {
                var bak = Path.Combine(backupRoot, rel);
                var dst = Path.Combine(gameDir, rel);
                if (!File.Exists(bak)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
                File.Move(bak, dst, true);
            }
            catch (Exception ex) { errors.Add($"{rel}: {ex.Message}"); }
        }
        // Deepest first; logs and caches OptiScaler wrote into our folders go with them.
        foreach (var rel in m.Dirs.OrderByDescending(d => d.Length))
        {
            try { var p = Path.Combine(gameDir, rel); if (Directory.Exists(p)) Directory.Delete(p, true); }
            catch (Exception ex) { errors.Add($"{rel}: {ex.Message}"); }
        }
        // Files OptiScaler writes next to the game while it runs; not in the manifest, but ours all the same.
        foreach (var name in RuntimeLeftovers)
        {
            var p = Path.Combine(gameDir, name);
            if (File.Exists(p) && !m.Backups.Contains(name, StringComparer.OrdinalIgnoreCase))
                try { File.Delete(p); } catch (Exception ex) { errors.Add($"{name}: {ex.Message}"); }
        }

        if (errors.Count > 0)
            throw new IOException("Some files could not be removed (is the game still running?):\n" + string.Join("\n", errors.Take(8)));
        Directory.Delete(stateDir, true);
    }
}
