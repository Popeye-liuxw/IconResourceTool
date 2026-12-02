using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using IconResourceTool.Core;

namespace IconResourceTool.Verification;

/// <summary>Runs against copies only; the supplied source and its designer are never written.</summary>
public static class SelfTests
{
    private static readonly Regex DataPattern = new(@"<data\b(?<attributes>[^>]*)>(?<body>.*?)</data\s*>", RegexOptions.Singleline);
    private static readonly Regex NamePattern = new("\\bname\\s*=\\s*(?:\"(?<name>[^\"]*)\"|'(?<name>[^']*)')", RegexOptions.Singleline);
    private static readonly Regex ValuePattern = new(@"<value(?:\s[^>]*)?>(?<content>.*?)</value\s*>", RegexOptions.Singleline);
    private const string TestSvg = "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"18\" height=\"18\" viewBox=\"0 0 18 18\"><path fill=\"#1464C0\" d=\"M2 2h14v14H2z\"/><path fill=\"#FFFFFF\" d=\"M5 8h8v2H5z\"/></svg>";

    public static int Run(string sourceResx, string outputDirectory)
    {
        var log = new List<string>();
        int passed = 0, failed = 0;
        byte[]? sourceBefore = null;
        string? sourcePath = null;
        var protectedFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        Directory.CreateDirectory(outputDirectory);
        string runDirectory = Path.Combine(Path.GetFullPath(outputDirectory), "run-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(runDirectory);

        void Report(string line)
        {
            log.Add(line);
            Console.WriteLine(line);
        }

        void Check(string name, Action action)
        {
            try
            {
                action();
                passed++;
                Report("PASS " + name);
            }
            catch (Exception ex)
            {
                failed++;
                Report("FAIL " + name + ": " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        string CopySource(string name)
        {
            string copy = Path.Combine(runDirectory, name + ".resx");
            File.WriteAllBytes(copy, sourceBefore!);
            return copy;
        }

        try
        {
            sourcePath = Path.GetFullPath(sourceResx);
            sourceBefore = File.ReadAllBytes(sourcePath);
            protectedFiles.Add(sourcePath, sourceBefore);
            string baseName = Path.Combine(Path.GetDirectoryName(sourcePath)!, Path.GetFileNameWithoutExtension(sourcePath));
            foreach (string candidate in new[] { baseName + ".Designer.cs", baseName + ".designer.cs", baseName + ".cs" })
                if (File.Exists(candidate) && !protectedFiles.ContainsKey(candidate))
                    protectedFiles.Add(candidate, File.ReadAllBytes(candidate));

            Report("Source: " + sourcePath);
            Report("Source SHA256: " + Hash(sourceBefore));
            Report("Test copies: " + runDirectory);
            var document = ResourceDocument.Load(sourcePath);
            var editable = document.Entries.Where(e => e.IsEditable).ToArray();
            Report($"Resources: {document.Entries.Count}; SVG: {editable.Count(e => e.Kind == ResourceKind.Svg)}; Bitmap: {editable.Count(e => e.Kind == ResourceKind.Bitmap)}; Other: {document.Entries.Count(e => !e.IsEditable)}");
            Require(editable.Length > 0, "The source has no editable images.");

            Check("Load records the original file hash and unique resource keys", () =>
            {
                Require(string.Equals(document.OriginalSha256, Hash(sourceBefore), StringComparison.OrdinalIgnoreCase), "OriginalSha256 differs from the source bytes.");
                Require(document.Entries.Select(e => e.Name).Distinct(StringComparer.Ordinal).Count() == document.Entries.Count, "Resource names are not unique.");
            });

            Check("Every real SVG and Bitmap decodes, renders, and exports", () =>
            {
                var errors = new List<string>();
                foreach (var entry in editable)
                {
                    try
                    {
                        using var asset = IconCodec.Decode(entry);
                        ValidateAsset(entry, asset);
                    }
                    catch (Exception ex) { errors.Add(entry.Name + ": " + ex.Message); }
                }
                Require(errors.Count == 0, string.Join(Environment.NewLine, errors));
            });

            Check("Export/import round trip preserves every image and its rendered pixels", () =>
            {
                string folder = Path.Combine(runDirectory, "roundtrip");
                Directory.CreateDirectory(folder);
                var paths = ImportExportService.Export(editable, folder);
                Require(paths.Count == editable.Length, "Export did not return one image per editable resource.");
                var imports = ImportExportService.PrepareImport(paths, document.Entries);
                try
                {
                    Require(imports.Count == editable.Length, "Import result count differs from the export count.");
                    Require(imports.All(i => i.Success), string.Join(Environment.NewLine, imports.Where(i => !i.Success).Select(i => i.FilePath + ": " + i.Message)));
                    Require(imports.Select(i => i.Entry!.Name).Distinct(StringComparer.Ordinal).Count() == editable.Length, "The round trip matched a resource more than once.");
                    foreach (var item in imports)
                    {
                        using var original = IconCodec.Decode(item.Entry!);
                        ValidateAsset(item.Entry!, item.Asset!);
                        AssertPixelsEqual(original.Preview, item.Asset!.Preview, item.Entry!.Name);
                        using var decodedAgain = IconCodec.Decode(item.Entry with { OriginalValue = item.Asset.Base64Value });
                        AssertPixelsEqual(item.Asset.Preview, decodedAgain.Preview, item.Entry.Name + " serialized round trip");
                    }
                }
                finally { DisposeImports(imports); }
            });

            var svgEntry = editable.FirstOrDefault(e => e.Kind == ResourceKind.Svg)
                ?? throw new InvalidOperationException("The verification source must contain at least one SVG.");
            var bitmapEntry = editable.FirstOrDefault(e => e.Kind == ResourceKind.Bitmap)
                ?? throw new InvalidOperationException("The verification source must contain at least one Bitmap.");
            string fixtureDirectory = Path.Combine(runDirectory, "fixtures");
            Directory.CreateDirectory(fixtureDirectory);
            string svgPath = Path.Combine(fixtureDirectory, svgEntry.Name + ".svg");
            string bitmapPath = Path.Combine(fixtureDirectory, bitmapEntry.Name + ".png");
            File.WriteAllText(svgPath, TestSvg, new UTF8Encoding(false));
            using (var bitmap = new Bitmap(19, 17, PixelFormat.Format32bppArgb))
            {
                using var graphics = Graphics.FromImage(bitmap);
                graphics.Clear(Color.Transparent);
                using var brush = new SolidBrush(Color.FromArgb(180, 28, 122, 198));
                graphics.FillRectangle(brush, 2, 2, 14, 12);
                bitmap.Save(bitmapPath, ImageFormat.Png);
            }
            using var newSvg = IconCodec.FromFile(svgEntry, svgPath);
            using var newBitmap = IconCodec.FromFile(bitmapEntry, bitmapPath);
            var oneChange = new Dictionary<string, string>(StringComparer.Ordinal) { [svgEntry.Name] = newSvg.Base64Value };
            var twoChanges = new Dictionary<string, string>(oneChange, StringComparer.Ordinal) { [bitmapEntry.Name] = newBitmap.Base64Value };

            Check("One SVG replacement preserves every byte outside its value", () =>
            {
                var updated = document.BuildUpdatedBytes(oneChange);
                Require(!sourceBefore.SequenceEqual(updated), "The replacement did not change the source.");
                AssertNonTargetBytesEqual(sourceBefore, updated, oneChange.Keys);
            });

            Check("Mixed SVG/Bitmap replacement preserves every non-target byte", () =>
            {
                var updated = document.BuildUpdatedBytes(twoChanges);
                AssertNonTargetBytesEqual(sourceBefore, updated, twoChanges.Keys);
            });

            Check("UTF-8/UTF-16, BOM, and existing line endings survive replacement", () =>
            {
                string originalText = DecodeText(sourceBefore).Text.Replace("\r\n", "\n").Replace("\r", "\n");
                var variants = new[]
                {
                    (Name: "utf8-no-bom-lf", Encoding: (Encoding)new UTF8Encoding(false, true), NewLine: "\n", Declaration: "utf-8"),
                    (Name: "utf8-bom-crlf", Encoding: (Encoding)new UTF8Encoding(true, true), NewLine: "\r\n", Declaration: "utf-8"),
                    (Name: "utf16le-bom-crlf", Encoding: (Encoding)new UnicodeEncoding(false, true, true), NewLine: "\r\n", Declaration: "utf-16"),
                    (Name: "utf16be-bom-lf", Encoding: (Encoding)new UnicodeEncoding(true, true, true), NewLine: "\n", Declaration: "utf-16"),
                };
                foreach (var variant in variants)
                {
                    string variantText = Regex.Replace(originalText, "(<\\?xml[^>]*encoding\\s*=\\s*[\"'])[^\"']+", "$1" + variant.Declaration, RegexOptions.IgnoreCase).Replace("\n", variant.NewLine);
                    byte[] before = EncodeText(variantText, variant.Encoding, variant.Encoding.GetPreamble());
                    string path = Path.Combine(runDirectory, variant.Name + ".resx");
                    File.WriteAllBytes(path, before);
                    var variantDocument = ResourceDocument.Load(path);
                    byte[] after = variantDocument.BuildUpdatedBytes(twoChanges);
                    AssertNonTargetBytesEqual(before, after, twoChanges.Keys);
                    Require(DecodeText(before).Preamble.SequenceEqual(DecodeText(after).Preamble), variant.Name + " BOM changed.");
                    File.WriteAllBytes(path, after);
                    var loaded = ResourceDocument.Load(path);
                    using var decoded = IconCodec.Decode(loaded.Entries.Single(e => e.Name == svgEntry.Name));
                    AssertPixelsEqual(newSvg.Preview, decoded.Preview, variant.Name);
                }
            });

            Check("Save creates an exact backup and a readable two-resource update", () =>
            {
                string copy = CopySource("save-backup");
                var copyDocument = ResourceDocument.Load(copy);
                var result = copyDocument.Save(twoChanges);
                Require(result.Changed && result.ChangedCount == 2, "Save result did not report two changed resources.");
                Require(result.BackupPath != null && File.Exists(result.BackupPath), "Save did not create a backup.");
                Require(sourceBefore.SequenceEqual(File.ReadAllBytes(result.BackupPath!)), "The backup differs from the exact original bytes.");
                var saved = File.ReadAllBytes(copy);
                AssertNonTargetBytesEqual(sourceBefore, saved, twoChanges.Keys);
                var reloaded = ResourceDocument.Load(copy);
                using var svg = IconCodec.Decode(reloaded.Entries.Single(e => e.Name == svgEntry.Name));
                using var bitmap = IconCodec.Decode(reloaded.Entries.Single(e => e.Name == bitmapEntry.Name));
                AssertPixelsEqual(newSvg.Preview, svg.Preview, svgEntry.Name);
                AssertPixelsEqual(newBitmap.Preview, bitmap.Preview, bitmapEntry.Name);
            });

            Check("Empty and unchanged saves leave bytes, timestamp, and directory unchanged", () =>
            {
                string copy = CopySource("no-change");
                File.SetLastWriteTimeUtc(copy, new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc));
                DateTime timeBefore = File.GetLastWriteTimeUtc(copy);
                string[] filesBefore = Directory.GetFiles(runDirectory).OrderBy(p => p, StringComparer.Ordinal).ToArray();
                var copyDocument = ResourceDocument.Load(copy);
                foreach (var changes in new[]
                {
                    new Dictionary<string, string>(),
                    new Dictionary<string, string> { [svgEntry.Name] = svgEntry.OriginalValue },
                    new Dictionary<string, string> { [svgEntry.Name] = Convert.ToBase64String(Convert.FromBase64String(svgEntry.OriginalValue)) },
                })
                {
                    var result = copyDocument.Save(changes);
                    Require(!result.Changed && result.ChangedCount == 0 && result.BackupPath == null, "An unchanged save reported a write or backup.");
                }
                Require(sourceBefore.SequenceEqual(File.ReadAllBytes(copy)), "An unchanged save altered bytes.");
                Require(timeBefore == File.GetLastWriteTimeUtc(copy), "An unchanged save rewrote the file.");
                Require(filesBefore.SequenceEqual(Directory.GetFiles(runDirectory).OrderBy(p => p, StringComparer.Ordinal)), "An unchanged save created an extra file.");
            });

            Check("External changes reject saving and remain untouched", () =>
            {
                string copy = CopySource("external-change");
                var copyDocument = ResourceDocument.Load(copy);
                var text = DecodeText(sourceBefore);
                byte[] externalBytes = EncodeText(text.Text + "\r\n<!-- external change -->", text.Encoding, text.Preamble);
                File.WriteAllBytes(copy, externalBytes);
                string[] filesBefore = Directory.GetFiles(runDirectory).OrderBy(p => p, StringComparer.Ordinal).ToArray();
                ExpectRejected(() => copyDocument.Save(oneChange), "Save accepted an externally modified file.");
                Require(externalBytes.SequenceEqual(File.ReadAllBytes(copy)), "Rejected save overwrote the external change.");
                Require(filesBefore.SequenceEqual(Directory.GetFiles(runDirectory).OrderBy(p => p, StringComparer.Ordinal)), "Rejected save left an extra file.");
            });

            Check("Staged exports contain the replacement image", () =>
            {
                string folder = Path.Combine(runDirectory, "staged-export");
                Directory.CreateDirectory(folder);
                var paths = ImportExportService.Export(new[] { svgEntry }, folder, new Dictionary<string, IconAsset> { [svgEntry.Name] = newSvg });
                Require(paths.Count == 1 && newSvg.ExportBytes.SequenceEqual(File.ReadAllBytes(paths[0])), "Export ignored the staged replacement.");
            });

            Check("The default export path is beside the resource and creates nothing", () =>
            {
                string copy = CopySource("默认 路径");
                string expectedDirectory = Path.Combine(runDirectory, "默认 路径_Icons");
                string[] before = Directory.GetFileSystemEntries(runDirectory).OrderBy(p => p, StringComparer.Ordinal).ToArray();
                string actual = ExportPaths.DefaultForResource(copy);
                Require(string.Equals(actual, expectedDirectory, StringComparison.OrdinalIgnoreCase), "The default path is not the resource's sibling <stem>_Icons directory.");
                Require(!Directory.Exists(expectedDirectory), "Computing the default path created a directory.");
                Require(before.SequenceEqual(Directory.GetFileSystemEntries(runDirectory).OrderBy(p => p, StringComparer.Ordinal)), "Computing the default path changed the filesystem.");
            });

            Check("Quoted Chinese paths with spaces export directly into the chosen new directory", () =>
            {
                string newRoot = Path.Combine(runDirectory, "美工 素材");
                string expectedDirectory = Path.Combine(newRoot, "第一版 图标", "最终 导出");
                string input = "  \"" + expectedDirectory + "\"  ";
                string normalized = ExportPaths.Normalize(input);
                Require(string.Equals(normalized, expectedDirectory, StringComparison.OrdinalIgnoreCase), "The quoted absolute path was not normalized to the requested directory.");
                Require(!Directory.Exists(newRoot), "Path normalization created part of the new directory tree.");
                var paths = ImportExportService.Export(new[] { svgEntry, bitmapEntry }, input);
                string[] expectedFiles =
                {
                    Path.Combine(expectedDirectory, svgEntry.Name + ".svg"),
                    Path.Combine(expectedDirectory, bitmapEntry.Name + ".png"),
                };
                Require(paths.Count == 2 && expectedFiles.All(File.Exists), "Export did not write both images directly into the requested directory.");
                Require(paths.All(p => string.Equals(Path.GetDirectoryName(p), expectedDirectory, StringComparison.OrdinalIgnoreCase)), "Export added an unexpected directory level.");
                Require(Directory.GetDirectories(expectedDirectory).Length == 0, "Export created an extra subdirectory inside the selected destination.");
                Require(expectedFiles.OrderBy(p => p, StringComparer.OrdinalIgnoreCase).SequenceEqual(
                    Directory.GetFiles(expectedDirectory, "*", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.OrdinalIgnoreCase), StringComparer.OrdinalIgnoreCase),
                    "The exported files do not match the requested destination exactly.");
            });

            Check("Resolving a destination and browsing before cancellation creates nothing", () =>
            {
                string expectedExistingParent = Path.Combine(runDirectory, "已有 浏览目录");
                Directory.CreateDirectory(expectedExistingParent);
                string candidate = Path.Combine(expectedExistingParent, "取消的 新目录", "图标");
                string input = "  \"" + candidate + "\"  ";
                string[] before = Directory.GetFileSystemEntries(expectedExistingParent, "*", SearchOption.AllDirectories);
                string normalized = ExportPaths.Normalize(input);
                string browseDirectory = ExportPaths.ExistingBrowseDirectory(input);
                Require(string.Equals(normalized, candidate, StringComparison.OrdinalIgnoreCase), "The pending destination changed during normalization.");
                Require(string.Equals(browseDirectory, expectedExistingParent, StringComparison.OrdinalIgnoreCase), "Browse did not start at the nearest existing parent.");
                // Cancellation stops here: neither path helper may create the prospective destination.
                Require(!Directory.Exists(candidate), "Resolving the canceled destination created it.");
                Require(before.SequenceEqual(Directory.GetFileSystemEntries(expectedExistingParent, "*", SearchOption.AllDirectories)), "The canceled path flow left filesystem entries behind.");
            });

            Check("Blank, relative, and file-blocked export paths are rejected without residue", () =>
            {
                string folder = Path.Combine(runDirectory, "path-rejections");
                Directory.CreateDirectory(folder);
                string blockedFile = Path.Combine(folder, "existing-file");
                byte[] blockedBytes = Encoding.UTF8.GetBytes("An existing file is not an export directory.");
                File.WriteAllBytes(blockedFile, blockedBytes);
                string[] before = Directory.GetFileSystemEntries(folder, "*", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.Ordinal).ToArray();
                string originalCurrentDirectory = Environment.CurrentDirectory;
                try
                {
                    // Keep even an incorrectly accepted relative path within the disposable test directory.
                    Environment.CurrentDirectory = folder;
                    foreach (string input in new[] { "", "   ", "\"   \"", "relative output", Path.Combine("relative parent", "icons"), blockedFile, Path.Combine(blockedFile, "child", "icons") })
                    {
                        ExpectRejected(() => ExportPaths.Normalize(input), "Normalize accepted an invalid export destination: " + input);
                        ExpectRejected(() => ImportExportService.Export(new[] { svgEntry }, input), "Export accepted an invalid destination: " + input);
                        Require(blockedBytes.SequenceEqual(File.ReadAllBytes(blockedFile)), "Rejected export altered the blocking file.");
                        Require(before.SequenceEqual(Directory.GetFileSystemEntries(folder, "*", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.Ordinal)), "Rejected export left filesystem entries behind: " + input);
                    }
                }
                finally { Environment.CurrentDirectory = originalCurrentDirectory; }
            });

            Check("Windows path aliases cannot silently redirect an export", () =>
            {
                string candidate = Path.Combine(runDirectory, "精确目标");
                foreach (string input in new[]
                {
                    candidate + ".", "\"" + candidate + " \"",
                    "//?/" + candidate.Replace('\\', '/'), "//./" + candidate.Replace('\\', '/')
                })
                    ExpectRejected(() => ExportPaths.Normalize(input), "A rewritten or device destination was accepted: " + input);
                Require(!Directory.Exists(candidate), "Path alias validation created the canonical destination.");
            });

            Check("Export collisions reject the batch and preserve existing files", () =>
            {
                string folder = Path.Combine(runDirectory, "export-collision");
                Directory.CreateDirectory(folder);
                string existingPath = Path.Combine(folder, svgEntry.Name + ".svg");
                byte[] existingBytes = Encoding.UTF8.GetBytes("Existing artwork must not be overwritten.");
                File.WriteAllBytes(existingPath, existingBytes);
                string[] filesBefore = Directory.GetFiles(folder).OrderBy(p => p, StringComparer.Ordinal).ToArray();
                // Put the collision last to also catch exports that write earlier items before preflight.
                ExpectRejected(() => ImportExportService.Export(new[] { bitmapEntry, svgEntry }, "  \"" + folder + "\"  "), "Export accepted an existing destination file.");
                Require(existingBytes.SequenceEqual(File.ReadAllBytes(existingPath)), "Export overwrote the existing artwork.");
                Require(filesBefore.SequenceEqual(Directory.GetFiles(folder).OrderBy(p => p, StringComparer.Ordinal)), "Rejected export left a partially exported batch.");
            });

            Check("Damaged SVG and invalid PNG are reported as failed imports", () =>
            {
                string folder = Path.Combine(runDirectory, "invalid-images");
                Directory.CreateDirectory(folder);
                string damagedSvg = Path.Combine(folder, svgEntry.Name + ".svg");
                string damagedPng = Path.Combine(folder, bitmapEntry.Name + ".png");
                File.WriteAllText(damagedSvg, "<svg xmlns=\"http://www.w3.org/2000/svg\"><path", new UTF8Encoding(false));
                File.WriteAllText(damagedPng, "This is not a PNG image.", new UTF8Encoding(false));
                AssertImportFailures(ImportExportService.PrepareImport(new[] { damagedSvg, damagedPng }, document.Entries), 2);
            });

            Check("Unknown filenames cannot match a resource", () =>
            {
                string unknown = Path.Combine(fixtureDirectory, "__unknown_resource_" + Guid.NewGuid().ToString("N") + ".svg");
                File.WriteAllText(unknown, TestSvg, new UTF8Encoding(false));
                AssertImportFailures(ImportExportService.PrepareImport(new[] { unknown }, document.Entries), 1);
            });

            Check("Unrelated non-exportable resource names do not block valid imports", () =>
            {
                var entries = document.Entries.Concat(new[]
                {
                    svgEntry with { Name = "unrelated/invalid.ImageOptions.SvgImage" },
                    svgEntry with { Name = "unrelated:invalid.ImageOptions.SvgImage" },
                }).ToArray();
                var imports = ImportExportService.PrepareImport(new[] { svgPath }, entries);
                try
                {
                    Require(imports.Count == 1 && imports[0].Success, "An unrelated invalid filename prevented a normal image from matching.");
                    Require(imports[0].Entry!.Name == svgEntry.Name, "The valid image matched the wrong resource.");
                    ValidateAsset(svgEntry, imports[0].Asset!);
                }
                finally { DisposeImports(imports); }
            });

            Check("Duplicate imports cannot silently choose a replacement", () =>
            {
                string folder = Path.Combine(runDirectory, "duplicate-import");
                Directory.CreateDirectory(folder);
                string duplicate = Path.Combine(folder, Path.GetFileName(svgPath));
                File.Copy(svgPath, duplicate);
                AssertImportFailures(ImportExportService.PrepareImport(new[] { svgPath, duplicate }, document.Entries), 2);
            });

            Check("Unknown and Other resource keys cannot be modified", () =>
            {
                ExpectRejected(() => document.BuildUpdatedBytes(new Dictionary<string, string> { ["__unknown_key__"] = newSvg.Base64Value }), "An unknown key was accepted.");
                var other = document.Entries.FirstOrDefault(e => !e.IsEditable)
                    ?? throw new InvalidOperationException("The verification source must contain an Other resource.");
                ExpectRejected(() => document.BuildUpdatedBytes(new Dictionary<string, string> { [other.Name] = newSvg.Base64Value }), "An Other resource was accepted for modification.");
            });

            Check("Duplicate XML resource keys are rejected", () =>
            {
                var text = DecodeText(sourceBefore);
                string node = DataPattern.Matches(text.Text).Cast<Match>().Single(m => GetResourceName(m) == svgEntry.Name).Value;
                int rootEnd = text.Text.LastIndexOf("</root>", StringComparison.Ordinal);
                Require(rootEnd >= 0, "The source root closing tag was not found.");
                string path = Path.Combine(runDirectory, "duplicate-key.resx");
                File.WriteAllBytes(path, EncodeText(text.Text.Insert(rootEnd, node + "\r\n"), text.Encoding, text.Preamble));
                ExpectRejected(() => ResourceDocument.Load(path), "A duplicate resource key was accepted.");
            });

            Check("XML documents with DTD declarations are rejected", () =>
            {
                var text = DecodeText(sourceBefore);
                int rootStart = text.Text.IndexOf("<root", StringComparison.Ordinal);
                Require(rootStart >= 0, "The source root opening tag was not found.");
                string path = Path.Combine(runDirectory, "dtd.resx");
                File.WriteAllBytes(path, EncodeText(text.Text.Insert(rootStart, "<!DOCTYPE root [<!ENTITY harmless 'test'>]>\r\n"), text.Encoding, text.Preamble));
                ExpectRejected(() => ResourceDocument.Load(path), "A DTD declaration was accepted.");
            });
        }
        catch (Exception ex)
        {
            failed++;
            Report("FAIL Test setup or dependent fixtures: " + ex);
        }
        finally
        {
            foreach (var item in protectedFiles)
                Check("Original file unchanged: " + item.Key, () => Require(item.Value.SequenceEqual(File.ReadAllBytes(item.Key)), "The original file was changed."));
            Report($"RESULT: {(failed == 0 ? "PASS" : "FAIL")}; passed={passed}; failed={failed}");
            File.WriteAllLines(Path.Combine(Path.GetFullPath(outputDirectory), "report.txt"), log, new UTF8Encoding(true));
        }
        return failed == 0 ? 0 : 1;
    }

    private static void ValidateAsset(ResxEntry entry, IconAsset asset)
    {
        Require(asset.Kind == entry.Kind, entry.Name + " decoded as the wrong resource type.");
        Require(asset.Size.Width > 0 && asset.Size.Height > 0, entry.Name + " has invalid dimensions.");
        Require(asset.ExportBytes.Length > 0 && Convert.FromBase64String(asset.Base64Value).Length > 0, entry.Name + " has an empty export or serialized payload.");
        Require(asset.Preview.Width > 0 && asset.Preview.Height > 0, entry.Name + " has an empty preview.");
        using var stream = new MemoryStream();
        asset.Preview.Save(stream, ImageFormat.Png);
        Require(stream.Length > 0, entry.Name + " preview cannot be rendered to PNG.");
    }

    private static void AssertPixelsEqual(Bitmap expected, Bitmap actual, string description)
    {
        Require(expected.Size == actual.Size, description + " preview dimensions changed.");
        for (int y = 0; y < expected.Height; y++)
            for (int x = 0; x < expected.Width; x++)
                Require(expected.GetPixel(x, y).ToArgb() == actual.GetPixel(x, y).ToArgb(), description + $" changed pixel ({x},{y}).");
    }

    private static void AssertImportFailures(IReadOnlyList<ImportItem> imports, int expectedCount)
    {
        try
        {
            Require(imports.Count == expectedCount, "Import omitted an input result.");
            Require(imports.All(i => !i.Success && i.Asset == null && !string.IsNullOrWhiteSpace(i.Message)), "An invalid or ambiguous import was accepted without an error.");
        }
        finally { DisposeImports(imports); }
    }

    private static void DisposeImports(IEnumerable<ImportItem> imports)
    {
        foreach (var asset in imports.Select(i => i.Asset).Where(a => a != null).Distinct())
            asset!.Dispose();
    }

    private static void AssertNonTargetBytesEqual(byte[] before, byte[] after, IEnumerable<string> keys)
    {
        var names = new HashSet<string>(keys, StringComparer.Ordinal);
        Require(NormalizeTargetValues(before, names).SequenceEqual(NormalizeTargetValues(after, names)), "Bytes outside the target value contents changed.");
    }

    private static byte[] NormalizeTargetValues(byte[] bytes, HashSet<string> keys)
    {
        var text = DecodeText(bytes);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        string normalized = DataPattern.Replace(text.Text, match =>
        {
            string name = GetResourceName(match);
            if (!keys.Contains(name)) return match.Value;
            Require(seen.Add(name), "The comparison found a duplicate resource key: " + name);
            Match value = ValuePattern.Match(match.Value);
            Require(value.Success, "The comparison could not find the target value: " + name);
            Group content = value.Groups["content"];
            return match.Value[..content.Index] + "__TARGET_VALUE__" + match.Value[(content.Index + content.Length)..];
        });
        Require(seen.SetEquals(keys), "The comparison could not locate every requested target value.");
        return EncodeText(normalized, text.Encoding, text.Preamble);
    }

    private static string GetResourceName(Match dataMatch)
    {
        Match name = NamePattern.Match(dataMatch.Groups["attributes"].Value);
        return name.Success ? WebUtility.HtmlDecode(name.Groups["name"].Value) : string.Empty;
    }

    private static (string Text, Encoding Encoding, byte[] Preamble) DecodeText(byte[] bytes)
    {
        Encoding encoding;
        int offset;
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        { encoding = new UTF8Encoding(false, true); offset = 3; }
        else if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        { encoding = new UnicodeEncoding(false, false, true); offset = 2; }
        else if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        { encoding = new UnicodeEncoding(true, false, true); offset = 2; }
        else { encoding = new UTF8Encoding(false, true); offset = 0; }
        return (encoding.GetString(bytes, offset, bytes.Length - offset), encoding, bytes[..offset]);
    }

    private static byte[] EncodeText(string text, Encoding encoding, byte[] preamble)
    {
        byte[] content = encoding.GetBytes(text);
        byte[] result = new byte[preamble.Length + content.Length];
        preamble.CopyTo(result, 0);
        content.CopyTo(result, preamble.Length);
        return result;
    }

    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    private static void ExpectRejected(Action action, string message)
    {
        try { action(); }
        catch { return; }
        throw new InvalidOperationException(message);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
