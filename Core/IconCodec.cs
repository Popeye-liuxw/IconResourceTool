using System.ComponentModel;
using System.Drawing.Imaging;
using System.Xml;
using System.Xml.Linq;
using DevExpress.Utils;
using DevExpress.Utils.Svg;

namespace IconResourceTool.Core;

public static class IconCodec
{
    private const int MaxFileBytes = 16 * 1024 * 1024;
    private static readonly TypeConverter SvgConverter = TypeDescriptor.GetConverter(typeof(SvgImage));
    private static readonly TypeConverter BitmapConverter = TypeDescriptor.GetConverter(typeof(Bitmap));

    public static IconAsset Decode(ResxEntry entry)
    {
        if (!entry.IsEditable) throw new NotSupportedException("此资源不是可编辑的 SVG 或位图。");
        var bytes = Convert.FromBase64String(entry.OriginalValue);
        CheckLength(bytes.Length);
        if (entry.Kind == ResourceKind.Svg)
        {
            var svg = SvgConverter.ConvertFrom(bytes) as SvgImage
                ?? throw new InvalidDataException("资源内容不是 SvgImage。");
            return CreateSvgAsset(svg, entry.OriginalValue);
        }
        using var decoded = BitmapConverter.ConvertFrom(bytes) as Bitmap
            ?? throw new InvalidDataException("资源内容不是 Bitmap。");
        return CreateBitmapAsset(decoded, entry.OriginalValue);
    }

    public static IconAsset FromFile(ResxEntry entry, string filePath)
    {
        if (!entry.IsEditable) throw new NotSupportedException("此资源类型只读。");
        if (!Path.GetExtension(filePath).Equals(entry.Extension, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"{entry.Kind} 资源需要 {entry.Extension} 文件，不能改变原资源类型。");
        var info = new FileInfo(filePath);
        CheckLength(info.Length);
        var bytes = File.ReadAllBytes(filePath);
        if (entry.Kind == ResourceKind.Svg)
        {
            ValidateSvg(bytes);
            using var stream = new MemoryStream(bytes, false);
            var svg = SvgImage.FromStream(stream);
            var serialized = (byte[]?)SvgConverter.ConvertTo(svg, typeof(byte[]))
                ?? throw new InvalidDataException("SVG 资源序列化失败。");
            // Validate the exact payload that will be written to the resource.
            var restored = SvgConverter.ConvertFrom(serialized) as SvgImage
                ?? throw new InvalidDataException("SVG 资源往返校验失败。");
            return CreateSvgAsset(restored, Convert.ToBase64String(serialized));
        }
        ReadOnlySpan<byte> pngHeader = [137, 80, 78, 71, 13, 10, 26, 10];
        if (!bytes.AsSpan().StartsWith(pngHeader)) throw new InvalidDataException("文件不是有效的 PNG 图像。");
        using var input = new MemoryStream(bytes, false);
        using var bitmap = new Bitmap(input);
        CheckDimensions(bitmap.Width, bitmap.Height);
        var serializedBitmap = (byte[]?)BitmapConverter.ConvertTo(bitmap, typeof(byte[]))
            ?? throw new InvalidDataException("位图资源序列化失败。");
        using var roundTrip = BitmapConverter.ConvertFrom(serializedBitmap) as Bitmap
            ?? throw new InvalidDataException("位图资源往返校验失败。");
        return CreateBitmapAsset(roundTrip, Convert.ToBase64String(serializedBitmap));
    }

    private static IconAsset CreateSvgAsset(SvgImage svg, string base64)
    {
        CheckDimensions(svg.Width, svg.Height);
        using var output = new MemoryStream();
        svg.Save(output);
        var export = output.ToArray();
        ValidateSvg(export);
        double scale = Math.Min(512.0 / Math.Max(svg.Width, svg.Height), 4.0);
        using var rendered = new SvgBitmap(svg).Render(null, scale, DefaultBoolean.Default, DefaultBoolean.Default);
        return new IconAsset
        {
            Kind = ResourceKind.Svg,
            Size = new SizeF((float)svg.Width, (float)svg.Height),
            ExportBytes = export,
            Base64Value = base64,
            Preview = new Bitmap(rendered)
        };
    }

    private static IconAsset CreateBitmapAsset(Bitmap bitmap, string base64)
    {
        CheckDimensions(bitmap.Width, bitmap.Height);
        using var output = new MemoryStream();
        bitmap.Save(output, ImageFormat.Png);
        double scale = Math.Min(1.0, 512.0 / Math.Max(bitmap.Width, bitmap.Height));
        return new IconAsset
        {
            Kind = ResourceKind.Bitmap,
            Size = bitmap.Size,
            ExportBytes = output.ToArray(),
            Base64Value = base64,
            Preview = new Bitmap(bitmap, new Size(Math.Max(1, (int)(bitmap.Width * scale)), Math.Max(1, (int)(bitmap.Height * scale))))
        };
    }

    private static void CheckLength(long length)
    {
        if (length <= 0 || length > MaxFileBytes) throw new InvalidDataException("图像文件必须大于 0 且不超过 16 MB。");
    }

    private static void CheckDimensions(double width, double height)
    {
        if (!double.IsFinite(width) || !double.IsFinite(height) || width <= 0 || height <= 0 ||
            width > 8192 || height > 8192 || width * height > 16_777_216)
            throw new InvalidDataException("图像尺寸无效，或超过支持范围（单边 8192、总计 1677 万像素）。");
    }

    private static void ValidateSvg(byte[] bytes)
    {
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = MaxFileBytes };
        using var stream = new MemoryStream(bytes, false);
        using var reader = XmlReader.Create(stream, settings);
        var xml = XDocument.Load(reader);
        if (xml.Root?.Name.LocalName != "svg" ||
            (xml.Root.Name.NamespaceName.Length != 0 && xml.Root.Name.NamespaceName != "http://www.w3.org/2000/svg"))
            throw new InvalidDataException("SVG 文件根元素必须为 svg。");
    }
}
