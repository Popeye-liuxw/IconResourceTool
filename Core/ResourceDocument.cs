using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace IconResourceTool.Core;

/// <summary>
/// A snapshot of a resx file. XML is parsed for validation, but never serialized back:
/// only the character spans inside explicitly selected value elements are replaced.
/// Reload this snapshot after a successful save.
/// </summary>
public sealed class ResourceDocument
{
    private const string ByteArrayMime = "application/x-microsoft.net.object.bytearray.base64";
    private readonly byte[] originalBytes;
    private readonly byte[] preamble;
    private readonly Encoding encoding;
    private readonly string text;
    private readonly Dictionary<string, ValueSlot> slots;

    public string FilePath { get; }
    public string OriginalSha256 { get; }
    public IReadOnlyList<ResxEntry> Entries { get; }

    private ResourceDocument(string path, byte[] bytes, byte[] preamble, Encoding encoding,
        string text, List<ResxEntry> entries, Dictionary<string, ValueSlot> slots)
    {
        FilePath = path;
        originalBytes = bytes;
        this.preamble = preamble;
        this.encoding = encoding;
        this.text = text;
        Entries = entries.AsReadOnly();
        this.slots = slots;
        OriginalSha256 = Convert.ToHexString(SHA256.HashData(bytes));
    }

    public static ResourceDocument Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        string fullPath = Path.GetFullPath(path);
        byte[] bytes = File.ReadAllBytes(fullPath);
        var (encoding, preambleLength) = DetectEncoding(bytes);
        string text;
        try { text = encoding.GetString(bytes, preambleLength, bytes.Length - preambleLength); }
        catch (DecoderFallbackException ex)
        {
            throw new InvalidDataException("资源文件包含无效编码；支持 UTF-8 和 UTF-16。", ex);
        }

        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = 128L * 1024 * 1024
        };
        XDocument xml;
        using (var reader = XmlReader.Create(new StringReader(text), settings))
            xml = XDocument.Load(reader, LoadOptions.PreserveWhitespace);
        if (xml.Root?.Name != XName.Get("root"))
            throw new InvalidDataException("不是支持的 .resx 文件：根元素必须为 root，且不带命名空间。 ");
        ValidateDeclaredEncoding(xml.Declaration?.Encoding, encoding);

        // Prove decoding/re-encoding is lossless before retaining character offsets.
        if (!encoding.GetBytes(text).AsSpan().SequenceEqual(bytes.AsSpan(preambleLength)))
            throw new InvalidDataException("文件编码无法无损往返，已停止打开。 ");

        ElementSpan rootSpan = ReadElementSpans(text);
        var xmlEntries = xml.Root.Elements("data").ToList();
        var entrySpans = rootSpan.Children.Where(n => n.Name == "data").ToList();
        if (xmlEntries.Count != entrySpans.Count)
            throw new InvalidDataException("无法精确定位资源条目。 ");

        var entries = new List<ResxEntry>();
        var slots = new Dictionary<string, ValueSlot>(StringComparer.Ordinal);
        for (int i = 0; i < xmlEntries.Count; i++)
        {
            XElement data = xmlEntries[i];
            string? name = (string?)data.Attribute("name");
            if (string.IsNullOrEmpty(name))
                throw new InvalidDataException("资源条目缺少 name 属性。 ");
            if (slots.ContainsKey(name))
                throw new InvalidDataException($"资源名称重复：{name}");
            var values = data.Elements("value").ToList();
            var valueSpans = entrySpans[i].Children.Where(n => n.Name == "value").ToList();
            if (values.Count != 1 || valueSpans.Count != 1)
                throw new InvalidDataException($"资源 {name} 必须包含唯一的 value 元素。 ");

            string type = (string?)data.Attribute("type") ?? "";
            string mime = (string?)data.Attribute("mimetype") ?? "";
            ResourceKind kind = Classify(type, mime);
            var entry = new ResxEntry(name, type, mime, values[0].Value, kind);
            ElementSpan valueSpan = valueSpans[0];
            if (entry.IsEditable && valueSpan.SelfClosing)
                throw new InvalidDataException($"图像资源 {name} 的 value 为空。 ");
            entries.Add(entry);
            slots.Add(name, new ValueSlot(entry, valueSpan.ContentStart, valueSpan.ContentEnd));
        }

        return new ResourceDocument(fullPath, bytes, bytes[..preambleLength], encoding, text, entries, slots);
    }

    public byte[] BuildUpdatedBytes(IReadOnlyDictionary<string, string> base64Values)
    {
        ArgumentNullException.ThrowIfNull(base64Values);
        var changes = GetChanges(base64Values);
        if (changes.Count == 0)
            return (byte[])originalBytes.Clone();

        var result = new StringBuilder(text);
        // Work from the end so earlier source offsets stay valid.
        foreach (var change in changes.OrderByDescending(c => c.Slot.Start))
        {
            string oldContent = text[change.Slot.Start..change.Slot.End];
            string formatted = FormatValue(oldContent, change.Base64);
            result.Remove(change.Slot.Start, change.Slot.End - change.Slot.Start);
            result.Insert(change.Slot.Start, formatted);
        }
        byte[] body = encoding.GetBytes(result.ToString());
        var output = new byte[preamble.Length + body.Length];
        preamble.CopyTo(output, 0);
        body.CopyTo(output, preamble.Length);
        return output;
    }

    public SaveResult Save(IReadOnlyDictionary<string, string> base64Values)
    {
        ArgumentNullException.ThrowIfNull(base64Values);
        EnsureSourceUnchanged();
        int count = GetChanges(base64Values).Count;
        if (count == 0)
            return new SaveResult(false, null, 0);

        byte[] output = BuildUpdatedBytes(base64Values);
        string folder = Path.GetDirectoryName(FilePath)!;
        string token = Guid.NewGuid().ToString("N");
        string temporary = Path.Combine(folder, $".{Path.GetFileName(FilePath)}.{token}.tmp");
        string backup = FilePath + $".{DateTime.Now:yyyyMMdd-HHmmss-fff}.{token[..8]}.bak";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write,
                       FileShare.None, 65536, FileOptions.WriteThrough))
            {
                stream.Write(output);
                stream.Flush(flushToDisk: true);
            }
            // Check again after writing the temporary file; never overwrite a newer editor save.
            EnsureSourceUnchanged();
            File.Replace(temporary, FilePath, backup);
            return new SaveResult(true, backup, count);
        }
        finally
        {
            // Only clean up the unique temporary file created by this operation.
            if (File.Exists(temporary))
            {
                try { File.Delete(temporary); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }

    private void EnsureSourceUnchanged()
    {
        using var stream = new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        string currentHash = Convert.ToHexString(SHA256.HashData(stream));
        if (!string.Equals(currentHash, OriginalSha256, StringComparison.Ordinal))
            throw new IOException("资源文件已被其他程序修改。请重新打开文件后再导入，避免覆盖外部改动。 ");
    }

    private List<ValueChange> GetChanges(IReadOnlyDictionary<string, string> updates)
    {
        var changes = new List<ValueChange>();
        foreach (var update in updates)
        {
            if (!slots.TryGetValue(update.Key, out ValueSlot? slot))
                throw new InvalidDataException($"找不到资源：{update.Key}");
            if (!slot.Entry.IsEditable)
                throw new InvalidDataException($"资源类型不可替换：{update.Key}");
            byte[] replacement;
            try { replacement = Convert.FromBase64String(update.Value); }
            catch (Exception ex) when (ex is FormatException or ArgumentNullException)
            {
                throw new InvalidDataException($"资源 {update.Key} 的替换内容不是有效的 Base64。", ex);
            }
            if (replacement.Length == 0)
                throw new InvalidDataException($"资源 {update.Key} 的替换内容为空。 ");
            byte[] original;
            try { original = Convert.FromBase64String(slot.Entry.OriginalValue); }
            catch (FormatException ex)
            {
                throw new InvalidDataException($"原资源 {update.Key} 的 Base64 数据损坏。", ex);
            }
            if (!replacement.AsSpan().SequenceEqual(original))
                changes.Add(new ValueChange(slot, Convert.ToBase64String(replacement)));
        }
        return changes;
    }

    private static ResourceKind Classify(string type, string mime)
    {
        string[] parts = type.Split(',').Select(p => p.Trim()).ToArray();
        if (parts[0] == "DevExpress.Utils.Svg.SvgImage")
        {
            if (parts.Length < 2 || parts[1] != "DevExpress.Data.v24.1")
                throw new NotSupportedException("此工具支持 DevExpress 24.1 SVG 资源；当前资源声明为：" + type);
            if (mime == ByteArrayMime)
                return ResourceKind.Svg;
        }
        if (parts[0] == "System.Drawing.Bitmap" && mime == ByteArrayMime)
            return ResourceKind.Bitmap;
        return ResourceKind.Other;
    }

    private static (Encoding Encoding, int PreambleLength) DetectEncoding(byte[] bytes)
    {
        if (bytes.Length >= 4 && (bytes.AsSpan(0, 4).SequenceEqual(new byte[] { 0xff, 0xfe, 0, 0 }) ||
                                 bytes.AsSpan(0, 4).SequenceEqual(new byte[] { 0, 0, 0xfe, 0xff })))
            throw new NotSupportedException("不支持 UTF-32 资源文件，请使用 UTF-8 或 UTF-16。 ");
        if (bytes.AsSpan().StartsWith(new byte[] { 0xef, 0xbb, 0xbf }))
            return (new UTF8Encoding(false, true), 3);
        if (bytes.AsSpan().StartsWith(new byte[] { 0xff, 0xfe }))
            return (new UnicodeEncoding(false, false, true), 2);
        if (bytes.AsSpan().StartsWith(new byte[] { 0xfe, 0xff }))
            return (new UnicodeEncoding(true, false, true), 2);
        if (bytes.Length >= 2 && bytes[1] == 0 && IsXmlStart(bytes[0]))
            return (new UnicodeEncoding(false, false, true), 0);
        if (bytes.Length >= 2 && bytes[0] == 0 && IsXmlStart(bytes[1]))
            return (new UnicodeEncoding(true, false, true), 0);
        return (new UTF8Encoding(false, true), 0);
    }

    private static bool IsXmlStart(byte value) => value is (byte)'<' or 9 or 10 or 13 or 32;

    private static void ValidateDeclaredEncoding(string? declaration, Encoding actual)
    {
        if (string.IsNullOrWhiteSpace(declaration)) return;
        string declared = declaration.ToLowerInvariant();
        bool valid = actual.CodePage switch
        {
            65001 => declared is "utf-8" or "utf8",
            1200 => declared is "utf-16" or "utf-16le",
            1201 => declared is "utf-16" or "utf-16be",
            _ => false
        };
        if (!valid)
            throw new NotSupportedException($"XML 声明的编码 {declaration} 与实际编码不兼容；支持 UTF-8、UTF-16LE 和 UTF-16BE。 ");
    }

    private static string FormatValue(string oldContent, string base64)
    {
        string leading = Regex.Match(oldContent, @"\A\s*").Value;
        string trailing = Regex.Match(oldContent, @"\s*\z").Value;
        if (!oldContent.Contains('\n') && !oldContent.Contains('\r'))
            return leading + base64 + trailing;
        string newline = oldContent.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" :
            oldContent.Contains('\n') ? "\n" : "\r";
        int lastNewline = Math.Max(leading.LastIndexOf('\n'), leading.LastIndexOf('\r'));
        string indent = lastNewline >= 0 ? leading[(lastNewline + 1)..] : leading;
        string? firstLine = oldContent.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Trim()).FirstOrDefault(s => s.Length > 0);
        int width = firstLine?.Length is >= 16 and <= 256 ? firstLine.Length : 80;
        var chunks = new List<string>();
        for (int i = 0; i < base64.Length; i += width)
            chunks.Add(base64.Substring(i, Math.Min(width, base64.Length - i)));
        return leading + string.Join(newline + indent, chunks) + trailing;
    }

    // A lexical pass records source positions only. XmlReader has already validated the XML.
    // Comments, CDATA and processing instructions can contain '<' and must be skipped intact.
    private static ElementSpan ReadElementSpans(string source)
    {
        var stack = new Stack<ElementSpan>();
        ElementSpan? root = null;
        int position = 0;
        while ((position = source.IndexOf('<', position)) >= 0)
        {
            if (source.AsSpan(position).StartsWith("<!--"))
            {
                position = EndOf(source, "-->", position + 4);
                continue;
            }
            if (source.AsSpan(position).StartsWith("<![CDATA["))
            {
                position = EndOf(source, "]]>", position + 9);
                continue;
            }
            if (source.AsSpan(position).StartsWith("<?"))
            {
                position = EndOf(source, "?>", position + 2);
                continue;
            }
            if (position + 1 >= source.Length || source[position + 1] == '!')
                throw new InvalidDataException("不支持的 XML 声明。 ");
            bool closing = source[position + 1] == '/';
            int nameStart = position + (closing ? 2 : 1);
            int nameEnd = nameStart;
            while (nameEnd < source.Length && !char.IsWhiteSpace(source[nameEnd]) &&
                   source[nameEnd] is not ('/' or '>')) nameEnd++;
            string name = source[nameStart..nameEnd];
            int end = nameEnd;
            char quote = '\0';
            for (; end < source.Length; end++)
            {
                char ch = source[end];
                if (quote != '\0') { if (ch == quote) quote = '\0'; }
                else if (ch is '\'' or '"') quote = ch;
                else if (ch == '>') break;
            }
            if (end == source.Length) throw new InvalidDataException("XML 标签未闭合。 ");
            if (closing)
            {
                if (!stack.TryPop(out ElementSpan? node) || node.Name != name)
                    throw new InvalidDataException("XML 标签不匹配。 ");
                node.ContentEnd = position;
            }
            else
            {
                bool selfClosing = source[end - 1] == '/';
                var node = new ElementSpan(name, end + 1, selfClosing);
                if (stack.TryPeek(out ElementSpan? parent)) parent.Children.Add(node);
                else if (root == null) root = node;
                else throw new InvalidDataException("XML 包含多个根元素。 ");
                if (!selfClosing) stack.Push(node);
            }
            position = end + 1;
        }
        if (root == null || stack.Count != 0)
            throw new InvalidDataException("XML 结构不完整。 ");
        return root;
    }

    private static int EndOf(string source, string token, int start)
    {
        int end = source.IndexOf(token, start, StringComparison.Ordinal);
        if (end < 0) throw new InvalidDataException("XML 区段未闭合。 ");
        return end + token.Length;
    }

    private sealed record ValueSlot(ResxEntry Entry, int Start, int End);
    private sealed record ValueChange(ValueSlot Slot, string Base64);
    private sealed class ElementSpan(string name, int start, bool selfClosing)
    {
        public string Name { get; } = name;
        public int ContentStart { get; } = start;
        public int ContentEnd { get; set; } = start;
        public bool SelfClosing { get; } = selfClosing;
        public List<ElementSpan> Children { get; } = new();
    }
}
