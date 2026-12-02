using System.Drawing;

namespace IconResourceTool.Core;

public enum ResourceKind { Svg, Bitmap, Other }

public sealed record ResxEntry(string Name, string TypeName, string MimeType, string OriginalValue, ResourceKind Kind)
{
    public bool IsEditable => Kind is ResourceKind.Svg or ResourceKind.Bitmap;
    public string Extension => Kind == ResourceKind.Svg ? ".svg" : ".png";
}

public sealed record SaveResult(bool Changed, string? BackupPath, int ChangedCount);

public sealed class IconAsset : IDisposable
{
    public required ResourceKind Kind { get; init; }
    public required SizeF Size { get; init; }
    public required byte[] ExportBytes { get; init; }
    public required string Base64Value { get; init; }
    public required Bitmap Preview { get; init; }
    public void Dispose() => Preview.Dispose();
}

public sealed record ImportItem(string FilePath, ResxEntry? Entry, IconAsset? Asset, string Message)
{
    public bool Success => Entry != null && Asset != null;
}
