namespace IconResourceTool.Core;

public static class ImportExportService
{
    public static IReadOnlyList<string> Export(IEnumerable<ResxEntry> entries, string folder,
        IReadOnlyDictionary<string, IconAsset>? staged = null)
    {
        var root = ExportPaths.Normalize(folder);
        var selected = entries.Where(e => e.IsEditable).ToArray();
        if (selected.Length == 0) throw new InvalidOperationException("没有可导出的图标。");
        var items = new List<(string Path, byte[] Data)>();
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in selected)
        {
            var name = ExportFileName(entry);
            var destination = Path.Combine(root, name);
            if (!paths.Add(destination)) throw new IOException($"导出文件名冲突：{name}");
            if (File.Exists(destination) || Directory.Exists(destination))
                throw new IOException($"目标文件已存在，请选择空目录：{name}");
            if (staged != null && staged.TryGetValue(entry.Name, out var replacement))
                items.Add((destination, replacement.ExportBytes));
            else
            {
                using var asset = IconCodec.Decode(entry);
                items.Add((destination, asset.ExportBytes));
            }
        }
        Directory.CreateDirectory(root);
        var created = new List<string>();
        try
        {
            foreach (var item in items)
            {
                using var output = new FileStream(item.Path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                created.Add(item.Path);
                output.Write(item.Data);
            }
            return created;
        }
        catch
        {
            foreach (var path in created)
            {
                try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
            throw;
        }
    }

    public static IReadOnlyList<ImportItem> PrepareImport(IEnumerable<string> files, IReadOnlyList<ResxEntry> entries)
    {
        // A valid resx key is not necessarily a valid Windows file name. Such an
        // unrelated entry must not prevent matching other icons in this batch.
        var fileEntries = new List<(string FileName, ResxEntry Entry)>();
        foreach (var entry in entries.Where(e => e.IsEditable))
        {
            try { fileEntries.Add((ExportFileName(entry), entry)); }
            catch (InvalidDataException) { }
        }
        var matching = fileEntries
            .GroupBy(item => item.FileName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Select(item => item.Entry).ToArray(), StringComparer.OrdinalIgnoreCase);
        var inputs = files.Select(Path.GetFullPath).ToArray();
        var duplicateNames = inputs.GroupBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var result = new List<ImportItem>();
        foreach (var path in inputs)
        {
            var name = Path.GetFileName(path);
            if (duplicateNames.Contains(name))
            {
                result.Add(new(path, null, null, "重复文件名：同一资源有多份候选，未导入。"));
                continue;
            }
            if (!matching.TryGetValue(name, out var candidates))
            {
                result.Add(new(path, null, null, "未匹配：请保留导出时的完整文件名及扩展名。"));
                continue;
            }
            if (candidates.Length != 1)
            {
                result.Add(new(path, null, null, "资源文件名有歧义，未导入。"));
                continue;
            }
            var entry = candidates[0];
            try { result.Add(new(path, entry, IconCodec.FromFile(entry, path), "可替换（应用后仍需保存）")); }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            { result.Add(new(path, entry, null, $"图像无效：{ex.GetBaseException().Message}")); }
        }
        return result;
    }

    public static string ExportFileName(ResxEntry entry)
    {
        var name = entry.Name + entry.Extension;
        if (entry.Name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.Length > 240 ||
            entry.Name.EndsWith('.') || entry.Name.EndsWith(' ') ||
            !string.Equals(Path.GetFileName(name), name, StringComparison.Ordinal))
            throw new InvalidDataException($"资源名称不能直接用作文件名：{entry.Name}");
        var stem = entry.Name.Split('.')[0].ToUpperInvariant();
        if (stem is "CON" or "PRN" or "AUX" or "NUL" ||
            (stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) && stem[3] is >= '1' and <= '9'))
            throw new InvalidDataException($"资源名称是 Windows 保留文件名：{entry.Name}");
        return name;
    }
}
