using System.Reflection;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace QMScript.App;

/// <summary>从嵌入资源提供应用图标，供所有窗口统一使用。</summary>
public sealed class AppIconSource
{
    public ImageSource? Icon { get; }

    public AppIconSource()
    {
        try
        {
            using var stream = typeof(AppIconSource).Assembly.GetManifestResourceStream("QMScript.AppIcon");
            if (stream != null)
            {
                var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                if (decoder.Frames.Count > 0)
                    Icon = decoder.Frames[0];
            }
        }
        catch
        {
            // 资源异常时不设置窗口图标，不影响启动。
        }
    }
}
