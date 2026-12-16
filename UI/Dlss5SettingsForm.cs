using GameTools.Core;
using GameTools.Data;

namespace GameTools.UI;

// Separate page for a game's OptiScaler.ini (the DLSS 5 settings). Every key in the file is shown,
// grouped by section, with its comment block as help text and the values the comments mention as
// dropdown choices; any other value can still be typed. "Quick" collects the settings that matter most.
public class Dlss5SettingsForm : Form
{
    // Most-used settings, shown first. Keys missing from a game's ini are simply skipped.
    static readonly (string Section, string Key)[] QuickKeys =
    [
        ("Upscalers", "Dx12Upscaler"), ("Upscalers", "Dx11Upscaler"), ("Upscalers", "VulkanUpscaler"),
        ("FrameGen", "Enabled"), ("FrameGen", "FGInput"), ("FrameGen", "FGOutput"),
        ("UpscaleRatio", "UpscaleRatioOverrideEnabled"), ("UpscaleRatio", "UpscaleRatioOverrideValue"),
        ("Sharpness", "OverrideSharpness"), ("Sharpness", "Sharpness"),
        ("Framerate", "FramerateLimit"),
        ("Menu", "ShowFps"), ("Menu", "ShortcutKey"), ("Log", "LogLevel"),
    ];
    const string QuickName = "Quick";

    readonly IniFile ini;
    readonly SectionList sections;
    readonly SettingsList list;
    readonly System.Windows.Forms.Timer searchDelay = new() { Interval = 160 };
    readonly InputBox search;
    readonly ToggleSwitch onlyChanged;
    readonly Label lblStatus;
    readonly ModernButton btnSave, btnRevert;
    readonly List<IniFile.Entry> quick;

    public Dlss5SettingsForm(string gameName, string iniPath, bool gameRunning)
    {
        ini = IniFile.Load(iniPath);
        quick = QuickKeys
            .Select(q => ini.Entries.FirstOrDefault(e => e.Section.Equals(q.Section, StringComparison.OrdinalIgnoreCase) && e.Key.Equals(q.Key, StringComparison.OrdinalIgnoreCase)))
            .OfType<IniFile.Entry>().ToList();
        // Anything in a section called DlssNr is DLSS 5 itself: always quick.
        foreach (var e in ini.Entries.Where(e => e.Section.Equals("DlssNr", StringComparison.OrdinalIgnoreCase)))
            if (!quick.Contains(e)) quick.Insert(quick.Count(q => q.Section.Equals("DlssNr", StringComparison.OrdinalIgnoreCase)), e);
        // The on/off switch leads the page, wherever the file puts it.
        if (quick.FirstOrDefault(e => e.Section.Equals("DlssNr", StringComparison.OrdinalIgnoreCase) && e.Key.Equals("Enabled", StringComparison.OrdinalIgnoreCase)) is { } on)
        {
            quick.Remove(on);
            quick.Insert(0, on);
        }

        Text = "DLSS 5 settings — " + gameName;
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MinimizeBox = false;
        BackColor = Theme.BG;
        ForeColor = Theme.FG;
        Font = Theme.Body;
        ClientSize = new Size(940, 660);
        MinimumSize = new Size(700, 460);
        KeyPreview = true;
        KeyDown += (_, e) =>
        {
            if (list!.IsEditing) return; // the value editor handles its own keys
            if (e.KeyCode == Keys.Escape) Close();
            else if (e.Control && e.KeyCode == Keys.S) { Save(); e.SuppressKeyPress = true; }
            else if (e.Control && e.KeyCode == Keys.F) { search!.Box.Focus(); e.SuppressKeyPress = true; }
        };

        // Header: title, ini path, search, filter.
        var lblTitle = new Label { Text = "DLSS 5 settings", Font = Theme.Title, ForeColor = Theme.FG, AutoSize = true, Location = new Point(0, 0) };
        var lblPath = new Label
        {
            Text = iniPath + (gameRunning ? "   ·   game is running: changes apply on its next start (or live from the OptiScaler overlay)" : ""),
            Font = Theme.Caption, ForeColor = gameRunning ? Theme.Yellow : Theme.Dim, AutoSize = true, Location = new Point(2, 40)
        };
        search = new InputBox(Theme.GlyphSearch, "Search settings  (Ctrl+F)") { Width = 280, Anchor = AnchorStyles.Top | AnchorStyles.Right };
        onlyChanged = new ToggleSwitch("Only non-default") { Width = 170, Anchor = AnchorStyles.Top | AnchorStyles.Right };
        var header = new Panel { Dock = DockStyle.Top, Height = 72 };
        header.Controls.AddRange([lblTitle, lblPath, search, onlyChanged]);
        header.Resize += (_, _) =>
        {
            search.Location = new Point(header.Width - search.Width, 2);
            onlyChanged.Location = new Point(search.Left - onlyChanged.Width - 16, 1);
        };

        // Footer: status, Notepad, Revert, Save.
        lblStatus = new Label { Dock = DockStyle.Fill, Font = Theme.Caption, ForeColor = Theme.Dim, TextAlign = ContentAlignment.MiddleLeft };
        btnSave = new ModernButton { Kind = ButtonKind.Accent, Text = "Save", Glyph = Theme.GlyphSave, Width = 120, Dock = DockStyle.Right };
        btnRevert = new ModernButton { Text = "Revert", Width = 100, Dock = DockStyle.Right };
        var btnNotepad = new ModernButton { Text = "Open in Notepad", Width = 150, Dock = DockStyle.Right };
        btnSave.Click += (_, _) => Save();
        btnRevert.Click += (_, _) => Revert();
        btnNotepad.Click += (_, _) =>
        {
            if (Unsaved > 0 && !ConfirmDiscard()) return;
            try { System.Diagnostics.Process.Start("notepad.exe", $"\"{iniPath}\""); Close(); }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "Notepad", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        };
        var footer = new Panel { Dock = DockStyle.Bottom, Height = 38 };
        footer.Controls.Add(lblStatus);
        footer.Controls.Add(btnNotepad);
        footer.Controls.Add(new Panel { Width = 10, Dock = DockStyle.Right });
        footer.Controls.Add(btnRevert);
        footer.Controls.Add(new Panel { Width = 10, Dock = DockStyle.Right });
        footer.Controls.Add(btnSave);

        // Body: section list on the left, setting rows on the right.
        sections = new SectionList { Dock = DockStyle.Left, Width = 200 };
        var names = new List<string>();
        if (quick.Count > 0) names.Add(QuickName);
        names.AddRange(ini.Sections.Where(s => ini.Entries.Any(e => e.Section == s)));
        sections.SetItems(names);
        sections.SelectedChanged += () => { if (search.Box.Text.Length > 0) search.Box.Text = ""; else Rebuild(); };

        list = new SettingsList { Dock = DockStyle.Fill };
        list.ValueChanged += UpdateStatus;

        var body = new RoundedPanel { Dock = DockStyle.Fill, BackColor = Theme.Mantle, Radius = 10, Padding = new Padding(6, 10, 6, 10) };
        var rowsCard = new Panel { Dock = DockStyle.Fill, BackColor = Theme.BG };
        rowsCard.Controls.Add(list);
        body.Controls.Add(rowsCard);
        body.Controls.Add(sections);

        Padding = new Padding(24, 18, 24, 18);
        Controls.Add(body);
        Controls.Add(new Panel { Dock = DockStyle.Bottom, Height = 14 });
        Controls.Add(footer);
        Controls.Add(new Panel { Dock = DockStyle.Top, Height = 8 });
        Controls.Add(header);
        header.SendToBack();

        // Filter after a short pause in typing, not on every key.
        searchDelay.Tick += (_, _) => { searchDelay.Stop(); Rebuild(); };
        search.Box.TextChanged += (_, _) => { searchDelay.Stop(); searchDelay.Start(); };
        onlyChanged.CheckedChanged += (_, _) => Rebuild();
        FormClosing += (_, e) => { if (Unsaved > 0 && !ConfirmDiscard()) e.Cancel = true; };

        Rebuild();
        UpdateStatus();
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        ActiveControl = search.Box;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Theme.ApplyWindowChrome(this);
    }

    int Unsaved => ini.Entries.Count(e => e.Changed);

    bool ConfirmDiscard() =>
        MessageBox.Show(this, $"Discard {Unsaved} unsaved change(s)?", "DLSS 5 settings",
            MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;

    static bool IsDefault(string v) => v.Length == 0 || v.Equals("auto", StringComparison.OrdinalIgnoreCase);

    void Rebuild()
    {
        string q = search.Box.Text.Trim();
        IEnumerable<IniFile.Entry> found;
        string title;
        if (q.Length > 0)
        {
            found = ini.Entries.Where(e => e.Key.Contains(q, StringComparison.OrdinalIgnoreCase)
                || e.Section.Contains(q, StringComparison.OrdinalIgnoreCase)
                || e.Help.Contains(q, StringComparison.OrdinalIgnoreCase));
            title = $"Search: “{q}”";
        }
        else
        {
            string sec = sections.Selected ?? "";
            found = sec == QuickName ? quick : ini.Entries.Where(e => e.Section == sec);
            title = sec;
        }
        if (onlyChanged.Checked) found = found.Where(e => !IsDefault(e.Value) || e.Changed);
        var items = found.ToList();

        bool showSection = q.Length > 0 || sections.Selected == QuickName;
        this.list.SetItems(title, items, showSection, onlyChanged.Checked ? "Everything here is on auto." : "No settings found.");
    }

    void UpdateStatus()
    {
        int n = Unsaved;
        int custom = ini.Entries.Count(e => !IsDefault(e.Value));
        lblStatus.Text = n > 0 ? $"{n} unsaved change(s)" : $"{ini.Entries.Count} settings · {custom} not on auto";
        lblStatus.ForeColor = n > 0 ? Theme.Yellow : Theme.Dim;
        btnSave.Enabled = btnRevert.Enabled = n > 0;
        sections.Changed = new HashSet<string>(ini.Entries.Where(e => e.Changed).Select(e => e.Section));
        if (quick.Any(e => e.Changed)) sections.Changed.Add(QuickName);
        sections.Invalidate();
    }

    void Save()
    {
        list.Commit();
        if (Unsaved == 0) return;
        try { ini.Save(); }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Could not save OptiScaler.ini:\n" + ex.Message, "DLSS 5 settings", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }
        list.Invalidate();
        UpdateStatus();
        lblStatus.Text = "Saved.";
        lblStatus.ForeColor = Theme.Green;
    }

    void Revert()
    {
        list.Cancel();
        foreach (var e in ini.Entries) e.Value = e.OriginalValue;
        list.Invalidate();
        UpdateStatus();
    }

    // All rows of the current page in one painted control: switching pages only swaps the list and
    // repaints, with no child controls to create. One shared ComboBox opens over the value box that is
    // clicked and writes the value back when it closes.
    sealed class SettingsList : Control
    {
        public event Action? ValueChanged;
        enum Part { None, Value, Reset }

        const TextFormatFlags HelpFlags = TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix | TextFormatFlags.Left;
        const TextFormatFlags LineFlags = TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;

        string title = "", emptyText = "";
        List<IniFile.Entry> items = [];
        bool showSection;
        readonly List<int> tops = [], heights = [];
        int contentH, layoutW = -1, scroll, hover = -1;
        Part hoverPart;
        bool dragging;
        int dragStartY, dragStartScroll;
        readonly ComboBox editor;
        IniFile.Entry? editing;
        readonly ToolTip tip = new();

        int PadL => LogicalToDeviceUnits(18);
        int PadR => LogicalToDeviceUnits(14);
        int TitleH => LogicalToDeviceUnits(44);
        int ValueW => LogicalToDeviceUnits(230);
        int ResetW => LogicalToDeviceUnits(30);
        int BoxH => LogicalToDeviceUnits(30);
        int RowTop => LogicalToDeviceUnits(10);
        int KeyH => LogicalToDeviceUnits(24);
        int TextW => Math.Max(LogicalToDeviceUnits(80), Width - PadL - PadR - ValueW - ResetW - LogicalToDeviceUnits(32));
        int MaxScroll => Math.Max(0, contentH - Height);

        public bool IsEditing => editing != null;

        public SettingsList()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            BackColor = Theme.BG;
            Font = Theme.Body;
            editor = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDown, FlatStyle = FlatStyle.Flat, Visible = false,
                BackColor = Theme.BG2, ForeColor = Theme.FG, Font = Theme.Body, MaxDropDownItems = 16
            };
            editor.HandleCreated += (_, _) => Win32.SetWindowTheme(editor.Handle, "DarkMode_CFD", null);
            // The text follows the picked item only after this event, so commit on the next message.
            editor.SelectionChangeCommitted += (_, _) => BeginInvoke(Commit);
            editor.KeyDown += (_, e) =>
            {
                if (e.KeyCode == Keys.Enter) { Commit(); e.SuppressKeyPress = true; }
                else if (e.KeyCode == Keys.Escape) { Cancel(); e.SuppressKeyPress = true; }
            };
            editor.LostFocus += (_, _) => { if (!editor.DroppedDown) Commit(); };
            Controls.Add(editor);
        }

        public void SetItems(string title, List<IniFile.Entry> entries, bool showSection, string emptyText)
        {
            Commit();
            this.title = title;
            items = entries;
            this.showSection = showSection;
            this.emptyText = emptyText;
            layoutW = -1;
            scroll = 0;
            hover = -1;
            Invalidate();
        }

        // Row heights depend on the wrapped help text, so they are measured once per width.
        void EnsureLayout()
        {
            if (layoutW == Width) return;
            layoutW = Width;
            tops.Clear();
            heights.Clear();
            int y = TitleH, w = TextW;
            foreach (var e in items)
            {
                var help = e.HelpText;
                int helpH = help.Length == 0 ? 0 : TextRenderer.MeasureText(help, Theme.Caption, new Size(w, int.MaxValue), HelpFlags).Height + LogicalToDeviceUnits(4);
                int h = Math.Max(RowTop + KeyH + helpH, RowTop + BoxH) + LogicalToDeviceUnits(12);
                tops.Add(y);
                heights.Add(h);
                y += h;
            }
            contentH = y + LogicalToDeviceUnits(8);
            scroll = Math.Clamp(scroll, 0, MaxScroll);
        }

        Rectangle ValueRect(int i) => new(Width - PadR - ResetW - LogicalToDeviceUnits(6) - ValueW, tops[i] - scroll + RowTop, ValueW, BoxH);
        Rectangle ResetRect(int i) => new(Width - PadR - ResetW, tops[i] - scroll + RowTop, ResetW, BoxH);
        static bool CanReset(IniFile.Entry e) => !IsDefault(e.Value) && e.Choices.Contains("auto");

        int RowAt(int y)
        {
            EnsureLayout();
            int cy = y + scroll;
            for (int i = 0; i < tops.Count; i++)
                if (cy >= tops[i] && cy < tops[i] + heights[i]) return i;
            return -1;
        }

        bool InBar(Point p) => MaxScroll > 0 && p.X >= Width - LogicalToDeviceUnits(10);

        Rectangle ThumbRect()
        {
            int h = Math.Max(LogicalToDeviceUnits(32), Height * Height / Math.Max(contentH, 1));
            int y = MaxScroll <= 0 ? 0 : (int)((long)scroll * (Height - h) / MaxScroll);
            int w = LogicalToDeviceUnits(dragging || hover == -2 ? 7 : 5);
            return new Rectangle(Width - w - LogicalToDeviceUnits(2), y, w, h);
        }

        void ScrollTo(int y)
        {
            Commit();
            int v = Math.Clamp(y, 0, MaxScroll);
            if (v == scroll) return;
            scroll = v;
            Invalidate();
        }

        protected override void OnResize(EventArgs e)
        {
            Commit();
            base.OnResize(e);
            Invalidate();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            EnsureLayout();
            ScrollTo(scroll - e.Delta * LogicalToDeviceUnits(40) * 3 / 120);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            EnsureLayout();
            if (dragging)
            {
                var t = ThumbRect();
                int track = Height - t.Height;
                if (track > 0) ScrollTo(dragStartScroll + (int)((long)(e.Y - dragStartY) * MaxScroll / track));
                return;
            }
            int row = InBar(e.Location) ? -2 : RowAt(e.Y);
            var part = Part.None;
            if (row >= 0)
            {
                if (ValueRect(row).Contains(e.Location)) part = Part.Value;
                else if (CanReset(items[row]) && ResetRect(row).Contains(e.Location)) part = Part.Reset;
            }
            if (row != hover || part != hoverPart)
            {
                hover = row;
                hoverPart = part;
                Cursor = part != Part.None ? Cursors.Hand : Cursors.Default;
                tip.SetToolTip(this, part == Part.Reset ? "Back to auto" : null);
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hover == -1 && hoverPart == Part.None) return;
            hover = -1;
            hoverPart = Part.None;
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            EnsureLayout();
            if (InBar(e.Location))
            {
                var t = ThumbRect();
                if (e.Y >= t.Top && e.Y <= t.Bottom) { dragging = true; dragStartY = e.Y; dragStartScroll = scroll; Capture = true; }
                else ScrollTo(scroll + (e.Y < t.Top ? -Height : Height) * 9 / 10);
                return;
            }
            int row = RowAt(e.Y);
            if (row < 0) { Commit(); return; }
            if (ValueRect(row).Contains(e.Location)) BeginEdit(row);
            else if (CanReset(items[row]) && ResetRect(row).Contains(e.Location))
            {
                Commit();
                items[row].Value = "auto";
                Invalidate();
                ValueChanged?.Invoke();
            }
            else Commit();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (!dragging) return;
            dragging = false;
            Capture = false;
            Invalidate();
        }

        void BeginEdit(int row)
        {
            Commit();
            var entry = items[row];
            editing = entry;
            editor.BeginUpdate();
            editor.Items.Clear();
            editor.Items.AddRange(entry.Choices.Cast<object>().ToArray());
            editor.EndUpdate();
            editor.Text = entry.Value;
            var r = ValueRect(row);
            editor.SetBounds(r.Left, r.Top + (r.Height - editor.Height) / 2, r.Width, editor.Height);
            editor.Visible = true;
            editor.Focus();
            editor.SelectAll();
            if (entry.Choices.Count > 1) editor.DroppedDown = true;
            Invalidate();
        }

        // Writes the editor's text into the entry being edited and hides the editor.
        public void Commit()
        {
            if (editing == null) return;
            var entry = editing;
            editing = null;
            string v = editor.Text.Trim();
            editor.Visible = false;
            if (v != entry.Value) { entry.Value = v; ValueChanged?.Invoke(); }
            Invalidate();
        }

        public void Cancel()
        {
            if (editing == null) return;
            editing = null;
            editor.Visible = false;
            Focus();
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            EnsureLayout();
            var g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            var clip = e.ClipRectangle;

            TextRenderer.DrawText(g, title, Theme.Heading, new Rectangle(PadL, -scroll, Width - PadL - PadR, TitleH), Theme.FG, LineFlags);
            if (items.Count == 0)
                TextRenderer.DrawText(g, emptyText, Theme.Body, new Rectangle(PadL, TitleH - scroll, Width - PadL - PadR, LogicalToDeviceUnits(32)), Theme.Dim, LineFlags);

            int textW = TextW;
            using var sep = new Pen(Theme.BG2);
            for (int i = 0; i < items.Count; i++)
            {
                int y = tops[i] - scroll, h = heights[i];
                if (y + h < clip.Top) continue;
                if (y > clip.Bottom) break;
                var entry = items[i];

                bool custom = !IsDefault(entry.Value);
                var keyColor = entry.Changed ? Theme.Yellow : custom ? Theme.Accent : Theme.FG;
                string key = showSection ? $"{entry.Key}   [{entry.Section}]" : entry.Key;
                TextRenderer.DrawText(g, key, Theme.BodySemibold, new Rectangle(PadL, y + RowTop, textW, KeyH), keyColor, LineFlags);
                var help = entry.HelpText;
                if (help.Length > 0)
                    TextRenderer.DrawText(g, help, Theme.Caption, new Rectangle(PadL, y + RowTop + KeyH, textW, h - RowTop - KeyH), Theme.Dim, HelpFlags);

                if (entry != editing)
                {
                    var vr = ValueRect(i);
                    bool hot = hover == i && hoverPart == Part.Value;
                    var boxColor = hot ? Theme.Surface1 : Theme.BG2;
                    Theme.FillRound(g, boxColor, vr, LogicalToDeviceUnits(6));
                    int chevW = LogicalToDeviceUnits(22);
                    TextRenderer.DrawText(g, entry.Value, Theme.Body, new Rectangle(vr.Left + LogicalToDeviceUnits(10), vr.Top, vr.Width - chevW - LogicalToDeviceUnits(10), vr.Height),
                        IsDefault(entry.Value) ? Theme.Subtext : Theme.FG, LineFlags);
                    TextRenderer.DrawText(g, "", Theme.Icon(8), new Rectangle(vr.Right - chevW, vr.Top, chevW - LogicalToDeviceUnits(6), vr.Height), Theme.Dim,
                        TextFormatFlags.VerticalCenter | TextFormatFlags.Right | TextFormatFlags.NoPadding);
                }
                if (CanReset(entry))
                {
                    var rr = ResetRect(i);
                    bool hot = hover == i && hoverPart == Part.Reset;
                    if (hot) Theme.FillRound(g, Theme.BG2, rr, LogicalToDeviceUnits(6));
                    TextRenderer.DrawText(g, Theme.GlyphUndo, Theme.Icon(10), rr, hot ? Theme.FG : Theme.Dim,
                        TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
                }
                g.DrawLine(sep, PadL, y + h - 1, Width - PadR, y + h - 1);
            }

            if (MaxScroll > 0)
            {
                var t = ThumbRect();
                Theme.FillRound(g, dragging ? Theme.Surface2 : Theme.Surface1, t, t.Width / 2f);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) tip.Dispose();
            base.Dispose(disposing);
        }
    }

    // Owner-drawn list of section names on the left; sections with unsaved edits get a dot.
    sealed class SectionList : Control
    {
        public event Action? SelectedChanged;
        List<string> items = [];
        int selected, hover = -1;
        public HashSet<string> Changed = [];
        public string? Selected => selected >= 0 && selected < items.Count ? items[selected] : null;
        int RowH => LogicalToDeviceUnits(30);
        int scroll;

        public SectionList()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Mantle;
            Font = Theme.Body;
        }

        public void SetItems(List<string> names) { items = names; selected = 0; Invalidate(); }

        int RowAt(Point p) { int i = (p.Y + scroll) / RowH; return i >= 0 && i < items.Count ? i : -1; }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int r = RowAt(e.Location);
            if (r != hover) { hover = r; Cursor = r >= 0 ? Cursors.Hand : Cursors.Default; Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = -1; Invalidate(); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            int r = RowAt(e.Location);
            if (r < 0 || r == selected) return;
            selected = r;
            Invalidate();
            SelectedChanged?.Invoke();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            int max = Math.Max(0, items.Count * RowH - Height);
            scroll = Math.Clamp(scroll - e.Delta / 120 * RowH * 2, 0, max);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            for (int i = 0; i < items.Count; i++)
            {
                var r = new Rectangle(LogicalToDeviceUnits(4), i * RowH - scroll, Width - LogicalToDeviceUnits(8), RowH - LogicalToDeviceUnits(2));
                if (r.Bottom < 0 || r.Top > Height) continue;
                if (i == selected) Theme.FillRound(g, Theme.BG2, r, LogicalToDeviceUnits(6));
                else if (i == hover) Theme.FillRound(g, Theme.Hover, r, LogicalToDeviceUnits(6));
                var color = i == selected ? Theme.FG : items[i] == QuickName ? Theme.Accent : Theme.Subtext;
                var text = new Rectangle(r.Left + LogicalToDeviceUnits(10), r.Top, r.Width - LogicalToDeviceUnits(28), r.Height);
                TextRenderer.DrawText(g, items[i], i == selected ? Theme.BodySemibold : Theme.Body, text, color,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
                if (Changed.Contains(items[i]))
                {
                    int d = LogicalToDeviceUnits(6);
                    Theme.FillRound(g, Theme.Yellow, new RectangleF(r.Right - LogicalToDeviceUnits(14), r.Top + (r.Height - d) / 2f, d, d), d / 2f);
                }
            }
        }
    }
}
