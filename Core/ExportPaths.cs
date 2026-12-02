namespace IconResourceTool.Core;

/// <summary>Resolves export destinations without creating directories or files.</summary>
public static class ExportPaths
{
    public static string DefaultForResource(string resourcePath)
    {
        var fullPath = Path.GetFullPath(resourcePath);
        return Path.Combine(Path.GetDirectoryName(fullPath)!, Path.GetFileNameWithoutExtension(fullPath) + "_Icons");
    }

    public static string Normalize(string input)
    {
        var path = input?.Trim() ?? "";
        if (path.Length >= 2 && path[0] == '"' && path[^1] == '"')
            path = path[1..^1];
        if (string.IsNullOrWhiteSpace(path))
            throw new ArgumentException("请输入导出目录。");
        path = path.Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar);
        if (!Path.IsPathFullyQualified(path))
            throw new ArgumentException("请输入完整目录路径，例如 D:\\图标导出，或使用“浏览”选择文件夹。");
        if (path.StartsWith(@"\\?\", StringComparison.Ordinal) || path.StartsWith(@"\\.\", StringComparison.Ordinal))
            throw new ArgumentException("请输入普通盘符路径或网络共享目录。");

        // Windows removes trailing dots/spaces in GetFullPath. Reject these
        // before normalization so the export cannot silently change destination.
        ValidateComponents(path);

        string fullPath;
        try { fullPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        { throw new ArgumentException("导出目录路径无效，请检查路径格式。", ex); }

        ValidateComponents(fullPath);

        for (string? current = fullPath; current != null; current = Path.GetDirectoryName(current))
        {
            if (File.Exists(current))
                throw new ArgumentException($"该位置是文件，不能作为导出目录：{current}");
            if (Directory.Exists(current)) break;
        }
        return fullPath;
    }

    private static void ValidateComponents(string path)
    {
        var root = Path.GetPathRoot(path)!;
        foreach (var part in path[root.Length..].Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries))
        {
            if (part is "." or "..") continue;
            var stem = part.Split('.')[0].ToUpperInvariant();
            if (part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || part.EndsWith(' ') || part.EndsWith('.') ||
                stem is "CON" or "PRN" or "AUX" or "NUL" ||
                (stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) && stem[3] is >= '1' and <= '9'))
                throw new ArgumentException($"目录名称无效：{part}");
        }

    }

    public static string ExistingBrowseDirectory(string input)
    {
        try
        {
            for (string? current = Normalize(input); current != null; current = Path.GetDirectoryName(current))
                if (Directory.Exists(current)) return current;
        }
        catch (ArgumentException) { }
        return Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
    }
}
