using System.Reflection;
using System.Windows.Forms;

namespace FencesClone.Core;

/// <summary>
/// 通过 Shell.Application COM 获取文件的系统动词（Verbs），生成接近原生的右键菜单。
/// 包含「打开方式」「发送到」「杀毒扫描」等扩展项，比手写 IContextMenu 更稳定。
/// </summary>
public sealed class ShellContextMenu
{
    private const BindingFlags Get = BindingFlags.GetProperty;
    private const BindingFlags Invoke = BindingFlags.InvokeMethod;

    public static bool AppendVerbs(ContextMenuStrip menu, string path, Action afterAction)
    {
        try
        {
            Type? shellType = Type.GetTypeFromProgID("Shell.Application");
            if (shellType is null) return false;
            object? shell = Activator.CreateInstance(shellType!);
            if (shell is null) return false;

            string folder = Path.GetDirectoryName(path) ?? "";
            string file = Path.GetFileName(path);

            object? ns = shellType.InvokeMember("NameSpace", Invoke, null, shell, new object[] { folder });
            if (ns is null) return false;
            object? item = ns.GetType().InvokeMember("ParseName", Invoke, null, ns, new object[] { file });
            if (item is null) return false;
            object? verbs = item.GetType().InvokeMember("Verbs", Get, null, item, null);
            if (verbs is null) return false;

            int count = Convert.ToInt32(verbs.GetType().InvokeMember("Count", Get, null, verbs, null));
            if (count <= 0) return false;

            menu.Items.Add(new ToolStripSeparator());
            for (int i = 0; i < count; i++)
            {
                object? verb = verbs.GetType().InvokeMember("Item", Get, null, verbs, new object[] { i });
                if (verb is null) continue;
                string? name = verb.GetType().InvokeMember("Name", Get, null, verb, null) as string;
                if (string.IsNullOrWhiteSpace(name)) continue;

                string caption = name.Replace("&", "&&");
                menu.Items.Add(caption, null, (_, _) =>
                {
                    try { verb.GetType().InvokeMember("DoIt", Invoke, null, verb, null); }
                    catch { }
                    afterAction();
                });
            }
            return true;
        }
        catch
        {
            return false;
        }
    }
}
