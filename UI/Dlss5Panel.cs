using GameTools.Core;
using GameTools.Data;

namespace GameTools.UI;

// "DLSS 5" section of a game's detail card: where the game lives, whether DLSS 5 is in its folder,
// and Install / Uninstall / Settings. The work itself is done by Dlss5Loader.
public class Dlss5Panel : Panel
{
    // Raised when the panel changed the profile (the exe path), so the owner saves it.
    public event Action? ProfileChanged;

    readonly Label lblState, lblDlss, lblFolder, lblPackage, lblWarn, lblProgress;
    readonly ModernButton btnInstall, btnUninstall, btnSettings, btnOpen, btnPickExe, btnImport, btnDlssUpdate;
    readonly ToolTip tips = new();
    string? exe;
    GameProfile? profile;
    bool running, busy, locating, checkingDlss;
    // DLSS support of the exe in dlssFor, once checked.
    Dlss5Loader.DlssSupport? dlss;
    List<DlssUpdater.GameDll> dlssDlls = [];
    string? dlssFor;

    public Dlss5Panel()
    {
        lblState = new Label { Font = Theme.BodySemibold, Height = 26, Dock = DockStyle.Top, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
        lblDlss = new Label { Font = Theme.Caption, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
        btnDlssUpdate = new ModernButton { Kind = ButtonKind.Ghost, Glyph = Theme.GlyphDownload, Width = 190, Height = 30, Dock = DockStyle.Right, Visible = false };
        var dlssRow = new Panel { Height = 32 };
        dlssRow.Controls.Add(lblDlss);
        dlssRow.Controls.Add(btnDlssUpdate);
        lblFolder = new Label { Font = Theme.Caption, ForeColor = Theme.Dim, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
        btnPickExe = new ModernButton { Kind = ButtonKind.Ghost, Glyph = Theme.GlyphFolder, Text = "Pick exe", Width = 110, Dock = DockStyle.Right, Height = 30 };
        var folderRow = new Panel { Height = 32 };
        folderRow.Controls.Add(lblFolder);
        folderRow.Controls.Add(btnPickExe);

        btnInstall = new ModernButton { Kind = ButtonKind.Accent, Glyph = Theme.GlyphDownload, Text = "Install", Width = 130, Dock = DockStyle.Left };
        btnUninstall = new ModernButton { Glyph = Theme.GlyphDelete, Text = "Uninstall", Width = 130, Dock = DockStyle.Left };
        btnSettings = new ModernButton { Glyph = Theme.GlyphSliders, Text = "Settings", Width = 120, Dock = DockStyle.Left };
        btnOpen = new ModernButton { Kind = ButtonKind.Ghost, Glyph = Theme.GlyphFolder, Width = 38, Dock = DockStyle.Left };
        var buttons = new Panel { Height = 38 };
        foreach (var c in new Control[] { btnOpen, Gap(), btnSettings, Gap(), btnUninstall, Gap(), btnInstall }) buttons.Controls.Add(c);

        lblWarn = new Label { Font = Theme.Caption, ForeColor = Theme.Orange, Height = 0, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
        lblProgress = new Label { Font = Theme.Caption, ForeColor = Theme.Subtext, Height = 22, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };

        lblPackage = new Label { Font = Theme.Caption, ForeColor = Theme.Dim, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
        btnImport = new ModernButton { Kind = ButtonKind.Ghost, Text = "Import package", Width = 140, Dock = DockStyle.Right, Height = 30 };
        var pkgRow = new Panel { Height = 32 };
        pkgRow.Controls.Add(lblPackage);
        pkgRow.Controls.Add(btnImport);

        var rows = new Control[] { Stacking.Section("DLSS 5"), lblState, dlssRow, folderRow, Stacking.Spacer(6), buttons, lblWarn, lblProgress, pkgRow };
        Stacking.Stack(this, rows);
        Height = rows.Sum(r => r.Height) + 40; // room for the warning line

        tips.SetToolTip(btnInstall, "Copy the DLSS 5 package next to the game exe (the game's own files are backed up)");
        tips.SetToolTip(btnUninstall, "Remove DLSS 5 and put the game's original files back");
        tips.SetToolTip(btnSettings, "Edit this game's DLSS 5 / OptiScaler settings");
        tips.SetToolTip(btnOpen, "Open the game folder");
        tips.SetToolTip(btnPickExe, "Choose the game's executable by hand");
        tips.SetToolTip(btnImport, "Take the DLSS 5 files from a folder they were installed into (e.g. by DLSS Unlocked)");

        btnInstall.Click += (_, _) => Install();
        btnUninstall.Click += (_, _) => Uninstall();
        btnSettings.Click += (_, _) => OpenSettings();
        btnOpen.Click += (_, _) => { if (GameDir is string d) System.Diagnostics.Process.Start("explorer.exe", $"\"{d}\""); };
        btnPickExe.Click += (_, _) => PickExe();
        btnImport.Click += (_, _) => ImportPackage(null);
        btnDlssUpdate.Click += (_, _) => UpdateOrRestoreDlss();
    }

    static Panel Gap() => new() { Width = 10, Dock = DockStyle.Left };

    string? GameDir => profile != null && profile.ExePath != "" ? Path.GetDirectoryName(profile.ExePath) : null;

    public void Bind(string exe, GameProfile p, bool running)
    {
        this.exe = exe;
        profile = p;
        this.running = running;
        if (!busy) lblProgress.Text = "";
        Refresh2();
        if (p.ExePath == "" || !File.Exists(p.ExePath)) Locate(exe, p);
        else CheckDlss();
    }

    // Looks for the game's own DLSS in the background (once per exe path; the loader caches it).
    async void CheckDlss()
    {
        var path = profile?.ExePath;
        if (string.IsNullOrEmpty(path) || !File.Exists(path) || dlssFor == path || checkingDlss) return;
        checkingDlss = true;
        Refresh2();
        try
        {
            var (result, dlls) = await Task.Run(() => (Dlss5Loader.DetectDlss(path), DlssUpdater.Scan(path)));
            dlss = result;
            dlssDlls = dlls;
            dlssFor = path;
        }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine("CheckDlss: " + ex.Message); }
        finally
        {
            checkingDlss = false;
            Refresh2();
            // The selection may have moved on while this ran.
            if (profile?.ExePath != path) CheckDlss();
        }
    }

    Dlss5Loader.DlssSupport? CurrentDlss => profile != null && dlssFor == profile.ExePath ? dlss : null;

    // Looks for the exe in the game libraries in the background and remembers it on the profile.
    async void Locate(string exeName, GameProfile p)
    {
        if (locating) return;
        locating = true;
        Refresh2();
        try
        {
            var path = await Task.Run(() => GameLocator.Find(exeName));
            if (path != null && (p.ExePath == "" || !File.Exists(p.ExePath)))
            {
                p.ExePath = path;
                ProfileChanged?.Invoke();
            }
        }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine("Locate: " + ex.Message); }
        finally
        {
            locating = false;
            if (ReferenceEquals(profile, p)) { Refresh2(); CheckDlss(); }
        }
    }

    public void SetRunning(bool running)
    {
        if (this.running == running) return;
        this.running = running;
        Refresh2();
    }

    public void Refresh2()
    {
        if (profile == null) return;
        var dir = GameDir;
        bool known = dir != null && Directory.Exists(dir);
        string ver = "";
        var state = known ? Dlss5Loader.GetState(dir!, out ver) : Dlss5State.NotInstalled;

        lblFolder.Text = known ? dir : profile.ExePath != "" ? "Folder not found: " + dir : locating ? $"Searching the game libraries for {exe}..." : "Not found in Steam / Epic / GOG / Games folders: start the game once, or pick its exe.";
        (lblState.Text, lblState.ForeColor) = state switch
        {
            Dlss5State.Installed => ("● Installed" + (ver != "" ? "  ·  " + ver : ""), Theme.Green),
            Dlss5State.OtherInstall => ("● Installed by another tool" + (ver != "" ? "  ·  " + ver : ""), Theme.Yellow),
            _ => ("○ Not installed", Theme.Dim),
        };

        var ds = CurrentDlss;
        (lblDlss.Text, lblDlss.ForeColor) =
            !known ? ("", Theme.Dim)
            : checkingDlss || ds == null ? ("Checking the game's upscalers (DLSS / FSR / XeSS)...", Theme.Dim)
            : ds.Supported ? ("✓ Upscaler for OptiScaler:  " + DlssVersionText(ds), Theme.Green)
            : ("✗ " + ds.Detail + ": OptiScaler / DLSS 5 needs one of them", Theme.Orange);

        string? ac = known ? Dlss5Loader.DetectAntiCheat(dir!) : null;
        var warn = new List<string>();
        if (ac != null) warn.Add($"⚠ {ac} anti-cheat found: do not use DLSS 5 / OptiScaler online, it can get the account banned.");
        if (running && known) warn.Add("Close the game to install or uninstall.");
        lblWarn.Text = string.Join("   ", warn);
        lblWarn.Height = warn.Count > 0 ? 24 : 0;

        bool pkg = Dlss5Loader.HasPackage;
        lblPackage.Text = pkg ? "Package: " + Dlss5Loader.PackageVersion() : "No package imported yet: import the DLSS 5 files once.";
        lblPackage.ForeColor = pkg ? Theme.Dim : Theme.Yellow;
        btnImport.Text = state == Dlss5State.OtherInstall && !pkg ? "Import from game" : "Import package";

        btnInstall.Text = state == Dlss5State.Installed ? "Reinstall" : "Install";
        btnInstall.Enabled = !busy && known && !running;
        btnUninstall.Enabled = !busy && !running && state != Dlss5State.NotInstalled;
        btnSettings.Enabled = !busy && known && Dlss5Loader.IniPath(dir!) != null;
        btnOpen.Enabled = known;
        btnPickExe.Enabled = btnImport.Enabled = !busy;

        // Update / restore the game's own DLSS runtimes.
        var dlls = ds != null && known ? dlssDlls : [];
        bool updated = dlls.Any(d => d.Updated);
        var newest = dlls.Where(d => d.CanUpdate).Select(d => d.Available!).DefaultIfEmpty().Max();
        btnDlssUpdate.Visible = updated || newest != null;
        btnDlssUpdate.Text = updated ? "Restore DLSS" : newest != null ? "Update DLSS → " + DlssUpdater.Short(newest) : "";
        btnDlssUpdate.Glyph = updated ? Theme.GlyphUndo : Theme.GlyphDownload;
        btnDlssUpdate.Enabled = !busy && !running;
        tips.SetToolTip(btnDlssUpdate, updated
            ? "Put the game's original DLSS files back"
            : "Replace the game's DLSS files with the newer ones from the DLSS 5 package (originals are kept)");

        // Path learned elsewhere (e.g. while the game ran): check its DLSS too.
        if (known && !checkingDlss && dlssFor != profile.ExePath) CheckDlss();
    }

    // "DLSS 2.2.10 · FSR 2" or "DLSS 310.9.16 (updated from 2.2.10) · FSR 2": the DLSS part from the
    // update scan (it knows about swapped files), the other upscalers from the loader's answer.
    string DlssVersionText(Dlss5Loader.DlssSupport ds)
    {
        var main = dlssDlls.FirstOrDefault(d => d.Name.Equals("nvngx_dlss.dll", StringComparison.OrdinalIgnoreCase));
        if (main == null) return ds.Detail;
        string t = "DLSS " + DlssUpdater.Short(main.Current);
        if (main.Original != null) t += $" (updated from {DlssUpdater.Short(main.Original)})";
        else if (main.CanUpdate) t += ", newer available";
        var others = ds.Detail.Split(" · ").Where(p => !p.StartsWith("DLSS"));
        return string.Join(" · ", others.Prepend(t));
    }

    async void UpdateOrRestoreDlss()
    {
        var path = profile?.ExePath;
        if (string.IsNullOrEmpty(path)) return;
        var dlls = dlssDlls.ToList();
        bool restore = dlls.Any(d => d.Updated);
        string list = string.Join("\n", (restore ? dlls.Where(d => d.Updated) : dlls.Where(d => d.CanUpdate))
            .Select(d => restore
                ? $"  {d.Name}: {DlssUpdater.Short(d.Current)} → {DlssUpdater.Short(d.Original!)}"
                : $"  {d.Name}: {DlssUpdater.Short(d.Current)} → {DlssUpdater.Short(d.Available!)}"));
        string q = restore
            ? "Put the game's original DLSS files back?\n\n" + list
            : "Replace the game's DLSS files with the newer ones from the package?\n\n" + list +
              "\n\nThe originals are kept and Restore DLSS puts them back. A store \"verify files\" also restores them." +
              "\nDon't do this in online games with anti-cheat.";
        if (Ask(q) != DialogResult.Yes) return;

        bool ok = await Run(restore ? "Restoring DLSS" : "Updating DLSS",
            p => { if (restore) DlssUpdater.Restore(dlls, p); else DlssUpdater.Update(dlls, p); });
        Dlss5Loader.ForgetDlss(path);
        dlssFor = null;
        CheckDlss();
        if (ok) lblProgress.Text = restore ? "Original DLSS restored." : "DLSS updated.";
    }

    void PickExe()
    {
        if (profile == null) return;
        using var dlg = new OpenFileDialog
        {
            Title = $"Select {exe}",
            Filter = "Game executable|*.exe",
            FileName = exe ?? "",
            InitialDirectory = GameDir is string d && Directory.Exists(d) ? d : ""
        };
        if (dlg.ShowDialog(FindForm()) != DialogResult.OK) return;
        if (exe != null && !string.Equals(Path.GetFileName(dlg.FileName), exe, StringComparison.OrdinalIgnoreCase)
            && Ask($"The profile is for {exe}, but you picked {Path.GetFileName(dlg.FileName)}. Use it anyway?\n\n" +
                   "Pick the exe that actually runs the game (for Unreal games the one in Binaries\\Win64).") != DialogResult.Yes) return;
        profile.ExePath = dlg.FileName;
        ProfileChanged?.Invoke();
        Refresh2();
        CheckDlss();
    }

    async void ImportPackage(string? source)
    {
        var dir = GameDir;
        if (source == null && dir != null && Dlss5Loader.GetState(dir, out _) == Dlss5State.OtherInstall && !Dlss5Loader.HasPackage)
            source = dir;
        if (source == null)
        {
            using var dlg = new FolderBrowserDialog
            {
                Description = "Folder that has the DLSS 5 files (dxgi.dll, nvngx_dlssnr.dll, OptiScaler\\): e.g. a game folder DLSS Unlocked was installed into",
                UseDescriptionForTitle = true
            };
            if (dlg.ShowDialog(FindForm()) != DialogResult.OK) return;
            source = dlg.SelectedPath;
        }
        if (Dlss5Loader.CheckSource(source) is string err) { Error("This folder is not a DLSS 5 install:\n" + err); return; }
        if (Dlss5Loader.HasPackage && Ask($"Replace the current package ({Dlss5Loader.PackageVersion()}) with the files from\n{source}?") != DialogResult.Yes) return;

        await Run("Importing package", p => Dlss5Loader.ImportPackage(source, p));
    }

    async void Install()
    {
        var dir = GameDir;
        if (dir == null || profile == null) return;
        if (!Dlss5Loader.HasPackage)
        {
            if (Ask("No DLSS 5 package yet. Import one now?") != DialogResult.Yes) return;
            ImportPackage(null);
            return;
        }
        if (checkingDlss) { lblProgress.Text = "Still checking the game's upscalers, try again in a moment."; return; }
        if (CurrentDlss is { Supported: false } ds &&
            Ask($"{ds.Detail}.\n\nOptiScaler (and DLSS 5 with it) takes over the game's own DLSS, FSR 2/3 or XeSS, so it will most likely do nothing in this game.\n" +
                "(An upscaler built into the game exe is not visible to this check.)\n\nInstall anyway?", MessageBoxIcon.Warning) != DialogResult.Yes) return;
        var state = Dlss5Loader.GetState(dir, out var other);
        if (state == Dlss5State.OtherInstall &&
            Ask($"This folder already has DLSS 5 / OptiScaler from another tool ({other}).\n\n" +
                "GameTools will move those files into its backup and put them back on uninstall. Continue?") != DialogResult.Yes) return;
        if (Dlss5Loader.DetectAntiCheat(dir) is string ac &&
            Ask($"{ac} anti-cheat was found for this game. Injecting DLSS 5 / OptiScaler into it can get your account banned in online modes.\n\nInstall anyway?", MessageBoxIcon.Warning) != DialogResult.Yes) return;

        if (await Run("Installing", p => Dlss5Loader.Install(dir, p)))
            lblProgress.Text = "Installed. Start the game; the OptiScaler overlay opens with Insert.";
    }

    async void Uninstall()
    {
        var dir = GameDir;
        if (dir == null) return;
        var state = Dlss5Loader.GetState(dir, out _);
        if (state == Dlss5State.OtherInstall)
        {
            var uninstaller = Path.Combine(dir, "unins000.exe");
            if (File.Exists(uninstaller))
            {
                if (Ask("This install was not made by GameTools. Run its own uninstaller?") == DialogResult.Yes)
                    try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(uninstaller) { UseShellExecute = true }); }
                    catch (Exception ex) { Error(ex.Message); }
            }
            else Error("This install was not made by GameTools and has no uninstaller. Remove its files by hand, or install over it with GameTools first.");
            return;
        }
        if (Ask("Remove DLSS 5 from this game and restore its original files?") != DialogResult.Yes) return;
        if (await Run("Uninstalling", p => Dlss5Loader.Uninstall(dir, p)))
            lblProgress.Text = "Removed.";
    }

    void OpenSettings()
    {
        var dir = GameDir;
        if (dir == null || Dlss5Loader.IniPath(dir) is not string ini) return;
        using var f = new Dlss5SettingsForm(DisplayText.DisplayName(exe ?? ""), ini, running);
        f.ShowDialog(FindForm());
    }

    // Runs a long file operation off the UI thread, streaming its progress into the panel.
    async Task<bool> Run(string what, Action<IProgress<string>> work)
    {
        busy = true;
        Refresh2();
        lblProgress.ForeColor = Theme.Subtext;
        bool done = false;
        var progress = new Progress<string>(s => { if (!done) lblProgress.Text = what + ": " + s; });
        try
        {
            await Task.Run(() => work(progress));
            return true;
        }
        catch (Exception ex)
        {
            lblProgress.Text = what + " failed.";
            lblProgress.ForeColor = Theme.Red;
            Error(ex.Message);
            return false;
        }
        finally
        {
            done = true;
            busy = false;
            Refresh2();
        }
    }

    DialogResult Ask(string text, MessageBoxIcon icon = MessageBoxIcon.Question) =>
        MessageBox.Show(FindForm(), text, "DLSS 5", MessageBoxButtons.YesNo, icon, MessageBoxDefaultButton.Button2);

    void Error(string text) => MessageBox.Show(FindForm(), text, "DLSS 5", MessageBoxButtons.OK, MessageBoxIcon.Error);
}
