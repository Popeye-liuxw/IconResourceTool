using IconResourceTool.UI;
using IconResourceTool.Verification;

namespace IconResourceTool;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        // The existing v24.1 SvgImage converter uses the legacy resource format.
        AppContext.SetSwitch("System.Runtime.Serialization.EnableUnsafeBinaryFormatterSerialization", true);
        ApplicationConfiguration.Initialize();
        if (args.Length == 3 && args[0] == "--self-test")
            return SelfTests.Run(args[1], args[2]);
        try
        {
            Application.Run(new MainWindow(args.FirstOrDefault()));
            return 0;
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "图标资源工具启动失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
    }
}
