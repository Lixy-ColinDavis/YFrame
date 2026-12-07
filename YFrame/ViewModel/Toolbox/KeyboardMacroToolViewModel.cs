using System;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using YF_Manager;

namespace YFrame.ViewModel.Toolbox
{
    /// <summary>
    /// 键盘宏工具 ViewModel：
    /// 开启后全局监听 T 键（VK_T）的物理按键，
    /// 触发后在设定时长内以随机间隔模拟按下数字 1；支持关闭监听和运行中取消。
    /// </summary>
    public sealed class KeyboardMacroToolViewModel : ViewModelBase, IDisposable
    {
        #region Win32 常量与 P/Invoke

        private const int WhKeyboardLl = 13;
        private const int WmKeyDown = 0x0100;
        private const int WmKeyUp = 0x0101;
        private const int WmSysKeyDown = 0x0104;
        private const int WmSysKeyUp = 0x0105;
        private const uint LlkhfInjected = 0x10;
        private const uint VkT = 0x54;
        private const uint Vk1 = 0x31;
        private const uint InputKeyboard = 1;
        private const uint KeyeventfKeyUp = 0x0002;

        /// <summary>
        /// 低级键盘钩子回调委托；必须保持字段引用，避免被 GC 回收。
        /// </summary>
        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

        /// <summary>
        /// 低级键盘钩子结构。
        /// </summary>
        [StructLayout(LayoutKind.Sequential)]
        private struct Kbdllhookstruct
        {
            public uint VkCode;
            public uint ScanCode;
            public uint Flags;
            public uint Time;
            public UIntPtr DwExtraInfo;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(
            int idHook,
            LowLevelKeyboardProc lpfn,
            IntPtr hMod,
            uint dwThreadId);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll")]
        private static extern IntPtr CallNextHookEx(
            IntPtr hhk,
            int nCode,
            IntPtr wParam,
            IntPtr lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr GetModuleHandle(string? lpModuleName);

        [StructLayout(LayoutKind.Sequential)]
        private struct Keybdinput
        {
            public ushort WVk;
            public ushort WScan;
            public uint DwFlags;
            public uint Time;
            public UIntPtr DwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Mouseinput
        {
            public int Dx;
            public int Dy;
            public uint MouseData;
            public uint DwFlags;
            public uint Time;
            public UIntPtr DwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Hardwareinput
        {
            public uint Msg;
            public ushort ParamL;
            public ushort ParamH;
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct InputUnion
        {
            [FieldOffset(0)]
            public Mouseinput Mi;

            [FieldOffset(0)]
            public Keybdinput Ki;

            [FieldOffset(0)]
            public Hardwareinput Hi;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Input
        {
            public uint Type;
            public InputUnion U;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(
            uint nInputs,
            [In] Input[] pInputs,
            int cbSize);

        #endregion

        #region 字段

        private readonly LowLevelKeyboardProc _hookProc;
        private IntPtr _hookHandle = IntPtr.Zero;
        private volatile bool _triggerKeyDown;
        private CancellationTokenSource? _macroCts;
        private bool _isEnabled;
        private bool _isRunning;
        private bool _isWaiting;
        private int _pressCount;
        private string _logText = string.Empty;
        private string _initialDelayText = "0";
        private string _durationText = "1.2";
        private string _minIntervalText = "8";
        private string _maxIntervalText = "14";

        #endregion

        #region 绑定属性

        /// <summary>
        /// 是否启用全局 T 键监听。
        /// 绑定到界面开关；开启时安装低级键盘钩子，关闭时卸载并取消正在运行的宏。
        /// </summary>
        public bool IsEnabled
        {
            get => _isEnabled;
            set
            {
                if (!SetProperty(ref _isEnabled, value))
                    return;

                if (value)
                    InstallHook();
                else
                    Disable();

                OnPropertyChanged(nameof(StatusText));
            }
        }

        /// <summary>
        /// 是否正在执行宏。
        /// </summary>
        public bool IsRunning
        {
            get => _isRunning;
            private set
            {
                if (SetProperty(ref _isRunning, value))
                    OnPropertyChanged(nameof(StatusText));
            }
        }

        /// <summary>
        /// 当前状态文本，供界面展示。
        /// </summary>
        public string StatusText =>
            IsWaiting
                ? GetString("key_KeyboardMacro_Waiting", "等待触发延迟")
                : IsRunning
                    ? GetString("key_KeyboardMacro_Running", "宏运行中")
                    : IsEnabled
                        ? GetString("key_KeyboardMacro_Listening", "等待按 T 键")
                        : GetString("key_KeyboardMacro_Idle", "未启用");

        /// <summary>
        /// 是否处于触发后的等待阶段。
        /// </summary>
        public bool IsWaiting
        {
            get => _isWaiting;
            private set
            {
                if (SetProperty(ref _isWaiting, value))
                    OnPropertyChanged(nameof(StatusText));
            }
        }

        /// <summary>
        /// 已模拟按键次数。
        /// </summary>
        public int PressCount
        {
            get => _pressCount;
            private set
            {
                if (SetProperty(ref _pressCount, value))
                    OnPropertyChanged(nameof(PressCountText));
            }
        }

        /// <summary>
        /// 按键次数显示文本。
        /// </summary>
        public string PressCountText => PressCount.ToString(CultureInfo.CurrentCulture);

        /// <summary>
        /// 运行记录文本。
        /// </summary>
        public string LogText
        {
            get => _logText;
            private set => SetProperty(ref _logText, value);
        }

        /// <summary>
        /// 持续时间（秒），默认 0.2。
        /// </summary>
        public string DurationText
        {
            get => _durationText;
            set => SetProperty(ref _durationText, value);
        }

        /// <summary>
        /// 触发后延迟（秒），默认 1。
        /// </summary>
        public string InitialDelayText
        {
            get => _initialDelayText;
            set => SetProperty(ref _initialDelayText, value);
        }

        /// <summary>
        /// 随机间隔最小值（毫秒），默认 10。
        /// </summary>
        public string MinIntervalText
        {
            get => _minIntervalText;
            set => SetProperty(ref _minIntervalText, value);
        }

        /// <summary>
        /// 随机间隔最大值（毫秒），默认 15。
        /// </summary>
        public string MaxIntervalText
        {
            get => _maxIntervalText;
            set => SetProperty(ref _maxIntervalText, value);
        }

        #endregion

        #region 构造与释放

        /// <summary>
        /// 创建键盘宏工具 ViewModel。
        /// </summary>
        public KeyboardMacroToolViewModel()
        {
            // 委托必须保存在字段中，否则钩子回调可能被 GC 回收
            _hookProc = HookCallback;
        }

        /// <summary>
        /// 释放资源：卸载钩子并取消正在运行的宏。
        /// </summary>
        public void Dispose()
        {
            Disable();
        }

        #endregion

        #region 键盘钩子

        /// <summary>
        /// 安装全局低级键盘钩子。
        /// </summary>
        private void InstallHook()
        {
            if (_hookHandle != IntPtr.Zero)
                return;

            try
            {
                _hookHandle = SetWindowsHookEx(
                    WhKeyboardLl,
                    _hookProc,
                    GetModuleHandle(null),
                    0);

                if (_hookHandle == IntPtr.Zero)
                {
                    int error = Marshal.GetLastWin32Error();
                    _isEnabled = false;
                    OnPropertyChanged(nameof(IsEnabled));
                    OnPropertyChanged(nameof(StatusText));
                    AppendLog($"安装键盘钩子失败，Win32 错误码: {error}");
                    YF_Manager_Main.logger?.ErrorInfo(
                        "KeyboardMacroTool",
                        $"SetWindowsHookEx 失败，错误码: {error}");
                    return;
                }

                AppendLog("已启用全局监听，按 T 键触发。");
            }
            catch (Exception ex)
            {
                _isEnabled = false;
                OnPropertyChanged(nameof(IsEnabled));
                OnPropertyChanged(nameof(StatusText));
                AppendLog("安装键盘钩子异常：" + ex.Message);
                YF_Manager_Main.logger?.ErrorInfo("KeyboardMacroTool", ex.Message);
            }
        }

        /// <summary>
        /// 卸载钩子并取消当前宏。
        /// </summary>
        private void Disable()
        {
            _macroCts?.Cancel();

            if (_hookHandle != IntPtr.Zero)
            {
                UnhookWindowsHookEx(_hookHandle);
                _hookHandle = IntPtr.Zero;
            }

            _triggerKeyDown = false;
            AppendLog("已关闭全局监听。");
        }

        /// <summary>
        /// 低级键盘钩子回调：
        /// 只处理非注入的 T 键（VK_T）按下，
        /// 避免宏自己模拟的数字 1 按键再次触发。
        /// </summary>
        private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            try
            {
                if (nCode >= 0)
                {
                    int message = wParam.ToInt32();
                    var data = Marshal.PtrToStructure<Kbdllhookstruct>(lParam);
                    bool isInjected = (data.Flags & LlkhfInjected) != 0;

                    if (!isInjected && data.VkCode == VkT)
                    {
                        if (message == WmKeyDown || message == WmSysKeyDown)
                        {
                            // 只响应第一次按下，过滤长按产生的自动重复
                            if (!_triggerKeyDown)
                            {
                                _triggerKeyDown = true;
                                Application.Current?.Dispatcher.BeginInvoke(
                                    new Action(OnTriggerKeyPressed));
                            }
                        }
                        else if (message == WmKeyUp || message == WmSysKeyUp)
                        {
                            _triggerKeyDown = false;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                YF_Manager_Main.logger?.ErrorInfo("KeyboardMacroTool.HookCallback", ex.Message);
            }

            return CallNextHookEx(_hookHandle, nCode, wParam, lParam);
        }

        /// <summary>
        /// 物理 T 键按下后的处理：满足条件时启动宏。
        /// </summary>
        private void OnTriggerKeyPressed()
        {
            if (!IsEnabled || IsRunning)
                return;

            StartMacro();
        }

        #endregion

        #region 宏执行

        /// <summary>
        /// 启动一次键盘宏。
        /// </summary>
        private void StartMacro()
        {
            if (!TryReadSettings(
                    out double delaySeconds,
                    out double durationSeconds,
                    out double minMs,
                    out double maxMs))
                return;

            _macroCts?.Cancel();
            _macroCts = new CancellationTokenSource();
            IsRunning = true;
            IsWaiting = true;
            PressCount = 0;
            AppendLog(
                $"检测到 T 键，等待 {delaySeconds:0.###} 秒后开始；" +
                $"持续 {durationSeconds:0.###} 秒，随机间隔 {minMs:0.###}-{maxMs:0.###}ms。");

            var thread = new Thread(() => RunMacro(
                TimeSpan.FromSeconds(delaySeconds),
                TimeSpan.FromSeconds(durationSeconds),
                TimeSpan.FromMilliseconds(minMs),
                TimeSpan.FromMilliseconds(maxMs),
                _macroCts.Token))
            {
                IsBackground = true,
                Name = "KeyboardMacro"
            };
            thread.Start();
        }

        /// <summary>
        /// 读取并校验界面参数。
        /// </summary>
        /// <param name="delaySeconds">触发后延迟（秒）</param>
        /// <param name="durationSeconds">持续时间（秒）</param>
        /// <param name="minMs">最小间隔（毫秒）</param>
        /// <param name="maxMs">最大间隔（毫秒）</param>
        /// <returns>参数合法返回 true</returns>
        private bool TryReadSettings(
            out double delaySeconds,
            out double durationSeconds,
            out double minMs,
            out double maxMs)
        {
            delaySeconds = 0;
            durationSeconds = 0;
            minMs = 0;
            maxMs = 0;

            bool ok = double.TryParse(InitialDelayText, NumberStyles.Float, CultureInfo.CurrentCulture, out delaySeconds) &&
                      double.TryParse(DurationText, NumberStyles.Float, CultureInfo.CurrentCulture, out durationSeconds) &&
                      double.TryParse(MinIntervalText, NumberStyles.Float, CultureInfo.CurrentCulture, out minMs) &&
                      double.TryParse(MaxIntervalText, NumberStyles.Float, CultureInfo.CurrentCulture, out maxMs);

            if (!ok)
            {
                SetError("参数格式错误，请输入数字。");
                return false;
            }

            if (delaySeconds < 0 || delaySeconds > 3600)
            {
                SetError("触发后延迟必须在 0-3600 秒之间。");
                return false;
            }

            if (durationSeconds <= 0 || durationSeconds > 3600)
            {
                SetError("持续时间必须在 0-3600 秒之间。");
                return false;
            }

            if (minMs <= 0 || maxMs <= 0 || maxMs < minMs)
            {
                SetError("间隔必须大于 0，且最大间隔不能小于最小间隔。");
                return false;
            }

            return true;
        }

        /// <summary>
        /// 先等待触发延迟，再按随机间隔循环模拟数字 1，直到持续时间结束或被取消。
        /// </summary>
        /// <param name="initialDelay">触发后等待时间</param>
        /// <param name="duration">宏持续时间</param>
        /// <param name="minInterval">最小随机间隔</param>
        /// <param name="maxInterval">最大随机间隔</param>
        /// <param name="token">取消令牌</param>
        private void RunMacro(
            TimeSpan initialDelay,
            TimeSpan duration,
            TimeSpan minInterval,
            TimeSpan maxInterval,
            CancellationToken token)
        {
            int count = 0;
            bool intervalExceeded = false;
            var stopwatch = new Stopwatch();

            try
            {
                // 触发后先等待设定时间，再开始计时和按键
                if (initialDelay > TimeSpan.Zero && !WaitWithCancellation(initialDelay, token))
                    return;

                PostToUi(() => IsWaiting = false);
                stopwatch.Start();

                while (!token.IsCancellationRequested)
                {
                    TimeSpan remaining = duration - stopwatch.Elapsed;
                    if (remaining <= TimeSpan.Zero)
                        break;

                    TimeSpan delay = NextInterval(minInterval, maxInterval);

                    // 随机间隔已经超过剩余时间时，等待剩余时间后自然结束，不再按键
                    if (delay >= remaining)
                    {
                        WaitWithCancellation(remaining, token);
                        intervalExceeded = true;
                        break;
                    }

                    if (!WaitWithCancellation(delay, token))
                        break;

                    if (token.IsCancellationRequested || stopwatch.Elapsed >= duration)
                        break;

                    PressKey1();
                    count++;

                    // 高频按键时不要每次刷新 UI，避免 UI 线程被日志拖慢
                    if (count == 1 || count % 10 == 0)
                    {
                        int snapshot = count;
                        PostToUi(() => PressCount = snapshot);
                    }
                }
            }
            catch (Exception ex)
            {
                YF_Manager_Main.logger?.ErrorInfo("KeyboardMacroTool.RunMacro", ex.Message);
                PostToUi(() => AppendLog("宏执行异常：" + ex.Message));
            }
            finally
            {
                stopwatch.Stop();
                int finalCount = count;
                bool exceeded = intervalExceeded;
                PostToUi(() =>
                {
                    PressCount = finalCount;
                    IsWaiting = false;
                    IsRunning = false;
                    AppendLog(
                        $"宏结束：共按键 {finalCount} 次，耗时 {stopwatch.Elapsed.TotalSeconds:0.###} 秒。" +
                        (exceeded ? "（随机间隔超过剩余时长，未再按键）" : string.Empty));
                });
            }
        }

        /// <summary>
        /// 精确等待指定时间，并响应取消。
        /// 8-14ms 的短间隔使用自旋等待，避免 Thread.Sleep 的 15.6ms 定时器粒度导致间隔失真。
        /// </summary>
        /// <param name="delay">等待时间</param>
        /// <param name="token">取消令牌</param>
        /// <returns>未被取消返回 true</returns>
        private static bool WaitWithCancellation(TimeSpan delay, CancellationToken token)
        {
            var stopwatch = Stopwatch.StartNew();
            bool precise = delay.TotalMilliseconds < 50;

            while (stopwatch.Elapsed < delay)
            {
                if (token.IsCancellationRequested)
                    return false;

                if (precise)
                    Thread.SpinWait(100);
                else
                    Thread.Sleep(2);
            }

            return !token.IsCancellationRequested;
        }

        /// <summary>
        /// 生成一个位于最小值和最大值之间的随机间隔。
        /// </summary>
        /// <param name="min">最小间隔</param>
        /// <param name="max">最大间隔</param>
        /// <returns>随机间隔</returns>
        private static TimeSpan NextInterval(TimeSpan min, TimeSpan max)
        {
            if (max <= min)
                return min;

            double milliseconds = min.TotalMilliseconds +
                                  Random.Shared.NextDouble() * (max - min).TotalMilliseconds;
            return TimeSpan.FromMilliseconds(milliseconds);
        }

        /// <summary>
        /// 模拟按下并释放数字 1。
        /// 使用 SendInput 一次提交按下和释放，减少两次 P/Invoke 的间隔开销；
        /// 注入按键带 LLKHF_INJECTED 标志，钩子会忽略，避免递归触发。
        /// </summary>
        private static void PressKey1()
        {
            var inputs = new Input[2];
            inputs[0].Type = InputKeyboard;
            inputs[0].U.Ki.WVk = (ushort)Vk1;
            inputs[1].Type = InputKeyboard;
            inputs[1].U.Ki.WVk = (ushort)Vk1;
            inputs[1].U.Ki.DwFlags = KeyeventfKeyUp;

            SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>());
        }

        /// <summary>
        /// 将 UI 更新投递到 WPF 主线程。
        /// </summary>
        /// <param name="action">待执行的 UI 操作</param>
        private static void PostToUi(Action action)
        {
            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher == null || dispatcher.CheckAccess())
                action();
            else
                dispatcher.BeginInvoke(action);
        }

        #endregion

        #region 日志与错误

        /// <summary>
        /// 参数错误时更新状态并记录日志。
        /// </summary>
        /// <param name="message">错误信息</param>
        private void SetError(string message)
        {
            IsRunning = false;
            AppendLog(message);
            YF_Manager_Main.logger?.ErrorInfo("KeyboardMacroTool", message);
        }

        /// <summary>
        /// 向运行记录追加一行，并限制最大长度避免无限增长。
        /// </summary>
        /// <param name="message">日志内容</param>
        private void AppendLog(string message)
        {
            string line = $"[{DateTime.Now:HH:mm:ss.fff}] {message}";
            string text = string.IsNullOrEmpty(LogText) ? line : LogText + Environment.NewLine + line;

            const int maxLength = 12000;
            if (text.Length > maxLength)
                text = text[^maxLength..];

            LogText = text;
        }

        /// <summary>
        /// 从语言资源读取字符串，缺失时使用默认值。
        /// </summary>
        /// <param name="key">资源键</param>
        /// <param name="fallback">默认文本</param>
        /// <returns>本地化文本</returns>
        private static string GetString(string key, string fallback)
            => Application.Current?.TryFindResource(key) as string ?? fallback;

        #endregion
    }
}
