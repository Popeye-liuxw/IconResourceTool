using System.Diagnostics;
using IconResourceTool.Core;

namespace IconResourceTool.UI;

public sealed class MainWindow : Form
{
    private readonly TextBox pathBox = new() { Dock = DockStyle.Fill, ReadOnly = true, BackColor = Color.White };
    private readonly TextBox searchBox = new() { Width = 300, PlaceholderText = "搜索资源名称…", AccessibleName = "搜索资源名称" };
    private readonly ComboBox typeBox = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 118 };
    private readonly CheckBox changesOnly = new() { Text = "只看待保存", AutoSize = true, Margin = new Padding(15, 7, 0, 0) };
    private readonly Label summary = new() { AutoSize = true, ForeColor = Color.FromArgb(92, 104, 124), Margin = new Padding(18, 7, 0, 0) };
    private readonly DataGridView grid = new();
    private readonly IconPreview before = new();
    private readonly IconPreview after = new() { EmptyText = "导入新图标后在此预览" };
    private readonly TextBox detail = new() { Multiline = true, ReadOnly = true, BorderStyle = BorderStyle.None, BackColor = Color.White, Dock = DockStyle.Fill, ScrollBars = ScrollBars.Vertical };
    private readonly ToolStripStatusLabel status = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly ToolStripButton openExportFolderButton = new("打开导出文件夹")
    {
        DisplayStyle = ToolStripItemDisplayStyle.Text,
        Visible = false,
        ForeColor = Color.FromArgb(20, 94, 170)
    };
    private readonly ToolStrip toolbar = new() { GripStyle = ToolStripGripStyle.Hidden, Padding = new Padding(12, 8, 12, 8), Dock = DockStyle.Fill };
    private readonly SplitContainer split = new() { Dock = DockStyle.Fill, SplitterWidth = 7, BackColor = Color.FromArgb(228, 233, 240) };
    private readonly Dictionary<string, IconAsset> original = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IconAsset> staged = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> errors = new(StringComparer.Ordinal);
    private ResourceDocument? document;
    private string? lastExportDirectory;
    private bool busy;
    private bool refreshing;
    private ToolStripButton openButton = null!;
    private ToolStripButton exportSelectedButton = null!;
    private ToolStripButton exportAllButton = null!;
    private ToolStripButton replaceButton = null!;
    private ToolStripButton importButton = null!;
    private ToolStripButton undoButton = null!;
    private ToolStripButton undoAllButton = null!;
    private ToolStripButton saveButton = null!;

    public MainWindow(string? initialFile = null)
    {
        Text = "图标资源工具";
        Font = new Font("Microsoft YaHei UI", 9F);
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterScreen;
        Size = new Size(1250, 820);
        MinimumSize = new Size(1050, 680);
        BackColor = Color.FromArgb(245, 247, 250);
        BuildLayout();
        searchBox.TextChanged += (_, _) => RefreshRows();
        typeBox.SelectedIndexChanged += (_, _) => RefreshRows();
        changesOnly.CheckedChanged += (_, _) => RefreshRows();
        grid.SelectionChanged += (_, _) => { if (!refreshing) RefreshSelection(); };
        FormClosing += (_, e) =>
        {
            if (busy)
            {
                e.Cancel = true;
                SetStatus("正在处理，请完成后再关闭窗口。");
            }
            else if (!ConfirmDiscard()) e.Cancel = true;
        };
        Shown += async (_, _) =>
        {
            split.Panel1MinSize = 390;
            split.Panel2MinSize = 380;
            split.SplitterDistance = Math.Max(split.Panel1MinSize,
                Math.Min((int)(split.Width * .57), split.Width - split.Panel2MinSize - split.SplitterWidth));
            if (!string.IsNullOrWhiteSpace(initialFile)) await LoadDocumentAsync(initialFile);
        };
        UpdateActions();
        SetStatus("打开一个 .resx 文件，开始预览和替换图标。");
    }

    private void BuildLayout()
    {
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 6 };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 70));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 49));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 43));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 45));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 27));
        var header = new Panel { Dock = DockStyle.Fill, BackColor = Color.FromArgb(26, 44, 72), Margin = Padding.Empty };
        header.Controls.Add(new Label { Text = "图标资源工具", Font = new Font(Font.FontFamily, 18F, FontStyle.Bold), ForeColor = Color.White, Location = new Point(20, 10), AutoSize = true });
        header.Controls.Add(new Label { Text = "预览图标  /  批量替换  /  备份保存", ForeColor = Color.FromArgb(190, 206, 229), Location = new Point(23, 43), AutoSize = true });
        root.Controls.Add(header, 0, 0);

        openButton = ActionButton("打开资源", async () => await ChooseDocumentAsync());
        toolbar.Items.Add(new ToolStripSeparator());
        exportSelectedButton = ActionButton("导出选中", async () => await ExportAsync(false));
        exportAllButton = ActionButton("导出全部", async () => await ExportAsync(true));
        toolbar.Items.Add(new ToolStripSeparator());
        replaceButton = ActionButton("替换选中", async () => await ReplaceSelectedAsync());
        importButton = ActionButton("批量导入", async () => await BatchImportAsync());
        toolbar.Items.Add(new ToolStripSeparator());
        undoButton = ActionButton("撤销选中", UndoSelected);
        undoAllButton = ActionButton("撤销全部", UndoAll);
        toolbar.Items.Add(new ToolStripSeparator());
        saveButton = ActionButton("保存资源", async () => await SaveAsync());
        saveButton.ForeColor = Color.FromArgb(20, 94, 170);
        saveButton.Font = new Font(Font, FontStyle.Bold);
        root.Controls.Add(toolbar, 0, 1);

        var pathRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(17, 6, 17, 0) };
        pathRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 58));
        pathRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        pathRow.Controls.Add(new Label { Text = "资源文件", AutoSize = true, Margin = new Padding(0, 5, 0, 0) }, 0, 0);
        pathRow.Controls.Add(pathBox, 1, 0);
        root.Controls.Add(pathRow, 0, 2);

        var filter = new FlowLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(17, 2, 0, 0), WrapContents = false };
        typeBox.Items.AddRange(new object[] { "全部类型", "SVG", "PNG / 位图", "其他（保留）" });
        typeBox.SelectedIndex = 0;
        filter.Controls.Add(searchBox);
        filter.Controls.Add(typeBox);
        filter.Controls.Add(changesOnly);
        filter.Controls.Add(summary);
        root.Controls.Add(filter, 0, 3);

        grid.Dock = DockStyle.Fill;
        grid.BackgroundColor = Color.White;
        grid.BorderStyle = BorderStyle.None;
        grid.ReadOnly = true;
        grid.AllowUserToAddRows = false;
        grid.AllowUserToDeleteRows = false;
        grid.AllowUserToResizeRows = false;
        grid.MultiSelect = true;
        grid.RowHeadersVisible = false;
        grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        grid.EnableHeadersVisualStyles = false;
        grid.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(238, 242, 248);
        grid.ColumnHeadersDefaultCellStyle.ForeColor = Color.FromArgb(47, 65, 91);
        grid.ColumnHeadersHeight = 36;
        grid.RowTemplate.Height = 30;
        grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(218, 233, 253);
        grid.DefaultCellStyle.SelectionForeColor = Color.FromArgb(24, 55, 95);
        grid.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(250, 251, 253);
        grid.Columns.Add("name", "资源名称");
        grid.Columns.Add("type", "类型");
        grid.Columns.Add("size", "尺寸");
        grid.Columns.Add("state", "状态");
        grid.Columns[0].FillWeight = 64;
        grid.Columns[1].FillWeight = 10;
        grid.Columns[2].FillWeight = 13;
        grid.Columns[3].FillWeight = 13;
        grid.Columns[0].MinimumWidth = 180;
        grid.Columns[1].MinimumWidth = 50;
        grid.Columns[2].MinimumWidth = 65;
        grid.Columns[3].MinimumWidth = 65;
        foreach (DataGridViewColumn column in grid.Columns) column.SortMode = DataGridViewColumnSortMode.Automatic;
        split.Panel1.Controls.Add(grid);
        split.Panel2.Controls.Add(BuildPreviewArea());
        split.Margin = new Padding(17, 0, 17, 12);
        root.Controls.Add(split, 0, 4);
        var statusBar = new StatusStrip { Dock = DockStyle.Fill, SizingGrip = false, BackColor = Color.FromArgb(235, 240, 247) };
        statusBar.Items.Add(status);
        openExportFolderButton.Click += (_, _) => OpenExportFolder();
        statusBar.Items.Add(openExportFolderButton);
        root.Controls.Add(statusBar, 0, 5);
        Controls.Add(root);
    }

    private Control BuildPreviewArea()
    {
        var area = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(16), RowCount = 5, ColumnCount = 1 };
        area.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        area.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        area.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        area.RowStyles.Add(new RowStyle(SizeType.Absolute, 118));
        area.RowStyles.Add(new RowStyle(SizeType.Absolute, 70));
        area.Controls.Add(new Label { Text = "图标对比", Font = new Font(Font, FontStyle.Bold), Dock = DockStyle.Fill }, 0, 0);
        var previews = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2 };
        previews.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        previews.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        previews.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
        previews.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        previews.Controls.Add(new Label { Text = "当前资源", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter }, 0, 0);
        previews.Controls.Add(new Label { Text = "待保存替换", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter }, 1, 0);
        previews.Controls.Add(before, 0, 1);
        previews.Controls.Add(after, 1, 1);
        area.Controls.Add(previews, 0, 1);
        var dark = new CheckBox { Text = "深色预览背景", AutoSize = true, Margin = new Padding(0, 10, 0, 0) };
        dark.CheckedChanged += (_, _) => { before.DarkBackground = dark.Checked; after.DarkBackground = dark.Checked; };
        area.Controls.Add(dark, 0, 2);
        area.Controls.Add(detail, 0, 3);
        area.Controls.Add(new Label
        {
            Text = "使用导出的文件名批量匹配资源。\r\n替换先暂存，保存时会自动备份原文件。\r\n保存后重新编译目标项目，即可应用新图标。",
            Dock = DockStyle.Fill, ForeColor = Color.FromArgb(101, 112, 128), Padding = new Padding(0, 7, 0, 0)
        }, 0, 4);
        return area;
    }

    private ToolStripButton ActionButton(string text, Action action)
    {
        var button = new ToolStripButton(text) { DisplayStyle = ToolStripItemDisplayStyle.Text, Padding = new Padding(6, 3, 6, 3) };
        button.Click += (_, _) => action();
        toolbar.Items.Add(button);
        return button;
    }

    private async Task ChooseDocumentAsync()
    {
        if (!ConfirmDiscard()) return;
        using var picker = new OpenFileDialog { Title = "打开窗体资源文件", Filter = "资源文件 (*.resx)|*.resx", CheckFileExists = true };
        if (document != null) picker.InitialDirectory = Path.GetDirectoryName(document.FilePath);
        if (picker.ShowDialog(this) == DialogResult.OK) await LoadDocumentAsync(picker.FileName);
    }

    private async Task<bool> LoadDocumentAsync(string path)
    {
        SetBusy(true, "正在读取并预览图标…");
        try
        {
            var loaded = await Task.Run(() =>
            {
                var doc = ResourceDocument.Load(path);
                var assets = new Dictionary<string, IconAsset>(StringComparer.Ordinal);
                var failures = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var entry in doc.Entries.Where(x => x.IsEditable))
                {
                    try { assets.Add(entry.Name, IconCodec.Decode(entry)); }
                    catch (Exception ex) { failures.Add(entry.Name, ex.Message); }
                }
                return (doc, assets, failures);
            });
            ReleaseAssets();
            document = loaded.doc;
            foreach (var item in loaded.assets) original.Add(item.Key, item.Value);
            foreach (var item in loaded.failures) errors.Add(item.Key, item.Value);
            pathBox.Text = document.FilePath;
            RefreshRows();
            SetStatus($"已读取 {document.Entries.Count} 项资源，{original.Count} 项图标可预览" + (errors.Count == 0 ? "。" : $"，{errors.Count} 项无法读取（选中查看原因）。"));
            return true;
        }
        catch (Exception ex) { ShowError("无法打开资源", ex); return false; }
        finally { SetBusy(false); }
    }

    private List<ResxEntry> SelectedEntries() => grid.SelectedRows.Cast<DataGridViewRow>()
        .OrderBy(x => x.Index).Select(x => x.Tag).OfType<ResxEntry>().ToList();

    private void RefreshRows()
    {
        if (grid.Columns.Count == 0) return;
        var selected = SelectedEntries().Select(x => x.Name).ToHashSet(StringComparer.Ordinal);
        refreshing = true;
        try
        {
            grid.Rows.Clear();
            if (document != null)
            {
                foreach (var entry in document.Entries)
                {
                    if (!entry.Name.Contains(searchBox.Text.Trim(), StringComparison.OrdinalIgnoreCase)) continue;
                    if (changesOnly.Checked && !staged.ContainsKey(entry.Name)) continue;
                    if (typeBox.SelectedIndex == 1 && entry.Kind != ResourceKind.Svg) continue;
                    if (typeBox.SelectedIndex == 2 && entry.Kind != ResourceKind.Bitmap) continue;
                    if (typeBox.SelectedIndex == 3 && entry.Kind != ResourceKind.Other) continue;
                    var asset = staged.GetValueOrDefault(entry.Name) ?? original.GetValueOrDefault(entry.Name);
                    var type = entry.Kind switch { ResourceKind.Svg => "SVG", ResourceKind.Bitmap => "PNG", _ => "其他" };
                    var state = staged.ContainsKey(entry.Name) ? "待保存" : errors.ContainsKey(entry.Name) ? "不可读取" : entry.IsEditable ? "原图" : "保留";
                    var index = grid.Rows.Add(entry.Name, type, asset == null ? "—" : $"{asset.Size.Width:0.#}×{asset.Size.Height:0.#}", state);
                    grid.Rows[index].Tag = entry;
                    grid.Rows[index].Cells[0].ToolTipText = entry.Name;
                    if (staged.ContainsKey(entry.Name)) grid.Rows[index].DefaultCellStyle.ForeColor = Color.FromArgb(0, 120, 85);
                    else if (!entry.IsEditable) grid.Rows[index].DefaultCellStyle.ForeColor = Color.Gray;
                }
                grid.ClearSelection();
                foreach (DataGridViewRow row in grid.Rows) row.Selected = selected.Contains(((ResxEntry)row.Tag!).Name);
                if (grid.SelectedRows.Count == 0 && grid.Rows.Count > 0) grid.Rows[0].Selected = true;
            }
            summary.Text = $"显示 {grid.Rows.Count} 项  ·  待保存 {staged.Count} 项";
            Text = $"图标资源工具{(staged.Count > 0 ? " *" : "")}" + (document == null ? "" : $" — {Path.GetFileName(document.FilePath)}");
        }
        finally { refreshing = false; }
        RefreshSelection();
    }

    private void RefreshSelection()
    {
        var entry = SelectedEntries().FirstOrDefault();
        before.Asset = entry == null ? null : original.GetValueOrDefault(entry.Name);
        after.Asset = entry == null ? null : staged.GetValueOrDefault(entry.Name);
        before.EmptyText = entry == null ? "选择一个图标以预览" : entry.IsEditable ? "此图标无法预览" : "此类型资源保持原样";
        before.Invalidate();
        detail.Text = entry == null ? "" : $"资源名称\r\n{entry.Name}\r\n\r\n" +
            (errors.TryGetValue(entry.Name, out var error) ? $"读取失败：{error}" :
             entry.IsEditable ? $"导出文件：{entry.Name}{entry.Extension}" : $"保留资源：{entry.TypeName}");
        UpdateActions();
    }

    private async Task ReplaceSelectedAsync()
    {
        var selected = SelectedEntries();
        if (selected.Count != 1 || !selected[0].IsEditable) return;
        var entry = selected[0];
        using var picker = new OpenFileDialog
        {
            Title = "选择替换图标",
            Filter = entry.Kind == ResourceKind.Svg ? "SVG 矢量图 (*.svg)|*.svg" : "PNG 图像 (*.png)|*.png",
            CheckFileExists = true
        };
        if (picker.ShowDialog(this) != DialogResult.OK) return;
        SetBusy(true, "正在检查替换图标…");
        try
        {
            var asset = await Task.Run(() => IconCodec.FromFile(entry, picker.FileName));
            Stage(entry.Name, asset);
            RefreshRows();
            SetStatus("已暂存替换，可比较预览后点击“保存资源”。");
        }
        catch (Exception ex) { ShowError("无法替换图标", ex); }
        finally { SetBusy(false); }
    }

    private async Task BatchImportAsync()
    {
        if (document == null) return;
        using var folder = new FolderBrowserDialog { Description = "选择包含 SVG / PNG 文件的文件夹（按导出文件名匹配）", UseDescriptionForTitle = true };
        if (folder.ShowDialog(this) != DialogResult.OK) return;
        SetBusy(true, "正在匹配并检查图标…");
        IReadOnlyList<ImportItem>? items = null;
        var ownershipTransferred = false;
        try
        {
            var files = Directory.GetFiles(folder.SelectedPath)
                .Where(x => new[] { ".svg", ".png" }.Contains(Path.GetExtension(x), StringComparer.OrdinalIgnoreCase)).ToArray();
            if (files.Length == 0) { SetStatus("所选文件夹中没有 SVG 或 PNG 文件。"); return; }
            items = await Task.Run(() => ImportExportService.PrepareImport(files, document.Entries));
            using var review = new ImportReviewDialog(items);
            if (review.ShowDialog(this) != DialogResult.OK) return;
            foreach (var item in items.Where(x => x.Success)) Stage(item.Entry!.Name, item.Asset!);
            ownershipTransferred = true;
            RefreshRows();
            SetStatus($"已应用 {items.Count(x => x.Success)} 项有效图标；检查后点击“保存资源”。");
        }
        catch (Exception ex) { ShowError("批量导入失败", ex); }
        finally
        {
            if (items != null)
                foreach (var item in items)
                    if (!ownershipTransferred || !item.Success) item.Asset?.Dispose();
            SetBusy(false);
        }
    }

    private void Stage(string name, IconAsset asset)
    {
        if (staged.Remove(name, out var old)) old.Dispose();
        staged.Add(name, asset);
    }

    private async Task ExportAsync(bool all)
    {
        if (document == null) return;
        var entries = (all ? document.Entries : SelectedEntries()).Where(x => x.IsEditable).ToArray();
        if (entries.Length == 0) return;
        try
        {
            var initialDirectory = lastExportDirectory ?? ExportPaths.DefaultForResource(document.FilePath);
            using var picker = new ExportDialog(initialDirectory, entries.Length);
            if (picker.ShowDialog(this) != DialogResult.OK) return;
            var destination = picker.ExportDirectory;
            var replacements = new Dictionary<string, IconAsset>(staged, StringComparer.Ordinal);
            SetBusy(true, "正在导出图标…");
            var written = await Task.Run(() => ImportExportService.Export(entries, destination, replacements));
            lastExportDirectory = destination;
            openExportFolderButton.Visible = true;
            openExportFolderButton.ToolTipText = destination;
            SetStatus($"已导出 {written.Count} 个文件到 {destination}");
        }
        catch (Exception ex) { ShowError("导出失败", ex); }
        finally { SetBusy(false); }
    }

    private void OpenExportFolder()
    {
        if (string.IsNullOrEmpty(lastExportDirectory)) return;
        try
        {
            if (!Directory.Exists(lastExportDirectory))
                throw new DirectoryNotFoundException($"导出目录已不存在：{lastExportDirectory}");
            Process.Start(new ProcessStartInfo(lastExportDirectory) { UseShellExecute = true });
        }
        catch (Exception ex) { ShowError("无法打开导出文件夹", ex); }
    }

    private void UndoSelected()
    {
        foreach (var entry in SelectedEntries())
            if (staged.Remove(entry.Name, out var asset)) asset.Dispose();
        RefreshRows();
        SetStatus("已撤销选中资源的暂存替换。");
    }

    private void UndoAll()
    {
        if (staged.Count == 0) return;
        if (MessageBox.Show(this, $"撤销全部 {staged.Count} 项尚未保存的替换？", "撤销暂存替换", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        after.Asset = null;
        foreach (var asset in staged.Values) asset.Dispose();
        staged.Clear();
        RefreshRows();
        SetStatus("已撤销全部暂存替换，资源文件未写入。");
    }

    private async Task SaveAsync()
    {
        if (document == null || staged.Count == 0) return;
        SetBusy(true, "正在备份并保存资源…");
        try
        {
            var values = staged.ToDictionary(x => x.Key, x => x.Value.Base64Value, StringComparer.Ordinal);
            var path = document.FilePath;
            var result = await Task.Run(() => document.Save(values));
            if (await LoadDocumentAsync(path))
                SetStatus(result.Changed ? $"已保存 {result.ChangedCount} 项。备份：{result.BackupPath}" : "图标内容未变化，无需写入。");
            else
                SetStatus($"资源保存已完成，但重新读取失败。请重新打开文件。备份：{result.BackupPath ?? "无内容变更"}");
        }
        catch (Exception ex) { ShowError("保存失败，暂存替换仍保留", ex); }
        finally { SetBusy(false); }
    }

    private bool ConfirmDiscard() => staged.Count == 0 || MessageBox.Show(this,
        $"还有 {staged.Count} 项替换尚未保存。是否放弃这些替换？", "未保存的替换", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;

    private void SetBusy(bool value, string? message = null)
    {
        busy = value;
        UseWaitCursor = value;
        searchBox.Enabled = typeBox.Enabled = changesOnly.Enabled = grid.Enabled = !value;
        UpdateActions();
        if (message != null) SetStatus(message);
    }

    private void UpdateActions()
    {
        if (openButton == null) return;
        var selected = SelectedEntries();
        var loaded = document != null && !busy;
        openButton.Enabled = !busy;
        openExportFolderButton.Enabled = !busy && lastExportDirectory != null;
        exportSelectedButton.Enabled = loaded && selected.Any(x => x.IsEditable);
        exportAllButton.Enabled = loaded && document!.Entries.Any(x => x.IsEditable);
        replaceButton.Enabled = loaded && selected.Count == 1 && selected[0].IsEditable;
        importButton.Enabled = loaded;
        undoButton.Enabled = loaded && selected.Any(x => staged.ContainsKey(x.Name));
        undoAllButton.Enabled = saveButton.Enabled = loaded && staged.Count > 0;
    }

    private void SetStatus(string text) { status.Text = text; status.ToolTipText = text; }
    private void ShowError(string title, Exception error)
    {
        SetStatus($"{title}：{error.Message}");
        MessageBox.Show(this, error.Message, title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    private void ReleaseAssets()
    {
        before.Asset = null;
        after.Asset = null;
        foreach (var asset in original.Values) asset.Dispose();
        foreach (var asset in staged.Values) asset.Dispose();
        original.Clear();
        staged.Clear();
        errors.Clear();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) ReleaseAssets();
        base.Dispose(disposing);
    }
}
