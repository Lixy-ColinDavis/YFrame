using System;
using System.Runtime.InteropServices;

namespace YFrame.View
{
    /// <summary>
    /// 全屏切换过渡用的屏幕快照遮罩。
    /// 在窗口尺寸变化、新画面尚未渲染完成期间，用一张当前屏幕快照盖住旧窗口区域，
    /// 避免新旧画面混合或出现“先覆盖左上角、再覆盖右侧”的分步效果。
    /// 遮罩是 Win32 分层窗口，直接通过 UpdateLayeredWindow 展示位图，开销很低。
    /// </summary>
    internal sealed class WindowSnapshotOverlay : IDisposable
    {
        // 自定义窗口类名：仅用于承载全屏过渡遮罩
        private const string WindowClassName = "YFrameFullScreenOverlay";

        // 窗口样式：无边框弹出窗口
        private const uint WS_POPUP = 0x80000000;

        // 扩展样式：分层窗口、工具窗口（不进入 Alt+Tab）、不激活、鼠标穿透
        private const uint WS_EX_LAYERED = 0x00080000;
        private const uint WS_EX_TOOLWINDOW = 0x00000080;
        private const uint WS_EX_NOACTIVATE = 0x08000000;
        private const uint WS_EX_TRANSPARENT = 0x00000020;

        // SetWindowPos 标志：不改变激活状态、显示窗口
        private const uint SWP_NOACTIVATE = 0x0010;
        private const uint SWP_SHOWWINDOW = 0x0040;

        // UpdateLayeredWindow 标志：按不透明位图显示，忽略位图 Alpha 通道
        private const uint ULW_OPAQUE = 0x00000004;

        // BitBlt 光栅操作：直接复制像素
        private const uint SRCCOPY = 0x00CC0020;

        // CreateDIBSection 颜色使用方式：使用颜色表中的 RGB 值
        private const uint DIB_RGB_COLORS = 0;

        // 位图压缩格式：未压缩 RGB
        private const uint BI_RGB = 0;

        // ShowWindow 命令：隐藏窗口
        private const int SW_HIDE = 0;

        // 窗口过程委托：必须在静态字段中保持引用，避免被 GC 回收导致崩溃
        private delegate IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        // 窗口类只允许注册一次
        private static readonly object s_classLock = new();
        private static bool s_classRegistered;
        private static WndProc? s_wndProc;

        // 遮罩窗口句柄
        private IntPtr _hwnd;

        /// <summary>
        /// 创建遮罩窗口（首次创建时注册窗口类，窗口先保持隐藏）。
        /// </summary>
        public WindowSnapshotOverlay()
        {
            EnsureClassRegistered();
            _hwnd = CreateWindowEx(
                WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TRANSPARENT,
                WindowClassName,
                string.Empty,
                WS_POPUP,
                0, 0, 0, 0,
                IntPtr.Zero,
                IntPtr.Zero,
                GetModuleHandle(null),
                IntPtr.Zero);
        }

        /// <summary>遮罩窗口是否创建成功。</summary>
        public bool IsCreated => _hwnd != IntPtr.Zero;

        /// <summary>
        /// 截取屏幕指定矩形，并把快照显示在目标窗口上方。
        /// </summary>
        /// <param name="targetBelow">遮罩要压在其上方的窗口句柄（通常是主窗口）</param>
        /// <param name="left">旧窗口区域左边界（屏幕物理像素）</param>
        /// <param name="top">旧窗口区域上边界（屏幕物理像素）</param>
        /// <param name="width">旧窗口区域宽度（物理像素）</param>
        /// <param name="height">旧窗口区域高度（物理像素）</param>
        /// <returns>显示成功返回 true</returns>
        public bool ShowSnapshot(IntPtr targetBelow, int left, int top, int width, int height)
        {
            if (_hwnd == IntPtr.Zero || width <= 0 || height <= 0)
                return false;

            IntPtr screenDc = GetDC(IntPtr.Zero);
            if (screenDc == IntPtr.Zero)
                return false;

            IntPtr memDc = IntPtr.Zero;
            IntPtr bitmap = IntPtr.Zero;
            IntPtr oldBitmap = IntPtr.Zero;
            try
            {
                memDc = CreateCompatibleDC(screenDc);
                if (memDc == IntPtr.Zero)
                    return false;

                // 创建与屏幕等宽高的 32 位自顶向下 DIB，作为快照缓冲区
                var info = new BITMAPINFO();
                info.bmiHeader.biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>();
                info.bmiHeader.biWidth = width;
                info.bmiHeader.biHeight = -height;
                info.bmiHeader.biPlanes = 1;
                info.bmiHeader.biBitCount = 32;
                info.bmiHeader.biCompression = BI_RGB;

                bitmap = CreateDIBSection(screenDc, ref info, DIB_RGB_COLORS, out _, IntPtr.Zero, 0);
                if (bitmap == IntPtr.Zero)
                    return false;

                oldBitmap = SelectObject(memDc, bitmap);
                // 从屏幕 DC 复制旧窗口区域像素，得到与当前显示完全一致的快照
                if (!BitBlt(memDc, 0, 0, width, height, screenDc, left, top, SRCCOPY))
                    return false;

                // 先把遮罩插到主窗口正上方并显示（此时尚无画面内容，不会产生可见闪烁）
                if (!SetWindowPos(_hwnd, targetBelow, left, top, width, height,
                        SWP_NOACTIVATE | SWP_SHOWWINDOW))
                    return false;

                // 用快照位图更新分层窗口表面；ULW_OPAQUE 下忽略位图 Alpha，按不透明图像显示
                var ptDst = new POINT { X = left, Y = top };
                var size = new SIZE { cx = width, cy = height };
                var ptSrc = new POINT { X = 0, Y = 0 };
                return UpdateLayeredWindow(_hwnd, IntPtr.Zero, ref ptDst, ref size,
                    memDc, ref ptSrc, 0, IntPtr.Zero, ULW_OPAQUE);
            }
            finally
            {
                // 释放本次快照的 GDI 资源，避免句柄和内存泄漏
                if (memDc != IntPtr.Zero && oldBitmap != IntPtr.Zero)
                    SelectObject(memDc, oldBitmap);
                if (bitmap != IntPtr.Zero)
                    DeleteObject(bitmap);
                if (memDc != IntPtr.Zero)
                    DeleteDC(memDc);
                ReleaseDC(IntPtr.Zero, screenDc);
            }
        }

        /// <summary>
        /// 隐藏遮罩窗口（不销毁，便于下次切换复用）。
        /// </summary>
        public void Hide()
        {
            if (_hwnd != IntPtr.Zero)
                ShowWindow(_hwnd, SW_HIDE);
        }

        /// <summary>
        /// 销毁遮罩窗口并释放资源。
        /// </summary>
        public void Dispose()
        {
            if (_hwnd != IntPtr.Zero)
            {
                DestroyWindow(_hwnd);
                _hwnd = IntPtr.Zero;
            }
        }

        /// <summary>
        /// 注册遮罩窗口类；窗口类只需注册一次，窗口过程保存在静态字段中防止被回收。
        /// </summary>
        private static void EnsureClassRegistered()
        {
            lock (s_classLock)
            {
                if (s_classRegistered)
                    return;

                s_wndProc = DefWindowProcCallback;
                var wc = new WNDCLASSEX
                {
                    cbSize = (uint)Marshal.SizeOf<WNDCLASSEX>(),
                    lpfnWndProc = Marshal.GetFunctionPointerForDelegate(s_wndProc),
                    hInstance = GetModuleHandle(null),
                    lpszClassName = WindowClassName
                };

                s_classRegistered = RegisterClassEx(ref wc) != 0;
            }
        }

        // 窗口过程：遮罩窗口不需要处理任何消息，全部交给系统默认处理
        private static IntPtr DefWindowProcCallback(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
            => DefWindowProc(hWnd, msg, wParam, lParam);

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SIZE
        {
            public int cx;
            public int cy;
        }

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
            public uint bmiColors;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WNDCLASSEX
        {
            public uint cbSize;
            public uint style;
            public IntPtr lpfnWndProc;
            public int cbClsExtra;
            public int cbWndExtra;
            public IntPtr hInstance;
            public IntPtr hIcon;
            public IntPtr hCursor;
            public IntPtr hbrBackground;
            [MarshalAs(UnmanagedType.LPWStr)]
            public string? lpszMenuName;
            [MarshalAs(UnmanagedType.LPWStr)]
            public string lpszClassName;
            public IntPtr hIconSm;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern ushort RegisterClassEx(ref WNDCLASSEX lpwcx);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateWindowEx(uint dwExStyle, string lpClassName, string lpWindowName,
            uint dwStyle, int x, int y, int nWidth, int nHeight, IntPtr hWndParent, IntPtr hMenu,
            IntPtr hInstance, IntPtr lpParam);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr DefWindowProc(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr GetModuleHandle(string? lpModuleName);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter,
            int X, int Y, int cx, int cy, uint uFlags);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

        [DllImport("gdi32.dll", SetLastError = true)]
        private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

        [DllImport("gdi32.dll", SetLastError = true)]
        private static extern bool DeleteDC(IntPtr hdc);

        [DllImport("gdi32.dll", SetLastError = true)]
        private static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFO pbmi,
            uint usage, out IntPtr ppvBits, IntPtr hSection, uint offset);

        [DllImport("gdi32.dll", SetLastError = true)]
        private static extern IntPtr SelectObject(IntPtr hdc, IntPtr hgdiobj);

        [DllImport("gdi32.dll", SetLastError = true)]
        private static extern bool DeleteObject(IntPtr hObject);

        [DllImport("gdi32.dll", SetLastError = true)]
        private static extern bool BitBlt(IntPtr hdcDest, int nXDest, int nYDest,
            int nWidth, int nHeight, IntPtr hdcSrc, int nXSrc, int nYSrc, uint dwRop);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst,
            ref POINT pptDst, ref SIZE psize, IntPtr hdcSrc, ref POINT pptSrc,
            uint crKey, IntPtr pblend, uint dwFlags);
    }
}
