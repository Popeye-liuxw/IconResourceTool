# 图标资源工具

独立的 .NET 8 Windows 桌面工具，直接读写 DevExpress 24.1 窗体的 `.resx` 图标。无需打开 Visual Studio 窗体设计器，不生成或改写任何 `Designer.cs`。使用代码布局，主程序不引用 Catlab 业务工程。

## 启动

本次导出路径修复的最终版本：双击 `D:\MyCode\Catlab_rel_2.0\IconResourceTool\bin\Release\ExportPathFix\IconResourceTool.exe`。该版本单独输出，便于保留正在使用的旧窗口。

自行按下方命令执行普通 Release 构建时，输出为 `D:\MyCode\Catlab_rel_2.0\IconResourceTool\bin\Release\net8.0-windows\IconResourceTool.exe`。

运行需要 Windows x64 和 .NET 8 Desktop Runtime。本机已安装。复制工具到其他目录时，保留同目录的 DLL、JSON 文件及语言目录，不要只复制 exe。

可将 `.resx` 文件拖到 exe 图标上，或作为第一个启动参数传入。

## 单张替换

1. 点击“打开资源”，选择 `D:\MyCode\Catlab_rel_2.0\Catlab\FcForms\FcMainForm.resx`。
2. 在搜索框输入 `barBtnShortcutOpen`，选中该项。
3. 点击“替换选中”，选择新 SVG。单张替换不要求文件名与资源名相同。
4. 对比左右预览；可切换深色背景检查边缘、透明度和颜色。
5. 点击“保存资源”。工具先备份，再精确更新资源数据；状态栏显示备份路径。
6. 重新编译目标 Catlab 工程，新图标生效。

`FcMainForm` 与 `MainForm` 的资源独立。如两处都需要更新，分别打开对应 `.resx` 操作。

## 整套交给美工

1. “导出全部”或多选后“导出选中”，在导出窗口中输入、粘贴完整目录路径，或点击“浏览”。首次默认使用资源文件旁的同名 `_Icons` 目录，例如 `FcMainForm_Icons`。
2. 文件名包含完整资源键，例如 `barBtnShortcutOpen.ImageOptions.SvgImage.svg`。让美工保留原文件名及扩展名。
3. 将制作好的图标集中放在同一个目录，点击“批量导入”。工具只读取该目录顶层的 `.svg`、`.png`。
4. 审阅“可替换 / 未匹配 / 无效”清单，再点击“应用有效项”。此时只暂存，不写文件。
5. 勾选“只看待保存”，逐项比较；不合适的可“撤销选中”或“撤销全部”。
6. 点击“保存资源”，重新编译目标工程。

导出窗口会显示最终目录。图标直接写入该目录，不再额外添加子目录；尚不存在的多级目录会在点击“导出”后创建。取消不会创建目录或文件。

本次运行内记住最近一次成功导出的目录，取消或导出失败不会改变记忆位置。成功后可点击主窗口的“打开导出文件夹”。

导出使用的是当前暂存版本（如有替换），已有同名文件不会被覆盖。可导出到新的空目录。支持中文、空格、带外层双引号的完整路径；相对路径和文件路径会在导出前提示修正。

## 兼容与保存

- 支持 `DevExpress.Utils.Svg.SvgImage, DevExpress.Data.v24.1` 的字节数组资源；使用本项目同版本 24.1.17 DLL 完成序列化和渲染。
- 支持 `System.Drawing.Bitmap` 字节数组资源，以 PNG 导出/导入，保持 Bitmap 类型；不能直接把此类条目改成 SVG。
- ICO、其他对象和不支持的资源展示为“其他（保留）”，不反序列化、不修改。
- 仅打开可信的项目资源文件。旧版 DevExpress 的 SVG 序列化依赖旧式二进制资源转换器，因此工具固定运行于 .NET 8。
- 单个图像上限 16 MB，尺寸单边不超过 8192、总计不超过 1677 万像素。
- 保留 UTF-8 / UTF-16 的 BOM、原有换行、资源名称与类型；只替换目标 `<value>` 内的数据，不重新序列化整个 XML。
- 保存前检查原文件 SHA256；如文件已被其他程序修改，拒绝覆盖，需重新打开后导入。
- 同目录写入临时文件，原子替换并生成 `原文件名.时间戳.唯一标识.bak`。没有实际变化时不写文件、不生成备份。
- 还原时关闭工具，用对应 `.bak` 的内容恢复原 `.resx` 即可。备份是原文件的完整字节副本。
- 不能映射为 Windows 文件名的资源键不能批量导出；可通过“替换选中”单独处理，不会阻止其他正常资源批量导入。

## 构建

在 Visual Studio 中单独打开 `D:\MyCode\Catlab_rel_2.0\IconResourceTool\IconResourceTool.sln`，选择 Release 构建。

或在 PowerShell 中执行：

```powershell
Set-Location 'D:\MyCode\Catlab_rel_2.0\IconResourceTool'
dotnet restore IconResourceTool.csproj --configfile NuGet.Config
dotnet build IconResourceTool.sln -c Release --no-restore
```

工程没有 NuGet 包依赖。默认引用 `D:\MyCode\Catlab_rel_2.0\AutoSim\bin\Debug` 中的 `DevExpress.Data.v24.1.dll` 和 `DevExpress.Drawing.v24.1.dll`。如依赖移到其他目录，可用 `-p:DevExpressAssemblyPath=实际目录` 指定。生成结果位于独立工程自己的 `bin`，不会写入 AutoSim 输出目录。

本工程自己的 `Directory.Build.props/targets` 用于隔离上级工程构建配置；现有 `Catlab.sln` 及上级配置没有修改。

## 验证

内置自检只在输出目录创建测试副本，不写原始资源或 Designer：

```powershell
Set-Location 'D:\MyCode\Catlab_rel_2.0\IconResourceTool'
dotnet bin\Release\net8.0-windows\IconResourceTool.dll --self-test 'D:\MyCode\Catlab_rel_2.0\Catlab\FcForms\FcMainForm.resx' 'D:\MyCode\Catlab_rel_2.0\IconResourceTool\Verification\runs'
```

报告写入 `Verification\runs\report.txt`。每次测试创建独立副本子目录，覆盖图标渲染与往返、精确保字节替换、多种编码、备份、外部修改冲突、错误图像、重复导入和导出覆盖保护。测试副本已排除在编译资源之外。
