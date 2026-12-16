using System.Collections.Concurrent;
using System.Drawing;
using System.Threading;
using System.Windows;

namespace QMScript.App;

/// <summary>
/// 屏幕区域录制器：按固定帧率截取指定物理区域，停止时编码为 GIF。
/// 帧在后台线程采集，存入并发队列；为避免内存暴涨，可按比例缩放。
/// </summary>
public sealed class ScreenRecorder
{
    private readonly Rect _region;      // 物理像素区域（相对虚拟桌面原点）
    private readonly int _fps;
    private readonly double _scale;     // 帧缩放（1.0 = 原始尺寸）
    private readonly ConcurrentQueue<Bitmap> _frames = new();
    private CancellationTokenSource? _cts;
    private Thread? _thread;
    private int _frameCount;

    public bool IsRecording { get; private set; }
    public int FrameCount => _frameCount;

    public ScreenRecorder(Rect region, int fps = 10, double scale = 1.0)
    {
        _region = region;
        _fps = Math.Clamp(fps, 1, 30);
        _scale = scale is > 0 and <= 1 ? scale : 1.0;
    }

    public void Start()
    {
        if (IsRecording) return;
        IsRecording = true;
        _cts = new CancellationTokenSource();
        _thread = new Thread(() => CaptureLoop(_cts.Token)) { IsBackground = true, Name = "ScreenRecorder" };
        _thread.Start();
    }

    private void CaptureLoop(CancellationToken ct)
    {
        int interval = 1000 / _fps;
        int w = Math.Max(1, (int)Math.Round(_region.Width * _scale));
        int h = Math.Max(1, (int)Math.Round(_region.Height * _scale));
        while (!ct.IsCancellationRequested)
        {
            var start = DateTime.UtcNow;
            try
            {
                var raw = ScreenCapture.CapturePhysical((int)_region.X, (int)_region.Y,
                    (int)_region.Width, (int)_region.Height);
                if (raw != null)
                {
                    Bitmap frame;
                    if (_scale >= 0.999)
                        frame = raw;
                    else
                    {
                        frame = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                        using var g = Graphics.FromImage(frame);
                        g.DrawImage(raw, new Rectangle(0, 0, w, h));
                        raw.Dispose();
                    }
                    // 量化到 256 色可显著缩小 GIF（可选，交给编码器自动处理）
                    _frames.Enqueue(frame);
                    Interlocked.Increment(ref _frameCount);
                }
            }
            catch { }
            int elapsed = (int)(DateTime.UtcNow - start).TotalMilliseconds;
            int sleep = Math.Max(1, interval - elapsed);
            try { Task.Delay(sleep, ct).Wait(ct); } catch { break; }
        }
    }

    /// <summary>停止采集并编码为 GIF，返回输出路径；失败返回 null。</summary>
    public string? Stop(string outputPath)
    {
        if (!IsRecording) return null;
        IsRecording = false;
        try { _cts?.Cancel(); } catch { }
        try { _thread?.Join(1000); } catch { }

        var list = _frames.ToList();
        int delay = 1000 / _fps;
        bool ok = GifEncoder.Encode(outputPath, list, delay);
        foreach (var b in list) b.Dispose();
        return ok ? outputPath : null;
    }
}
