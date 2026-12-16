using System.Drawing;
using System.Windows;
using MessageBox = System.Windows.MessageBox;

namespace QMScript.App;

/// <summary>
/// 工具窗口入口：截图、屏幕录制、演示画布、贴图、图片编辑。
/// 此文件维护 MainWindow 的入口方法与工具窗口共享状态。
/// </summary>
public partial class MainWindow
{
    private ScreenRecorder? _screenRecorder;
    private RecordingBarWindow? _recordingBar;

    private void StartScreenshot()
    {
        if (_busy) { SetStatus("脚本运行中，暂不响应截图热键。"); return; }
        // 1) 先隐藏主窗口，避免遮挡被截取内容
        bool wasVisible = IsVisible;
        if (wasVisible) Hide();
        System.Threading.Thread.Sleep(180);

        // 2) 全屏框选
        var selector = new RegionSelectorWindow();
        var r = selector.ShowDialog();
        if (r != true || selector.SelectedPhysical == null)
        {
            if (wasVisible) ShowMainWindow();
            SetStatus("截图已取消。");
            return;
        }

        // 3) 截取物理区域
        var rect = selector.SelectedPhysical.Value;
        var bmp = ScreenCapture.CapturePhysical((int)rect.X, (int)rect.Y, (int)rect.Width, (int)rect.Height);
        if (bmp == null)
        {
            if (wasVisible) ShowMainWindow();
            SetStatus("截图失败。");
            return;
        }

        // 4) 打开标注编辑器
        var editor = new ScreenshotEditorWindow(bmp, _settings, "截图标注") { Owner = this };
        var result = editor.ShowDialog();
        if (wasVisible) ShowMainWindow();
        if (result == true && editor.SavedOrCopied)
            SetStatus(editor.LastSavedPath != null ? $"截图已保存：{editor.LastSavedPath}" : "截图已复制到剪贴板。");
        else
            SetStatus("截图已放弃。");
    }

    private void ToggleScreenRecording()
    {
        // 正在录制 → 停止
        if (_screenRecorder?.IsRecording == true)
        {
            StopScreenRecording();
            return;
        }
        if (_busy) { SetStatus("脚本运行中，暂不响应录制热键。"); return; }

        bool wasVisible = IsVisible;
        if (wasVisible) Hide();
        System.Threading.Thread.Sleep(180);

        var selector = new RegionSelectorWindow();
        var r = selector.ShowDialog();
        if (r != true || selector.SelectedPhysical == null)
        {
            if (wasVisible) ShowMainWindow();
            SetStatus("录制已取消。");
            return;
        }

        var region = selector.SelectedPhysical.Value;
        // 默认 10fps、缩放到 0.75 以控制 GIF 体积
        _screenRecorder = new ScreenRecorder(region, fps: 10, scale: 0.75);
        _screenRecorder.Start();

        _recordingBar = new RecordingBarWindow();
        _recordingBar.StopRequested += StopScreenRecording;
        _recordingBar.Closed += (_, _) => { if (_screenRecorder?.IsRecording == true) StopScreenRecording(); };
        if (wasVisible) ShowMainWindow();
        _recordingBar.Show();
        SetStatus("正在录制屏幕区域；再按录制热键或点浮条“停止”完成。");
    }

    private void StopScreenRecording()
    {
        if (_screenRecorder == null) return;
        var bar = _recordingBar;
        _recordingBar = null;
        try { bar?.Close(); } catch { }

        string path = System.IO.Path.Combine(AppPaths.RecordingsDir,
            $"录屏_{DateTime.Now:yyyyMMdd_HHmmss}.gif");
        SetStatus("正在编码 GIF，请稍候…");
        var result = _screenRecorder.Stop(path);
        _screenRecorder = null;
        if (result != null)
        {
            SetStatus($"录屏已保存：{result}（{System.IO.Path.GetFileName(result)}）");
            try { System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{result}\""); } catch { }
        }
        else
        {
            SetStatus("录屏编码失败或未捕获到帧。");
        }
    }

    private DemoCanvasWindow? _demoCanvas;

    private void StartDemoCanvas()
    {
        if (_demoCanvas?.IsLoaded == true)
        {
            _demoCanvas.Activate();
            return;
        }
        _demoCanvas = new DemoCanvasWindow(_settings);
        _demoCanvas.Closed += (_, _) => _demoCanvas = null;
        _demoCanvas.Show();
        SetStatus("演示画布已打开：鼠标标注，Esc 退出。");
    }

    private void PinFromClipboard()
    {
        try
        {
            var pin = new PinWindow();
            bool shown = false;
            if (System.Windows.Clipboard.ContainsImage())
            {
                var src = System.Windows.Clipboard.GetImage();
                if (src != null)
                {
                    // BitmapSource → Bitmap 供 SetImage 复用转换链路
                    using var stream = new System.IO.MemoryStream();
                    var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
                    enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(src));
                    enc.Save(stream);
                    stream.Position = 0;
                    using var bmp = new Bitmap(stream);
                    pin.SetImage(new Bitmap(bmp)); // 脱离流
                    shown = true;
                }
            }
            else if (System.Windows.Clipboard.ContainsText())
            {
                string text = System.Windows.Clipboard.GetText();
                if (!string.IsNullOrWhiteSpace(text)) { pin.SetText(text); shown = true; }
            }

            if (shown)
            {
                pin.Show();
                SetStatus("已贴出剪贴板内容：拖动移动，滚轮缩放，右键菜单，双击/Esc 关闭。");
            }
            else
            {
                SetStatus("剪贴板中没有图片或文本，无法贴图。");
            }
        }
        catch (Exception ex)
        {
            SetStatus("贴图失败：" + ex.Message);
        }
    }

    private void OpenImageEditor()
    {
        Bitmap? bmp = null;
        bool hasClip = false;
        try { hasClip = System.Windows.Clipboard.ContainsImage(); } catch { }

        var choice = MessageBox.Show(
            "选择图片来源：\n\n“是(Y)” = 从文件打开\n“否(N)” = 使用剪贴板中的图片" + (hasClip ? "" : "（当前剪贴板无图片）") + "\n“取消” = 放弃",
            "图片编辑", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        if (choice == MessageBoxResult.Cancel) { SetStatus("图片编辑已取消。"); return; }

        if (choice == MessageBoxResult.Yes)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Filter = "图片文件|*.png;*.jpg;*.jpeg;*.bmp;*.gif|所有文件|*.*",
                Title = "打开图片"
            };
            if (dlg.ShowDialog() != true) return;
            try
            {
                using var fileBmp = new Bitmap(dlg.FileName);
                bmp = new Bitmap(fileBmp); // 脱离文件流
            }
            catch (Exception ex) { SetStatus("打开图片失败：" + ex.Message); return; }
        }
        else
        {
            try
            {
                var src = System.Windows.Clipboard.GetImage();
                if (src != null)
                {
                    using var stream = new System.IO.MemoryStream();
                    var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
                    enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(src));
                    enc.Save(stream);
                    stream.Position = 0;
                    using var tmp = new Bitmap(stream);
                    bmp = new Bitmap(tmp);
                }
            }
            catch { }
            if (bmp == null) { SetStatus("剪贴板中没有可用图片。"); return; }
        }

        var editor = new ScreenshotEditorWindow(bmp, _settings, "图片编辑");
        var result = editor.ShowDialog();
        if (result == true && editor.SavedOrCopied)
            SetStatus(editor.LastSavedPath != null ? $"图片已保存：{editor.LastSavedPath}" : "图片已复制到剪贴板。");
        else
            SetStatus("图片编辑已结束。");
    }
}
