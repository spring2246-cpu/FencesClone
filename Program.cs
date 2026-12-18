using System.Windows.Forms;
using FencesClone.Native;

namespace FencesClone;

internal static class Program
{
    public const string AppName = "FencesClone";

    [STAThread]
    private static void Main()
    {
        Application.ThreadException += (_, e) => LogCrash(e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            LogCrash(e.ExceptionObject as Exception ?? new Exception("未知非托管异常"));

        try
        {
            // 必须在创建任何窗口之前设置，保证多显示器不同缩放比例下坐标正确。
            Win32.SetPerMonitorDpiAware();

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);

            Application.Run(new AppHost());
        }
        catch (Exception ex)
        {
            LogCrash(ex);
        }
    }

    private static void LogCrash(Exception ex)
    {
        try
        {
            string dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FencesClone");
            Directory.CreateDirectory(dir);
            System.IO.File.WriteAllText(Path.Combine(dir, "crash.log"), ex.ToString());
        }
        catch { }
    }
}
