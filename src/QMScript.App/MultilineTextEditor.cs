using System.ComponentModel;
using System.Drawing;
using System.Drawing.Design;
using System.Windows.Forms;

namespace QMScript.App;

/// <summary>
/// 命令属性面板（WinForms PropertyGrid）的多行文本编辑器：
/// 点击属性值右侧的“…”按钮弹出多行文本框，用于编辑输入弹窗的提示文字等需要换行的内容。
/// 通过 Models.cs 上的 [Editor] 特性按类型名挂接，Core 不需要引用 WinForms。
/// </summary>
public sealed class MultilineTextEditor : UITypeEditor
{
    public override UITypeEditorEditStyle GetEditStyle(ITypeDescriptorContext? context)
        => UITypeEditorEditStyle.Modal;

    public override bool GetPaintValueSupported(ITypeDescriptorContext? context) => false;

    public override object? EditValue(ITypeDescriptorContext? context, IServiceProvider? provider, object? value)
    {
        string original = value as string ?? "";
        IWin32Window? owner = provider?.GetService(typeof(IWin32Window)) as IWin32Window;
        using var dialog = new MultilineTextDialog(original);
        DialogResult result = owner != null && owner.Handle != IntPtr.Zero
            ? dialog.ShowDialog(owner)
            : dialog.ShowDialog();
        return result == DialogResult.OK ? dialog.ResultText : value;
    }
}

/// <summary>多行文本编辑对话框：Enter 换行，Ctrl+Enter 确定，Esc 取消。</summary>
internal sealed class MultilineTextDialog : Form
{
    private readonly TextBox _editor;
    private readonly Font _uiFont = new("Microsoft YaHei UI", 9F);
    private readonly Font _editorFont = new("Microsoft YaHei UI", 10.5F);

    public string ResultText { get; private set; }

    public MultilineTextDialog(string initial)
    {
        ResultText = initial ?? "";

        Text = "编辑文本（支持多行）";
        Font = _uiFont;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(480, 250);
        MinimumSize = new Size(360, 190);
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        MaximizeBox = true;
        ShowInTaskbar = false;
        KeyPreview = true;

        var hint = new Label
        {
            Dock = DockStyle.Top,
            Height = 30,
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(12, 6, 12, 0),
            ForeColor = SystemColors.GrayText,
            Text = "每行一条内容；Enter 换行，Ctrl+Enter 确定，Esc 取消。"
        };

        _editor = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            AcceptsReturn = true,
            AcceptsTab = false,
            WordWrap = true,
            ScrollBars = ScrollBars.Vertical,
            BorderStyle = BorderStyle.FixedSingle,
            Font = _editorFont,
            Text = initial ?? ""
        };

        var body = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12, 4, 12, 8) };
        body.Controls.Add(_editor);

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            WrapContents = false,
            Padding = new Padding(12, 8, 12, 10)
        };
        var okButton = new Button { Text = "确定", Width = 84, Height = 30 };
        var cancelButton = new Button { Text = "取消", Width = 84, Height = 30, DialogResult = DialogResult.Cancel };
        okButton.Click += (_, _) => Accept();
        buttons.Controls.Add(cancelButton);
        buttons.Controls.Add(okButton);
        CancelButton = cancelButton;

        _editor.KeyDown += (_, e) =>
        {
            if (e.Control && e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                Accept();
            }
        };
        KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Escape)
            {
                e.Handled = true;
                DialogResult = DialogResult.Cancel;
            }
        };

        Controls.Add(body);
        Controls.Add(buttons);
        Controls.Add(hint);

        Shown += (_, _) =>
        {
            _editor.Focus();
            _editor.SelectionStart = _editor.TextLength;
        };
    }

    private void Accept()
    {
        // 统一成 \n：JSON 里更干净，WPF TextBlock 也能正确按 \n 换行。
        ResultText = _editor.Text.Replace("\r\n", "\n").Replace('\r', '\n');
        DialogResult = DialogResult.OK;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _uiFont.Dispose();
            _editorFont.Dispose();
        }
        base.Dispose(disposing);
    }
}
