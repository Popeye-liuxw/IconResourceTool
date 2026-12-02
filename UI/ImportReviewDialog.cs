using IconResourceTool.Core;

namespace IconResourceTool.UI;

internal sealed class ImportReviewDialog : Form
{
    public ImportReviewDialog(IReadOnlyList<ImportItem> items)
    {
        Text = "确认批量导入";
        Font = new Font("Microsoft YaHei UI", 9F);
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(1000, 580);
        MinimumSize = new Size(780, 420);
        ShowInTaskbar = false;
        MinimizeBox = false;
        var valid = items.Count(x => x.Success);
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(20), RowCount = 3, ColumnCount = 1 };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 66));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 55));
        root.Controls.Add(new Label
        {
            Dock = DockStyle.Fill,
            Text = $"可导入 {valid} 项，跳过 {items.Count - valid} 项。\r\n应用后可在主窗口检查替换效果；点击“保存资源”才会写入文件。",
            ForeColor = Color.FromArgb(45, 55, 72), AutoSize = false
        }, 0, 0);
        var grid = new DataGridView
        {
            Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
            AllowUserToResizeRows = false, RowHeadersVisible = false, BackgroundColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = false
        };
        grid.Columns.Add("file", "文件");
        grid.Columns.Add("resource", "匹配资源");
        grid.Columns.Add("result", "结果");
        grid.Columns[0].FillWeight = 32;
        grid.Columns[1].FillWeight = 38;
        grid.Columns[2].FillWeight = 30;
        foreach (var item in items)
        {
            var index = grid.Rows.Add(Path.GetFileName(item.FilePath), item.Entry?.Name ?? "—", item.Message);
            grid.Rows[index].DefaultCellStyle.ForeColor = item.Success ? Color.FromArgb(25, 110, 77) : Color.FromArgb(164, 70, 45);
            grid.Rows[index].Cells[0].ToolTipText = item.FilePath;
        }
        root.Controls.Add(grid, 0, 1);
        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(0, 12, 0, 0) };
        var cancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel, Size = new Size(100, 32) };
        var apply = new Button { Text = $"应用有效项 ({valid})", DialogResult = DialogResult.OK, Enabled = valid > 0, Size = new Size(155, 32) };
        actions.Controls.Add(cancel);
        actions.Controls.Add(apply);
        root.Controls.Add(actions, 0, 2);
        Controls.Add(root);
        AcceptButton = apply;
        CancelButton = cancel;
    }
}
