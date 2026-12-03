using System;
using System.Runtime.InteropServices;

namespace YF_Manager
{
    /// <summary>
    /// 屏幕物理像素矩形（左上角 + 宽高），不包含任何 WPF 或 System.Drawing 类型。
    /// </summary>
    public readonly record struct YF_ScreenBounds(int X, int Y, int Width, int Height)
    {
        /// <summary>右边界（不含）。</summary>
        public int Right => X + Width;

        /// <summary>下边界（不含）。</summary>
        public int Bottom => Y + Height;

        /// <summary>判断矩形是否有效。</summary>
        public bool IsValid => Width > 0 && Height > 0;
    }

    /// <summary>
    /// 一帧屏幕截图：BGRA32 原始像素、行字节数和物理像素边界。
    /// </summary>
    public sealed class YF_ScreenCaptureFrame
    {
        /// <summary>创建截图帧。</summary>
        /// <param name="pixels">BGRA32 像素数据</param>
        /// <param name="width">像素宽度</param>
        /// <param name="height">像素高度</param>
        /// <param name="stride">每行字节数</param>
        /// <param name="bounds">物理像素边界</param>
        public YF_ScreenCaptureFrame(byte[] pixels, int width, int height, int stride, YF_ScreenBounds bounds)
        {
            ArgumentNullException.ThrowIfNull(pixels);
            if (width <= 0 || height <= 0 || stride < width * 4)
                throw new ArgumentException("截图尺寸或行跨度不合法。");

            Pixels = pixels;
            Width = width;
            Height = height;
            Stride = stride;
            Bounds = bounds;
        }

        /// <summary>BGRA32 像素数据。</summary>
        public byte[] Pixels { get; }

        /// <summary>像素宽度。</summary>
        public int Width { get; }

        /// <summary>像素高度。</summary>
        public int Height { get; }

        /// <summary>每行字节数。</summary>
        public int Stride { get; }

        /// <summary>物理像素边界。</summary>
        public YF_ScreenBounds Bounds { get; }
    }

    /// <summary>
    /// 无 UI 的 GDI BitBlt 截图核心：
    /// 只负责虚拟屏幕边界、原始 BGRA 像素和 GDI 句柄清理。
    /// WPF BitmapSource、裁剪、合成、保存和剪贴板由调用方负责。
    /// </summary>
    public static class YF_ScreenCaptureCore
    {
        /// <summary>SRCCOPY 光栅操作码。</summary>
        private const int SRCCOPY = 0x00CC0020;

        /// <summary>BI_RGB 位图压缩格式。</summary>
        private const uint BI_RGB = 0;

        /// <summary>虚拟屏幕指标索引。</summary>
        private const int SM_XVIRTUALSCREEN = 76;
        private const int SM_YVIRTUALSCREEN = 77;
        private const int SM_CXVIRTUALSCREEN = 78;
        private const int SM_CYVIRTUALSCREEN = 79;

        [StructLayout(LayoutKind.Sequential)]
        private struct BITMAPINFOHEADER
        {
            public uint biSize;
            public int biWidth;
            public int biHeight;
            public ushort biPlanes;
            public ushort biBitCount;
            public uint biCompression;
            public uint biSizeImage;
            public int biXPelsPerMeter;
            public int biYPelsPerMeter;
            public uint biClrUsed;
            public uint biClrImportant;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BITMAPINFO
        {
            public BITMAPINFOHEADER bmiHeader;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

        [DllImport("user32.dll")]
        private static extern int GetSystemMetrics(int index);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateCompatibleBitmap(IntPtr hdc, int width, int height);

        [DllImport("gdi32.dll")]
        private static extern IntPtr SelectObject(IntPtr hdc, IntPtr hObject);

        [DllImport("gdi32.dll")]
        private static extern bool BitBlt(
            IntPtr hdcDest, int xDest, int yDest, int width, int height,
            IntPtr hdcSrc, int xSrc, int ySrc, int rop);

        [DllImport("gdi32.dll")]
        private static extern int GetDIBits(
            IntPtr hdc, IntPtr hBitmap, uint startScan, uint scanLines,
            byte[] bits, ref BITMAPINFO bitmapInfo, uint usage);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr hObject);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteDC(IntPtr hdc);

        /// <summary>
        /// 获取虚拟屏幕物理像素边界，支持多显示器和负坐标。
        /// </summary>
        /// <returns>虚拟屏幕边界</returns>
        /// <exception cref="InvalidOperationException">系统返回无效尺寸</exception>
        public static YF_ScreenBounds GetVirtualScreenBounds()
        {
            int x = GetSystemMetrics(SM_XVIRTUALSCREEN);
            int y = GetSystemMetrics(SM_YVIRTUALSCREEN);
            int width = GetSystemMetrics(SM_CXVIRTUALSCREEN);
            int height = GetSystemMetrics(SM_CYVIRTUALSCREEN);

            if (width <= 0 || height <= 0)
                throw new InvalidOperationException("虚拟屏幕尺寸无效。");

            return new YF_ScreenBounds(x, y, width, height);
        }

        /// <summary>
        /// 截取整个虚拟屏幕。
        /// </summary>
        /// <returns>截图帧</returns>
        public static YF_ScreenCaptureFrame CaptureVirtualScreen()
            => Capture(GetVirtualScreenBounds());

        /// <summary>
        /// 截取指定物理像素区域。
        /// </summary>
        /// <param name="bounds">物理像素区域</param>
        /// <returns>截图帧</returns>
        /// <exception cref="InvalidOperationException">GDI 截图失败</exception>
        public static YF_ScreenCaptureFrame Capture(YF_ScreenBounds bounds)
        {
            if (!bounds.IsValid)
                throw new ArgumentException("截图区域必须具有正宽高。", nameof(bounds));

            int width = bounds.Width;
            int height = bounds.Height;
            int stride = width * 4;

            IntPtr screenDc = GetDC(IntPtr.Zero);
            if (screenDc == IntPtr.Zero)
                throw new InvalidOperationException("获取屏幕 DC 失败。");

            IntPtr memoryDc = CreateCompatibleDC(screenDc);
            if (memoryDc == IntPtr.Zero)
            {
                ReleaseDC(IntPtr.Zero, screenDc);
                throw new InvalidOperationException("创建内存 DC 失败。");
            }

            IntPtr bitmap = CreateCompatibleBitmap(screenDc, width, height);
            if (bitmap == IntPtr.Zero)
            {
                DeleteDC(memoryDc);
                ReleaseDC(IntPtr.Zero, screenDc);
                throw new InvalidOperationException("创建兼容位图失败。");
            }

            IntPtr oldBitmap = SelectObject(memoryDc, bitmap);
            try
            {
                if (!BitBlt(memoryDc, 0, 0, width, height, screenDc, bounds.X, bounds.Y, SRCCOPY))
                    throw new InvalidOperationException("BitBlt 截图失败。");

                var bitmapInfo = new BITMAPINFO
                {
                    bmiHeader = new BITMAPINFOHEADER
                    {
                        biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                        biWidth = width,
                        // 负高度表示自上而下的 DIB，避免后续翻转像素
                        biHeight = -height,
                        biPlanes = 1,
                        biBitCount = 32,
                        biCompression = BI_RGB,
                        biSizeImage = (uint)(stride * height)
                    }
                };
                byte[] pixels = new byte[stride * height];
                int lines = GetDIBits(memoryDc, bitmap, 0, (uint)height, pixels, ref bitmapInfo, 0);
                if (lines != height)
                    throw new InvalidOperationException("GetDIBits 读取像素失败。");

                // GDI 的 32bpp BI_RGB 不保证 Alpha 为 255；
                // 统一补齐 Alpha，避免 WPF/PNG 显示为透明。
                for (int i = 3; i < pixels.Length; i += 4)
                    pixels[i] = 255;

                return new YF_ScreenCaptureFrame(pixels, width, height, stride, bounds);
            }
            finally
            {
                if (oldBitmap != IntPtr.Zero)
                    SelectObject(memoryDc, oldBitmap);
                DeleteObject(bitmap);
                DeleteDC(memoryDc);
                ReleaseDC(IntPtr.Zero, screenDc);
            }
        }
    }
}
