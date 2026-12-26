using System;
using System.Diagnostics;
using System.Globalization;
using System.Threading;
using YF_Manager;
using YFrame.Service.Abstractions;

namespace YFrame.ViewModel.Toolbox
{
    /// <summary>
    /// 键盘宏工具 ViewModel：
    /// 开启后全局监听 T 键（VK_T）的物理按键，
    /// 触发后在设定时长内以随机间隔模拟按下数字 1；支持关闭监听和运行中取消。
    /// </summary>
    public sealed class KeyboardMacroToolViewModel : ViewModelBase, IDisposable
    {
        #region 字段

        private readonly IUiDispatcher _uiDispatcher;
        private readonly IGlobalKeyboardHookService _keyboardHook;
        private readonly IInputSimulatorService _inputSimulator;
        private readonly IResourceService _resource;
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
        /// <summary>创建键盘宏工具 ViewModel。</summary>
        /// <param name="uiDispatcher">UI 线程调度服务。</param>
        /// <param name="keyboardHook">全局键盘钩子服务。</param>
        /// <param name="inputSimulator">键盘输入模拟服务。</param>
        /// <param name="resource">本地化资源服务。</param>
        public KeyboardMacroToolViewModel(
            IUiDispatcher uiDispatcher,
            IGlobalKeyboardHookService keyboardHook,
            IInputSimulatorService inputSimulator,
            IResourceService resource)
        {
            _uiDispatcher = uiDispatcher ?? throw new ArgumentNullException(nameof(uiDispatcher));
            _keyboardHook = keyboardHook ?? throw new ArgumentNullException(nameof(keyboardHook));
            _inputSimulator = inputSimulator ?? throw new ArgumentNullException(nameof(inputSimulator));
            _resource = resource ?? throw new ArgumentNullException(nameof(resource));
            _keyboardHook.KeyPressed += OnHookKeyPressed;
        }

        /// <summary>
        /// 释放资源：卸载钩子并取消正在运行的宏。
        /// </summary>
        public void Dispose()
        {
            _keyboardHook.KeyPressed -= OnHookKeyPressed;
            Disable();
        }

        #endregion

        #region 键盘钩子

        /// <summary>安装全局低级键盘钩子。</summary>
        private void InstallHook()
        {
            if (_keyboardHook.Start())
            {
                AppendLog("已启用全局监听，按 T 键触发。");
                return;
            }

            _isEnabled = false;
            OnPropertyChanged(nameof(IsEnabled));
            OnPropertyChanged(nameof(StatusText));
            AppendLog("安装键盘钩子失败，请查看日志。");
        }

        /// <summary>卸载钩子并取消当前宏。</summary>
        private void Disable()
        {
            _macroCts?.Cancel();
            _keyboardHook.Stop();
            AppendLog("已关闭全局监听。");
        }

        /// <summary>过滤物理 T 键并切回 UI 线程处理。</summary>
        /// <param name="token">按键标识。</param>
        private void OnHookKeyPressed(string token)
        {
            if (!string.Equals(token, "t", StringComparison.OrdinalIgnoreCase))
                return;

            _uiDispatcher.Post(OnTriggerKeyPressed);
        }

        /// <summary>物理 T 键按下后的处理：满足条件时启动宏。</summary>
        private void OnTriggerKeyPressed()
        {
            if (!IsEnabled || IsRunning)
                return;

            StartMacro();
        }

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

        /// <summary>模拟按下并释放数字 1。</summary>
        private void PressKey1()
        {
            _inputSimulator.SendKey(0x31);
        }

        /// <summary>将 UI 更新投递到 WPF 主线程。</summary>
        /// <param name="action">待执行的 UI 操作。</param>
        private void PostToUi(Action action)
        {
            _uiDispatcher.Post(action);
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
        private string GetString(string key, string fallback)
            => _resource.TryGetString(key) ?? fallback;

        #endregion
    }
}
