using System.Windows.Forms;

namespace FencesClone.UI;

/// <summary>简单的文本输入对话框（替代 VB 的 InputBox）。</summary>
public static class PromptDialog
{
    public static string? Show(string title, string label, string defaultValue)
    {
        using var form = new Form
        {
            Text = title,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterScreen,
            Size = new Size(380, 130),
            MinimizeBox = false,
            MaximizeBox = false,
            ShowInTaskbar = false,
            TopMost = true,
        };
        var lbl = new Label { Text = label, Left = 12, Top = 14, Width = 340 };
        var txt = new TextBox { Text = defaultValue, Left = 12, Top = 38, Width = 340 };
        var ok = new Button { Text = "确定", Left = 190, Top = 70, Width = 75, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "取消", Left = 275, Top = 70, Width = 75, DialogResult = DialogResult.Cancel };
        form.Controls.AddRange(new Control[] { lbl, txt, ok, cancel });
        form.AcceptButton = ok;
        form.CancelButton = cancel;
        return form.ShowDialog() == DialogResult.OK ? txt.Text : null;
    }
}
