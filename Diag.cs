namespace FencesClone;

/// <summary>轻量调试日志，写入 %AppData%\FencesClone\diag.log。</summary>
public static class Diag
{
    private static readonly object Sync = new();

    public static void Write(string message)
    {
        try
        {
            lock (Sync)
            {
                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FencesClone");
                Directory.CreateDirectory(dir);
                var sb = new System.Text.StringBuilder();
                sb.AppendLine($"[{DateTime.Now:HH:mm:ss.fff}] {message}");
                System.IO.File.AppendAllText(Path.Combine(dir, "diag.log"), sb.ToString());
            }
        }
        catch { }
    }

    public static void Clear()
    {
        try
        {
            string path = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FencesClone", "diag.log");
            if (System.IO.File.Exists(path)) System.IO.File.Delete(path);
        }
        catch { }
    }
}
