using System.Text.Json;
using Microsoft.Win32;

namespace FencesClone.Config;

/// <summary>负责配置的读写与开机自启设置。</summary>
public static class SettingsStore
{
    private static readonly string Dir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FencesClone");
    private static readonly string File = Path.Combine(Dir, "settings.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    public static string ConfigPath => File;

    public static AppSettings Load()
    {
        try
        {
            if (!System.IO.File.Exists(File)) return new AppSettings();
            string json = System.IO.File.ReadAllText(File);
            return JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
        }
        catch
        {
            return new AppSettings();
        }
    }

    public static void Save(AppSettings settings)
    {
        try
        {
            Directory.CreateDirectory(Dir);
            string json = JsonSerializer.Serialize(settings, JsonOptions);
            System.IO.File.WriteAllText(File, json);
        }
        catch
        {
            // 配置保存失败不应导致程序崩溃；实际产品应记录日志。
        }
    }

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static void SetRunAtStartup(bool enable, string exePath)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, true);
            if (key is null) return;
            if (enable)
                key.SetValue("FencesClone", $"\"{exePath}\"");
            else
                key.DeleteValue("FencesClone", false);
        }
        catch { }
    }
}
