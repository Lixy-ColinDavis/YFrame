using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using YF_Manager;

namespace YFrame
{
    /// <summary>
    /// 屏幕区域截图帮助类：
    /// 底层 BitBlt 与像素读取委托给 YF_Manager 的 YF_ScreenCaptureCore；
    /// 本类只负责转换为 WPF BitmapSource，供取色器使用。
    /// </summary>
    public static class ScreenCaptureHelper
    {
        /// <summary>
        /// 截取屏幕指定区域（物理像素坐标）。
        /// </summary>
        /// <param name="bounds">要截取的屏幕区域（物理像素坐标）</param>
        /// <returns>三元组：位图（BGRA32）、像素数据、行字节数；失败时位图和像素为空</returns>
        public static (BitmapSource? Image, byte[]? Pixels, int Stride) Capture(Rect bounds)
        {
            try
            {
                var frame = YF_ScreenCaptureCore.Capture(new YF_ScreenBounds(
                    (int)Math.Round(bounds.X),
                    (int)Math.Round(bounds.Y),
                    (int)Math.Round(bounds.Width),
                    (int)Math.Round(bounds.Height)));

                BitmapSource image = BitmapSource.Create(
                    frame.Width,
                    frame.Height,
                    96,
                    96,
                    PixelFormats.Bgra32,
                    null,
                    frame.Pixels,
                    frame.Stride);
                image.Freeze();

                return (image, frame.Pixels, frame.Stride);
            }
            catch (Exception ex)
            {
                // 取色器是 UI 辅助功能，截图失败时返回空结果，不阻断工具窗口
                System.Diagnostics.Debug.WriteLine(
                    $"[ScreenCaptureHelper] 截图失败: {ex.Message}");
                return (null, null, 0);
            }
        }
    }
}
