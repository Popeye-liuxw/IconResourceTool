using IconResourceTool.Core;

namespace IconResourceTool.UI;

internal sealed class ExportDialog : Form
{
    private readonly TextBox directoryBox = new()
    {
        Dock = DockStyle.Fill,
        AccessibleName = "导出目录",
        PlaceholderText = @"输入完整目录，例如 D:\Icons\FcMainForm_Icons"
    };
    private readonly Label destination = new()
    {
        Dock = DockStyle.Fill,
        AutoEllipsis = true,
        UseMnemonic = false,
        AccessibleName = "最终导出目录",
        ForeColor = Color.FromArgb(43, 63, 88)
    };
    private readonly Label validation = new() { Dock = DockStyle.Fill, UseMnemonic = false, ForeColor = Color.FromArgb(150, 63, 40) };
    private readonly Button exportButton = new() { Text = "导出", Size = new Size(110, 33) };

    public string ExportDirectory { get; private set; } = string.Empty;

    public ExportDialog(string initialDirectory, int count)
    {
        Text = "设置导出目录";
        Font = new Font("Microsoft YaHei UI", 9F);
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96F, 96F);
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(800, 350);
        MinimumSize = new Size(720, 390);
        ShowInTaskbar = false;
        MinimizeBox = false;
        MaximizeBox = false;
        BackColor = Color.White;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(20),
            ColumnCount = 1,
            RowCount = 7
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 56));
        layout.Controls.Add(new Label
        {
            Text = "导出图标",
            Font = new Font(Font.FontFamily, 13F, FontStyle.Bold),
            Dock = DockStyle.Fill,
            ForeColor = Color.FromArgb(26, 44, 72)
        }, 0, 0);
        layout.Controls.Add(new Label
        {
            Text = $"将导出 {count} 项图标，文件名与资源名称保持一致。",
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft
        }, 0, 1);

        var input = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty };
        input.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 72));
        input.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        input.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 88));
        input.Controls.Add(new Label { Text = "导出目录", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }, 0, 0);
        directoryBox.Margin = new Padding(0, 7, 9, 0);
        input.Controls.Add(directoryBox, 1, 0);
        var browse = new Button { Text = "浏览…", Dock = DockStyle.Fill, Margin = new Padding(0, 5, 0, 4) };
        browse.Click += (_, _) => Browse();
        input.Controls.Add(browse, 2, 0);
        layout.Controls.Add(input, 0, 2);

        destination.Padding = new Padding(0, 7, 0, 0);
        layout.Controls.Add(destination, 0, 3);
        layout.Controls.Add(validation, 0, 4);
        layout.Controls.Add(new Label
        {
            Text = "可输入尚不存在的新目录；仅点击“导出”后才会创建。已有同名文件不会被覆盖。",
            Dock = DockStyle.Fill,
            ForeColor = Color.FromArgb(99, 111, 128)
        }, 0, 5);

        var actions = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            Margin = Padding.Empty,
            Padding = new Padding(0, 6, 0, 0)
        };
        var cancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel, Size = new Size(100, 33) };
        exportButton.Click += (_, _) => AcceptDirectory();
        actions.Controls.Add(cancel);
        actions.Controls.Add(exportButton);
        layout.Controls.Add(actions, 0, 6);
        Controls.Add(layout);
        AcceptButton = exportButton;
        CancelButton = cancel;

        directoryBox.TextChanged += (_, _) => ValidateDirectory();
        directoryBox.Text = initialDirectory;
        ValidateDirectory();
        Shown += (_, _) => { directoryBox.Focus(); directoryBox.SelectAll(); };
    }

    private bool ValidateDirectory()
    {
        try
        {
            var path = ExportPaths.Normalize(directoryBox.Text);
            destination.Text = $"最终导出目录：\r\n{path}";
            validation.ForeColor = Color.FromArgb(77, 100, 85);
            validation.Text = Directory.Exists(path)
                ? "此目录已存在，图标将直接保存到该目录。"
                : "此目录尚不存在，导出时将创建该目录。";
            exportButton.Enabled = true;
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            destination.Text = "最终导出目录：待输入有效的完整目录";
            validation.ForeColor = Color.FromArgb(150, 63, 40);
            validation.Text = ex.Message;
            exportButton.Enabled = false;
            return false;
        }
    }

    private void Browse()
    {
        try
        {
            var initial = ExportPaths.ExistingBrowseDirectory(directoryBox.Text);
            using var picker = new FolderBrowserDialog
            {
                Description = "选择已有文件夹；新目录可返回后直接输入",
                UseDescriptionForTitle = true,
                InitialDirectory = initial,
                SelectedPath = initial,
                ShowNewFolderButton = false
            };
            if (picker.ShowDialog(this) == DialogResult.OK)
                directoryBox.Text = picker.SelectedPath;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            validation.ForeColor = Color.FromArgb(150, 63, 40);
            validation.Text = $"无法浏览目录：{ex.Message}";
        }
    }

    private void AcceptDirectory()
    {
        if (!ValidateDirectory()) return;
        ExportDirectory = ExportPaths.Normalize(directoryBox.Text);
        DialogResult = DialogResult.OK;
        Close();
    }
}
