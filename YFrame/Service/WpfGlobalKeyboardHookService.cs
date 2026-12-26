using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using YF_Manager;
using YFrame.Service.Abstractions;

namespace YFrame.Service;

/// <summary>
/// Win32 低级键盘钩子服务，负责把物理按键转换为统一按键标识。
/// </summary>
public sealed class WpfGlobalKeyboardHookService : IGlobalKeyboardHookService, IDisposable
{
    /// <summary>低级键盘钩子类型。</summary>
    private const int WhKeyboardLl = 13;

    /// <summary>按键按下消息。</summary>
    private const int WmKeyDown = 0x0100;

    /// <summary>按键释放消息。</summary>
    private const int WmKeyUp = 0x0101;

    /// <summary>系统按键按下消息。</summary>
    private const int WmSysKeyDown = 0x0104;

    /// <summary>系统按键释放消息。</summary>
    private const int WmSysKeyUp = 0x0105;

    /// <summary>低级键盘钩子回调委托。</summary>
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    /// <summary>键盘钩子结构。</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Kbdllhookstruct
    {
        /// <summary>虚拟键码。</summary>
        public uint VkCode;

        /// <summary>硬件扫描码。</summary>
        public uint ScanCode;

        /// <summary>按键标志。</summary>
        public uint Flags;

        /// <summary>时间戳。</summary>
        public uint Time;

        /// <summary>附加信息。</summary>
        public UIntPtr DwExtraInfo;
    }

    /// <summary>安装钩子。</summary>
    /// <param name="idHook">钩子类型。</param>
    /// <param name="lpfn">回调委托。</param>
    /// <param name="hMod">模块句柄。</param>
    /// <param name="dwThreadId">线程 id，0 表示全局。</param>
    /// <returns>钩子句柄。</returns>
    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(
        int idHook,
        LowLevelKeyboardProc lpfn,
        IntPtr hMod,
        uint dwThreadId);

    /// <summary>卸载钩子。</summary>
    /// <param name="hhk">钩子句柄。</param>
    /// <returns>卸载成功返回 true。</returns>
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    /// <summary>把消息交给下一个钩子。</summary>
    /// <param name="hhk">当前钩子句柄。</param>
    /// <param name="nCode">钩子状态码。</param>
    /// <param name="wParam">消息类型。</param>
    /// <param name="lParam">消息参数。</param>
    /// <returns>下一个钩子的返回值。</returns>
    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(
        IntPtr hhk,
        int nCode,
        IntPtr wParam,
        IntPtr lParam);

    /// <summary>读取当前模块句柄。</summary>
    /// <param name="lpModuleName">模块名；null 表示当前进程。</param>
    /// <returns>模块句柄。</returns>
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    private readonly YF_Manager_Log _logger;
    private readonly LowLevelKeyboardProc _hookProc;
    private readonly HashSet<uint> _pressedKeys = new();
    private IntPtr _hookHandle = IntPtr.Zero;

    /// <summary>物理按键按下时触发，参数为统一后的按键标识。</summary>
    public event Action<string>? KeyPressed;

    /// <summary>创建键盘钩子服务。</summary>
    /// <param name="logger">日志服务。</param>
    public WpfGlobalKeyboardHookService(YF_Manager_Log logger)
    {
        _logger = logger;
        _hookProc = HookCallback;
    }

    /// <summary>安装全局键盘钩子。</summary>
    /// <returns>安装成功返回 true。</returns>
    public bool Start()
    {
        if (_hookHandle != IntPtr.Zero)
        {
            return true;
        }

        _hookHandle = SetWindowsHookEx(
            WhKeyboardLl,
            _hookProc,
            GetModuleHandle(null),
            0);

        if (_hookHandle != IntPtr.Zero)
        {
            return true;
        }

        int error = Marshal.GetLastWin32Error();
        _logger.ErrorInfo("WpfGlobalKeyboardHook", $"安装键盘钩子失败，Win32 错误码: {error}");
        return false;
    }

    /// <summary>卸载全局键盘钩子并清理按键状态。</summary>
    public void Stop()
    {
        if (_hookHandle != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_hookHandle);
            _hookHandle = IntPtr.Zero;
        }

        lock (_pressedKeys)
        {
            _pressedKeys.Clear();
        }
    }

    /// <summary>释放钩子资源。</summary>
    public void Dispose()
    {
        Stop();
    }

    /// <summary>
    /// 低级键盘钩子回调。钩子线程只做按键识别和事件通知，不做量大的业务处理。
    /// </summary>
    /// <param name="nCode">钩子状态码。</param>
    /// <param name="wParam">消息类型。</param>
    /// <param name="lParam">键盘消息参数。</param>
    /// <returns>通常返回 CallNextHookEx 的结果。</returns>
    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (nCode >= 0)
            {
                int message = wParam.ToInt32();
                Kbdllhookstruct data = Marshal.PtrToStructure<Kbdllhookstruct>(lParam);

                if (message is WmKeyDown or WmSysKeyDown)
                {
                    bool repeated;
                    lock (_pressedKeys)
                    {
                        repeated = !_pressedKeys.Add(data.VkCode);
                    }

                    if (!repeated)
                    {
                        KeyPressed?.Invoke(MapVirtualKey(data.VkCode));
                    }
                }
                else if (message is WmKeyUp or WmSysKeyUp)
                {
                    lock (_pressedKeys)
                    {
                        _pressedKeys.Remove(data.VkCode);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            // 钩子内部异常不能向外抛，否则会影响系统键盘消息链。
            _logger?.ErrorInfo("WpfGlobalKeyboardHook.HookCallback", ex.Message);
        }

        return CallNextHookEx(_hookHandle, nCode, wParam, lParam);
    }

    /// <summary>把虚拟键码转换为界面统一使用的按键标识。</summary>
    /// <param name="vk">虚拟键码。</param>
    /// <returns>按键标识。</returns>
    private static string MapVirtualKey(uint vk)
    {
        return vk switch
        {
            0x20 => " ",
            0x0D => "Enter",
            0x25 => "ArrowLeft",
            0x26 => "ArrowUp",
            0x27 => "ArrowRight",
            0x28 => "ArrowDown",
            0x57 => "w",
            0x41 => "a",
            0x53 => "s",
            0x44 => "d",
            0x54 => "t",
            0x31 => "1",
            0x32 => "2",
            _ => "vk:" + vk.ToString(CultureInfo.InvariantCulture)
        };
    }
}
