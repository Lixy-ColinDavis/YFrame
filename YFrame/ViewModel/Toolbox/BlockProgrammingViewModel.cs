using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using YF_Manager;
using YFrame.Model.Toolbox;

namespace YFrame.ViewModel.Toolbox
{
    /// <summary>
    /// 积木键盘宏 ViewModel：
    /// 管理积木脚本、全局键盘触发、运行/停止、日志和脚本执行引擎。
    /// </summary>
    public sealed class BlockProgrammingViewModel : ViewModelBase, IDisposable
    {
        #region Win32 钩子

        private const int WhKeyboardLl = 13;
        private const int WmKeyDown = 0x0100;
        private const int WmKeyUp = 0x0101;
        private const int WmSysKeyDown = 0x0104;
        private const int WmSysKeyUp = 0x0105;

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        private struct Kbdllhookstruct
        {
            /// <summary>虚拟键码，例如 0x31 表示数字 1。</summary>
            public uint VkCode;

            /// <summary>硬件扫描码。</summary>
            public uint ScanCode;

            /// <summary>按键标志；LLKHF_INJECTED 表示由程序模拟。</summary>
            public uint Flags;

            /// <summary>事件时间戳。</summary>
            public uint Time;

            /// <summary>附加信息。</summary>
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

        private const uint InputKeyboard = 1;
        private const uint KeyeventfKeyUp = 0x0002;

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
            [FieldOffset(0)] public Mouseinput Mi;
            [FieldOffset(0)] public Keybdinput Ki;
            [FieldOffset(0)] public Hardwareinput Hi;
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

        #region 字段与事件

        private readonly LowLevelKeyboardProc _hookProc;
        private IntPtr _hookHandle = IntPtr.Zero;

        // 记录当前按下的物理键，用于过滤长按产生的重复 KeyDown
        private readonly HashSet<uint> _pressedKeys = new();
        private CancellationTokenSource? _runCts;
        private TaskCompletionSource<string>? _keyInputTcs;
        private volatile int _activeRuns;
        private long _suppressTriggerUntilTicks;
        private bool _isRunning;
        private string _statusText = "未运行";
        private readonly DispatcherTimer _saveTimer;
        private bool _loadingScript;

        private static readonly JsonSerializerOptions ScriptJsonOptions = new()
        {
            WriteIndented = true,
            Converters = { new JsonStringEnumConverter() }
        };

        /// <summary>积木结构发生变化时通知 View 重绘画布。</summary>
        public event Action? LayoutChanged;

        /// <summary>根脚本链。</summary>
        public ObservableCollection<BlockChain> Scripts { get; } = new();

        /// <summary>运行日志。</summary>
        public ObservableCollection<BlockLogEntry> Logs { get; } = new();

        /// <summary>触发键选项。</summary>
        public IReadOnlyList<KeyOption> KeyOptions { get; } = new[]
        {
            new KeyOption("any", "任意键"),
            new KeyOption(" ", "空格"),
            new KeyOption("Enter", "回车 Enter"),
            new KeyOption("ArrowUp", "↑ 上"),
            new KeyOption("ArrowDown", "↓ 下"),
            new KeyOption("ArrowLeft", "← 左"),
            new KeyOption("ArrowRight", "→ 右"),
            new KeyOption("w", "W"),
            new KeyOption("a", "A"),
            new KeyOption("s", "S"),
            new KeyOption("d", "D"),
            new KeyOption("t", "T"),
            new KeyOption("1", "1"),
            new KeyOption("2", "2")
        };

        #endregion

        #region 绑定属性与命令

        /// <summary>是否处于监听状态。</summary>
        public bool IsRunning
        {
            get => _isRunning;
            private set
            {
                if (!SetProperty(ref _isRunning, value))
                    return;

                OnPropertyChanged(nameof(IsIdle));
                OnPropertyChanged(nameof(StatusText));
                CommandManager.InvalidateRequerySuggested();
            }
        }

        /// <summary>是否正在执行脚本。</summary>
        public bool IsExecuting => _activeRuns > 0;

        /// <summary>是否未运行。</summary>
        public bool IsIdle => !IsRunning && !IsExecuting;

        /// <summary>运行状态文本。</summary>
        public string StatusText
        {
            get => _statusText;
            private set => SetProperty(ref _statusText, value);
        }

        /// <summary>运行命令。</summary>
        public ICommand RunCommand { get; }

        /// <summary>停止命令。</summary>
        public ICommand StopCommand { get; }

        /// <summary>清空画布命令。</summary>
        public ICommand ClearCommand { get; }

        #endregion

        #region 构造与生命周期

        /// <summary>
        /// 创建积木键盘宏 ViewModel。
        /// </summary>
        public BlockProgrammingViewModel()
        {
            _hookProc = HookCallback;
            RunCommand = new YF_RelayCommand<object>(_ => Run(), _ => !IsRunning);
            StopCommand = new YF_RelayCommand<object>(_ => Stop(), _ => IsRunning);
            ClearCommand = new YF_RelayCommand<object>(_ => Clear(), _ => !IsExecuting);
            _saveTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(350)
            };
            _saveTimer.Tick += (_, _) =>
            {
                _saveTimer.Stop();
                SaveScriptsNow();
            };

            AddLog("sys", "欢迎使用积木键盘宏 · 从左侧拖出积木开始");
            LoadScripts();

            // 应用退出前再保存一次，避免最后一次修改还在防抖计时器里
            if (Application.Current != null)
                Application.Current.Exit += OnApplicationExit;
        }

        private void OnApplicationExit(object? sender, ExitEventArgs e)
            => SaveScriptsNow();

        /// <summary>释放钩子并停止脚本。</summary>
        public void Dispose()
        {
            SaveScriptsNow();
            _saveTimer.Stop();
            Stop();
        }

        #endregion

        #region 画布操作

        /// <summary>创建一个指定类型的积木节点。</summary>
        public BlockNode CreateNode(BlockKind kind)
        {
            return new BlockNode
            {
                Kind = kind,
                TriggerKey = kind == BlockKind.WhenKey ? "any" : string.Empty
            };
        }

        /// <summary>向画布添加一个根脚本。</summary>
        /// <param name="kind">积木类型</param>
        /// <param name="x">画布 X 坐标</param>
        /// <param name="y">画布 Y 坐标</param>
        /// <returns>新积木节点</returns>
        public BlockNode AddRoot(BlockKind kind, double x, double y)
        {
            var node = CreateNode(kind);
            var chain = new BlockChain { X = Math.Max(0, x), Y = Math.Max(0, y) };
            chain.Blocks.Add(node);
            Scripts.Add(chain);
            AttachNode(node);
            ScheduleSave();
            LayoutChanged?.Invoke();
            return node;
        }

        /// <summary>向指定链插入一个积木。</summary>
        /// <param name="chain">目标链</param>
        /// <param name="node">积木</param>
        /// <param name="index">插入位置；小于 0 时追加</param>
        public void InsertNode(BlockChain chain, BlockNode node, int index)
        {
            if (index < 0 || index > chain.Blocks.Count)
                index = chain.Blocks.Count;
            chain.Blocks.Insert(index, node);
            AttachNode(node);
            ScheduleSave();
            LayoutChanged?.Invoke();
        }

        /// <summary>
        /// 获取积木及其同一链中后续的所有积木，作为整体拖拽的子树。
        /// </summary>
        public IReadOnlyList<BlockNode> GetFollowingSegment(BlockNode node)
        {
            var location = FindChain(node);
            if (location == null)
                return Array.Empty<BlockNode>();

            return location.Value.Chain.Blocks
                .Skip(location.Value.Index)
                .ToList();
        }

        /// <summary>
        /// 移动一棵积木子树：节点本身、其循环体和同一链后续积木一起移动。
        /// </summary>
        public bool MoveNodeTree(
            BlockNode node,
            BlockNode? target,
            bool intoLoop,
            double x,
            double y)
        {
            var source = FindChain(node);
            if (source == null)
                return false;

            var segment = source.Value.Chain.Blocks
                .Skip(source.Value.Index)
                .ToList();

            if (target != null)
            {
                // 不能把子树放到自己、自己的后代，或同一段后继子树里面
                if (segment.Any(block => block == target || IsDescendant(block, target)))
                    return false;
            }

            if (node.IsHat && target != null)
                return false;

            // 先从原链移除整段，再统一插入目标位置
            for (int i = segment.Count - 1; i >= 0; i--)
                source.Value.Chain.Blocks.RemoveAt(source.Value.Index + i);
            RemoveEmptyRoot(source.Value.Chain);

            if (target == null)
            {
                var chain = new BlockChain { X = Math.Max(0, x), Y = Math.Max(0, y) };
                foreach (var block in segment)
                    chain.Blocks.Add(block);
                Scripts.Add(chain);
            }
            else if (intoLoop && target.Kind == BlockKind.Loop)
            {
                foreach (var block in segment)
                    target.Children.Blocks.Add(block);
            }
            else
            {
                var destination = FindChain(target);
                if (destination == null)
                    return false;

                int insertAt = destination.Value.Index + 1;
                foreach (var block in segment)
                    destination.Value.Chain.Blocks.Insert(insertAt++, block);
            }

            foreach (var block in segment)
                AttachNode(block);

            ScheduleSave();
            LayoutChanged?.Invoke();
            return true;
        }

        /// <summary>向指定链追加一个积木。</summary>
        public void AppendToChain(BlockChain chain, BlockNode node)
        {
            chain.Blocks.Add(node);
            AttachNode(node);
            ScheduleSave();
            LayoutChanged?.Invoke();
        }

        /// <summary>把新积木插入到目标积木之后。</summary>
        public void InsertAfter(BlockNode target, BlockNode node)
        {
            var location = FindChain(target);
            if (location == null)
                return;

            location.Value.Chain.Blocks.Insert(location.Value.Index + 1, node);
            AttachNode(node);
            ScheduleSave();
            LayoutChanged?.Invoke();
        }

        /// <summary>把新积木插入到目标循环体末尾。</summary>
        public void InsertIntoLoop(BlockNode target, BlockNode node)
        {
            if (target.Kind != BlockKind.Loop)
                return;

            target.Children.Blocks.Add(node);
            AttachNode(node);
            ScheduleSave();
            LayoutChanged?.Invoke();
        }

        /// <summary>把积木移动到目标位置。</summary>
        /// <param name="node">被移动积木</param>
        /// <param name="target">目标积木；null 表示画布空白处</param>
        /// <param name="intoLoop">是否放入目标循环体</param>
        /// <param name="x">根脚本 X 坐标</param>
        /// <param name="y">根脚本 Y 坐标</param>
        /// <returns>是否移动成功</returns>
        public bool MoveNode(BlockNode node, BlockNode? target, bool intoLoop, double x, double y)
        {
            if (target != null && (target == node || IsDescendant(node, target)))
                return false;

            if (node.IsHat && target != null)
                return false;

            var oldLocation = FindChain(node);
            if (oldLocation == null)
                return false;

            if (target == null)
            {
                oldLocation.Value.Chain.Blocks.RemoveAt(oldLocation.Value.Index);
                RemoveEmptyRoot(oldLocation.Value.Chain);

                var chain = new BlockChain { X = Math.Max(0, x), Y = Math.Max(0, y) };
                chain.Blocks.Add(node);
                Scripts.Add(chain);
                AttachNode(node);
                ScheduleSave();
                LayoutChanged?.Invoke();
                return true;
            }

            if (intoLoop && target.Kind == BlockKind.Loop)
            {
                oldLocation.Value.Chain.Blocks.RemoveAt(oldLocation.Value.Index);
                RemoveEmptyRoot(oldLocation.Value.Chain);
                target.Children.Blocks.Add(node);
                AttachNode(node);
                ScheduleSave();
                LayoutChanged?.Invoke();
                return true;
            }

            var targetLocation = FindChain(target);
            if (targetLocation == null)
                return false;

            // 同一链内先删除再插入时，目标索引可能因删除而前移
            int targetIndex = targetLocation.Value.Index;
            if (oldLocation.Value.Chain == targetLocation.Value.Chain &&
                oldLocation.Value.Index < targetIndex)
                targetIndex--;

            oldLocation.Value.Chain.Blocks.RemoveAt(oldLocation.Value.Index);
            RemoveEmptyRoot(oldLocation.Value.Chain);

            var destination = targetLocation.Value;
            var insertAt = targetIndex + 1;
            if (insertAt > destination.Chain.Blocks.Count)
                insertAt = destination.Chain.Blocks.Count;
            destination.Chain.Blocks.Insert(insertAt, node);
            AttachNode(node);
            ScheduleSave();
            LayoutChanged?.Invoke();
            return true;
        }

        /// <summary>删除一个积木及其后续内容。</summary>
        public void RemoveNode(BlockNode node)
        {
            var location = FindChain(node);
            if (location == null)
                return;

            location.Value.Chain.Blocks.RemoveAt(location.Value.Index);
            RemoveEmptyRoot(location.Value.Chain);
            ScheduleSave();
            LayoutChanged?.Invoke();
        }

        /// <summary>清空全部脚本。</summary>
        public void Clear()
        {
            if (IsExecuting)
                Stop();

            Scripts.Clear();
            ScheduleSave();
            LayoutChanged?.Invoke();
            AddLog("sys", "画布已清空");
        }

        private void RemoveEmptyRoot(BlockChain chain)
        {
            if (chain.Blocks.Count == 0 && Scripts.Contains(chain))
                Scripts.Remove(chain);
        }

        private bool IsDescendant(BlockNode parent, BlockNode node)
        {
            foreach (var child in parent.Children.Blocks)
            {
                if (child == node || IsDescendant(child, node))
                    return true;
            }

            return false;
        }

        private (BlockChain Chain, int Index)? FindChain(BlockNode node)
        {
            foreach (var chain in Scripts)
            {
                var result = FindInChain(chain, node);
                if (result != null)
                    return result;
            }

            return null;
        }

        private (BlockChain Chain, int Index)? FindInChain(BlockChain chain, BlockNode node)
        {
            for (int i = 0; i < chain.Blocks.Count; i++)
            {
                if (chain.Blocks[i] == node)
                    return (chain, i);

                var nested = FindInChain(chain.Blocks[i].Children, node);
                if (nested != null)
                    return nested;
            }

            return null;
        }

        #endregion

        #region 运行控制

        /// <summary>开始监听触发键。</summary>
        public void Run()
        {
            if (IsRunning)
                return;

            SaveScriptsNow();

            bool hasHat = Scripts.Any(chain =>
                chain.Blocks.Count > 0 && chain.Blocks[0].IsHat);

            if (!hasHat)
            {
                AddLog("err", "运行失败：画布上没有「开始」积木");
                StatusText = "未运行";
                return;
            }

            _runCts?.Cancel();
            _runCts = new CancellationTokenSource();
            IsRunning = true;
            StatusText = "监听中 · 等待触发";

            if (!InstallHook())
            {
                IsRunning = false;
                StatusText = "钩子安装失败";
                return;
            }

            AddLog("sys", $"▶ 开始监听 · {Scripts.Count} 条脚本就绪");
        }

        /// <summary>停止监听并取消执行。</summary>
        public void Stop()
        {
            SaveScriptsNow();
            _runCts?.Cancel();
            _runCts = null;
            UninstallHook();

            _activeRuns = 0;
            _keyInputTcs?.TrySetCanceled();
            _keyInputTcs = null;
            IsRunning = false;
            StatusText = "已停止";
            OnPropertyChanged(nameof(IsExecuting));
            AddLog("err", "⏹ 已停止全部脚本");
        }

        /// <summary>画布点击触发 when_click 脚本。</summary>
        public void TriggerCanvasClick()
        {
            if (!IsRunning || IsExecuting)
                return;

            var roots = Scripts
                .Where(chain => chain.Blocks.Count > 0 &&
                                chain.Blocks[0].Kind == BlockKind.WhenClick)
                .ToList();

            if (roots.Count == 0)
                return;

            AddLog("evt", "🖱 鼠标点击画布 → 触发脚本");
            foreach (var root in roots)
                _ = ExecuteScriptAsync(root);
        }

        #endregion

        #region 钩子实现

        private bool InstallHook()
        {
            if (_hookHandle != IntPtr.Zero)
                return true;

            _hookHandle = SetWindowsHookEx(
                WhKeyboardLl,
                _hookProc,
                GetModuleHandle(null),
                0);

            if (_hookHandle == IntPtr.Zero)
            {
                int error = Marshal.GetLastWin32Error();
                AddLog("err", $"安装键盘钩子失败，Win32 错误码: {error}");
                return false;
            }

            return true;
        }

        private void UninstallHook()
        {
            if (_hookHandle == IntPtr.Zero)
                return;

            UnhookWindowsHookEx(_hookHandle);
            _hookHandle = IntPtr.Zero;
            lock (_pressedKeys)
                _pressedKeys.Clear();
        }

        /// <summary>
        /// 低级键盘钩子回调。系统每收到一次键盘事件就调用一次。
        /// 钩子回调必须尽快返回，不能在这里执行耗时操作。
        /// </summary>
        /// <param name="nCode">钩子状态码；小于 0 表示当前消息不需要处理，直接交给下一个钩子。</param>
        /// <param name="wParam">键盘消息类型，例如 WM_KEYDOWN、WM_KEYUP、WM_SYSKEYDOWN。</param>
        /// <param name="lParam">指向 KBDLLHOOKSTRUCT 的指针，包含虚拟键码、扫描码和注入标志。</param>
        /// <returns>通常返回 CallNextHookEx 的结果；返回非零值会阻止事件继续传递。</returns>
        private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            try
            {
                // nCode < 0 时系统要求不要处理，直接放行
                if (nCode >= 0)
                {
                    // wParam 在这里是键盘消息编号，不是普通窗口句柄
                    int message = wParam.ToInt32();

                    // lParam 指向 KBDLLHOOKSTRUCT，用结构体读出按键信息
                    var data = Marshal.PtrToStructure<Kbdllhookstruct>(lParam);

                    // 不区分物理输入和远程桌面注入输入；
                    // 只要求脚本执行完成前不要再次触发。
                    if (message is WmKeyDown or WmSysKeyDown)
                    {
                        if (_activeRuns > 0 ||
                            Environment.TickCount64 < Interlocked.Read(ref _suppressTriggerUntilTicks))
                            return CallNextHookEx(_hookHandle, nCode, wParam, lParam);

                        // 按虚拟键码记录按下状态；同一个键的自动重复只处理第一次
                        bool repeated;
                        lock (_pressedKeys)
                            repeated = !_pressedKeys.Add(data.VkCode);

                        if (repeated)
                            return CallNextHookEx(_hookHandle, nCode, wParam, lParam);

                        string token = MapVirtualKey(data.VkCode);

                        // 钩子线程不直接操作界面，切回 WPF UI 线程再做判断
                        Application.Current?.Dispatcher.BeginInvoke(
                            new Action(() => OnPhysicalKeyPressed(token)));
                    }
                    else if (message is WmKeyUp or WmSysKeyUp)
                    {
                        // 松开后移除记录，下一次按下才能重新触发
                        lock (_pressedKeys)
                            _pressedKeys.Remove(data.VkCode);
                    }
                }
            }
            catch (Exception ex)
            {
                // 钩子内部异常不能向外抛，否则会影响系统键盘消息链
                YF_Manager_Main.logger?.ErrorInfo("BlockProgramming.HookCallback", ex.Message);
            }

            // 放行给下一个钩子，保证其他程序和系统快捷键正常工作
            return CallNextHookEx(_hookHandle, nCode, wParam, lParam);
        }

        private void OnPhysicalKeyPressed(string token)
        {
            if (!IsRunning)
                return;

            // 等待键盘输入块优先接收按键
            if (_keyInputTcs != null)
            {
                var tcs = _keyInputTcs;
                _keyInputTcs = null;
                tcs.TrySetResult(token);
                return;
            }

            if (IsExecuting ||
                Environment.TickCount64 < Interlocked.Read(ref _suppressTriggerUntilTicks))
                return;

            var roots = Scripts
                .Where(chain => chain.Blocks.Count > 0 &&
                                chain.Blocks[0].Kind == BlockKind.WhenKey &&
                                MatchesTrigger(chain.Blocks[0].TriggerKey, token))
                .ToList();

            if (roots.Count == 0)
                return;

            AddLog("evt", $"🔔 按下「{KeyDisplay(token)}」→ 触发脚本");
            foreach (var root in roots)
                _ = ExecuteScriptAsync(root);
        }

        private static bool MatchesTrigger(string trigger, string token)
            => trigger == "any" || string.Equals(trigger, token, StringComparison.OrdinalIgnoreCase);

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

        private static string KeyDisplay(string token) => token switch
        {
            " " => "空格",
            "Enter" => "回车 Enter",
            "ArrowUp" => "↑ 上",
            "ArrowDown" => "↓ 下",
            "ArrowLeft" => "← 左",
            "ArrowRight" => "→ 右",
            "any" => "任意键",
            _ when token.StartsWith("vk:", StringComparison.Ordinal) => token[3..],
            _ => token.ToUpperInvariant()
        };

        #endregion

        #region 执行引擎

        private async Task ExecuteScriptAsync(BlockChain root)
        {
            if (_runCts == null)
                return;

            _activeRuns++;
            OnPropertyChanged(nameof(IsExecuting));
            StatusText = "执行中";
            AddLog("sys", "▶ 脚本开始执行");

            try
            {
                // 跳过帽子块，从后续积木开始执行
                var body = new BlockChain();
                foreach (var block in root.Blocks.Skip(1))
                    body.Blocks.Add(block);

                await ExecuteChainAsync(body, _runCts.Token);
            }
            catch (OperationCanceledException)
            {
                // 用户停止，属于正常取消
            }
            catch (Exception ex)
            {
                AddLog("err", "脚本异常：" + ex.Message);
                YF_Manager_Main.logger?.ErrorInfo("BlockProgramming.Execute", ex.Message);
            }
            finally
            {
                _activeRuns = Math.Max(0, _activeRuns - 1);
                if (_activeRuns == 0)
                {
                    // 给最后一批模拟按键留出排空时间，避免它们退出后再次触发脚本
                    Interlocked.Exchange(
                        ref _suppressTriggerUntilTicks,
                        Environment.TickCount64 + 120);
                }

                OnPropertyChanged(nameof(IsExecuting));
                if (_activeRuns == 0 && IsRunning)
                    StatusText = "监听中 · 等待触发";
                AddLog("sys", "■ 脚本执行结束");
            }
        }

        private async Task ExecuteChainAsync(BlockChain chain, CancellationToken token)
        {
            foreach (var block in chain.Blocks)
            {
                token.ThrowIfCancellationRequested();

                switch (block.Kind)
                {
                    case BlockKind.Wait:
                    {
                        int ms = block.WaitInSeconds
                            ? Math.Max(0, block.WaitValue) * 1000
                            : Math.Max(0, block.WaitValue);
                        await Task.Delay(ms, token);
                        break;
                    }
                    case BlockKind.Loop:
                    {
                        if (block.LoopUntilDuration)
                        {
                            var duration = TimeSpan.FromSeconds(Math.Max(0, block.LoopDurationSeconds));
                            var loopWatch = Stopwatch.StartNew();

                            while (!token.IsCancellationRequested && loopWatch.Elapsed < duration)
                            {
                                await ExecuteChainAsync(block.Children, token);

                                // 循环体没有等待/按键时让出 UI 线程，避免空转卡死
                                await Task.Yield();
                            }
                        }
                        else
                        {
                            int count = block.LoopCount;
                            int index = 0;
                            while (!token.IsCancellationRequested && (count == 0 || index < count))
                            {
                                await ExecuteChainAsync(block.Children, token);
                                index++;
                            }
                        }

                        break;
                    }
                    case BlockKind.Random:
                    {
                        int lo = Math.Min(block.RandomMin, block.RandomMax);
                        int hi = Math.Max(block.RandomMin, block.RandomMax);
                        _ = Random.Shared.Next(lo, hi + 1);
                        break;
                    }
                    case BlockKind.KeyIn:
                    {
                        string key = await WaitForKeyAsync(token);
                        break;
                    }
                    case BlockKind.PressKey:
                    {
                        string key = string.IsNullOrWhiteSpace(block.PressKey) ? "2" : block.PressKey;
                        ushort vk = KeyToVirtualKey(key);
                        if (vk != 0)
                        {
                            SendKey(vk);
                            AddLog("sys", $"⌨ 按下「{KeyDisplay(key)}」");
                        }
                        break;
                    }
                    case BlockKind.RepeatKey:
                    {
                        string key = string.IsNullOrWhiteSpace(block.PressKey) ? "1" : block.PressKey;
                        double seconds = Math.Max(0, block.BurstDuration);
                        double minMs = Math.Max(0.1, block.BurstMinMs);
                        double maxMs = Math.Max(minMs, block.BurstMaxMs);
                        AddLog("sys", $"⌨ 连按「{KeyDisplay(key)}」{seconds:0.###} 秒，间隔 {minMs:0.###}-{maxMs:0.###}ms");
                        int count = await Task.Run(
                            () => RepeatKeyCore(key, seconds, minMs, maxMs, token),
                            token);
                        AddLog("sys", $"⌨ 连按结束，共 {count} 次");
                        break;
                    }
                }
            }
        }

        private async Task<string> WaitForKeyAsync(CancellationToken token)
        {
            var tcs = new TaskCompletionSource<string>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            _keyInputTcs = tcs;

            using var registration = token.Register(() => tcs.TrySetCanceled(token));
            return await tcs.Task;
        }

        /// <summary>
        /// 在指定时长内按随机毫秒间隔模拟按键。
        /// </summary>
        private static int RepeatKeyCore(
            string key,
            double seconds,
            double minMs,
            double maxMs,
            CancellationToken token)
        {
            ushort vk = KeyToVirtualKey(key);
            if (vk == 0)
                return 0;

            var total = TimeSpan.FromSeconds(seconds);
            var elapsed = Stopwatch.StartNew();
            int count = 0;

            while (!token.IsCancellationRequested && elapsed.Elapsed < total)
            {
                TimeSpan remaining = total - elapsed.Elapsed;
                if (remaining <= TimeSpan.Zero)
                    break;

                double delayMs = minMs + Random.Shared.NextDouble() * (maxMs - minMs);
                var delay = TimeSpan.FromMilliseconds(delayMs);

                if (delay >= remaining)
                {
                    WaitPrecise(remaining, token);
                    break;
                }

                if (!WaitPrecise(delay, token))
                    break;

                if (token.IsCancellationRequested || elapsed.Elapsed >= total)
                    break;

                SendKey(vk);
                count++;
            }

            return count;
        }

        /// <summary>
        /// 高精度等待；亚毫秒级间隔使用自旋，避免系统定时器粒度造成明显偏差。
        /// </summary>
        private static bool WaitPrecise(TimeSpan delay, CancellationToken token)
        {
            var sw = Stopwatch.StartNew();
            bool spin = delay.TotalMilliseconds < 20;

            while (sw.Elapsed < delay)
            {
                if (token.IsCancellationRequested)
                    return false;

                if (spin)
                    Thread.SpinWait(100);
                else
                    Thread.Sleep(1);
            }

            return !token.IsCancellationRequested;
        }

        /// <summary>把按键标记转换为虚拟键码。</summary>
        private static ushort KeyToVirtualKey(string key)
        {
            return key switch
            {
                "1" => 0x31,
                "2" => 0x32,
                "3" => 0x33,
                "4" => 0x34,
                "5" => 0x35,
                "6" => 0x36,
                "7" => 0x37,
                "8" => 0x38,
                "9" => 0x39,
                "0" => 0x30,
                "w" => 0x57,
                "a" => 0x41,
                "s" => 0x53,
                "d" => 0x44,
                "t" => 0x54,
                " " => 0x20,
                "Enter" => 0x0D,
                "ArrowUp" => 0x26,
                "ArrowDown" => 0x28,
                "ArrowLeft" => 0x25,
                "ArrowRight" => 0x27,
                _ => 0
            };
        }

        /// <summary>
        /// 模拟按下并释放一个按键。
        /// 与旧版键盘宏保持一致：一次 SendInput 提交按下/释放，不写 dwExtraInfo。
        /// </summary>
        private static void SendKey(ushort vk)
        {
            var inputs = new Input[2];
            inputs[0].Type = InputKeyboard;
            inputs[0].U.Ki.WVk = vk;

            inputs[1].Type = InputKeyboard;
            inputs[1].U.Ki.WVk = vk;
            inputs[1].U.Ki.DwFlags = KeyeventfKeyUp;

            SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>());
        }

        #endregion

        #region 日志

        /// <summary>脚本自动保存文件路径。</summary>
        public static string ScriptFilePath
        {
            get
            {
                string configured = Config.ScriptPath;
                if (string.IsNullOrWhiteSpace(configured))
                    configured = Path.Combine("Config", "Script");

                string directory = Path.IsPathRooted(configured)
                    ? configured
                    : Path.Combine(AppContext.BaseDirectory, configured);

                return Path.Combine(directory, "keyboard-macro.json");
            }
        }

        /// <summary>节点参数变化后延迟保存，避免连续输入时频繁写盘。</summary>
        private void ScheduleSave()
        {
            if (_loadingScript)
                return;

            _saveTimer.Stop();
            _saveTimer.Start();
        }

        /// <summary>立即把当前脚本写入磁盘。</summary>
        public void SaveScriptsNow()
        {
            if (_loadingScript)
                return;

            try
            {
                var file = new ScriptFileDto
                {
                    Version = 1,
                    Scripts = Scripts.Select(chain => new ChainDto
                    {
                        X = chain.X,
                        Y = chain.Y,
                        Blocks = chain.Blocks.Select(ToDto).ToList()
                    }).ToList()
                };

                string path = ScriptFilePath;
                string? directory = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(directory))
                    Directory.CreateDirectory(directory);

                string temp = path + ".tmp";
                string json = JsonSerializer.Serialize(file, ScriptJsonOptions);
                File.WriteAllText(temp, json, new UTF8Encoding(false));
                File.Move(temp, path, true);
            }
            catch (Exception ex)
            {
                AddLog("err", "自动保存脚本失败：" + ex.Message);
            }
        }

        /// <summary>启动时恢复上次保存的脚本。</summary>
        private void LoadScripts()
        {
            string path = ScriptFilePath;
            if (!File.Exists(path))
                return;

            _loadingScript = true;
            try
            {
                string json = File.ReadAllText(path, Encoding.UTF8);
                var file = JsonSerializer.Deserialize<ScriptFileDto>(json, ScriptJsonOptions);
                if (file?.Scripts == null)
                    return;

                foreach (var chainDto in file.Scripts)
                {
                    var chain = new BlockChain { X = chainDto.X, Y = chainDto.Y };
                    foreach (var blockDto in chainDto.Blocks)
                    {
                        var node = FromDto(blockDto);
                        if (node != null)
                            chain.Blocks.Add(node);
                    }

                    if (chain.Blocks.Count > 0)
                        Scripts.Add(chain);
                }

                foreach (var chain in Scripts)
                    foreach (var node in chain.Blocks)
                        AttachNode(node);

                AddLog("sys", $"已恢复自动保存脚本：{Scripts.Count} 条");
            }
            catch (Exception ex)
            {
                AddLog("err", "读取自动保存脚本失败：" + ex.Message);
            }
            finally
            {
                _loadingScript = false;
            }
        }

        private static BlockDto ToDto(BlockNode node)
        {
            return new BlockDto
            {
                Kind = node.Kind,
                TriggerKey = node.TriggerKey,
                WaitValue = node.WaitValue,
                WaitInSeconds = node.WaitInSeconds,
                LoopCount = node.LoopCount,
                LoopUntilDuration = node.LoopUntilDuration,
                LoopDurationSeconds = node.LoopDurationSeconds,
                RandomMin = node.RandomMin,
                RandomMax = node.RandomMax,
                PressKey = node.PressKey,
                Children = node.Children.Blocks.Select(ToDto).ToList()
            };
        }

        private static BlockNode? FromDto(BlockDto dto)
        {
            if (!Enum.IsDefined(dto.Kind))
                return null;

            var node = new BlockNode
            {
                Kind = dto.Kind,
                TriggerKey = dto.TriggerKey ?? "any",
                WaitValue = dto.WaitValue,
                WaitInSeconds = dto.WaitInSeconds,
                LoopCount = dto.LoopCount,
                LoopUntilDuration = dto.LoopUntilDuration,
                LoopDurationSeconds = dto.LoopDurationSeconds,
                RandomMin = dto.RandomMin,
                RandomMax = dto.RandomMax,
                PressKey = string.IsNullOrWhiteSpace(dto.PressKey) ? "2" : dto.PressKey
            };

            if (dto.Children != null)
            {
                foreach (var childDto in dto.Children)
                {
                    var child = FromDto(childDto);
                    if (child != null)
                        node.Children.Blocks.Add(child);
                }
            }

            return node;
        }

        private void AttachNode(BlockNode node)
        {
            node.PropertyChanged -= OnNodePropertyChanged;
            node.PropertyChanged += OnNodePropertyChanged;

            foreach (var child in node.Children.Blocks)
                AttachNode(child);
        }

        private void OnNodePropertyChanged(object? sender, PropertyChangedEventArgs e)
            => ScheduleSave();

        /// <summary>追加一条关键日志，同时写入系统日志。</summary>
        public void AddLog(string level, string message)
        {
            Logs.Add(new BlockLogEntry
            {
                Time = DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture),
                Level = level,
                Message = message
            });

            while (Logs.Count > 200)
                Logs.RemoveAt(0);

            string text = "[键盘宏] " + message;
            if (level == "err")
                YF_Manager_Main.logger?.ErrorInfo("KeyboardMacro", message);
            else
                YF_Manager_Main.logger?.LogInfo(text);
        }

        /// <summary>清空日志。</summary>
        public void ClearLogs() => Logs.Clear();

        #endregion

        /// <summary>触发键选项。</summary>
        public sealed record KeyOption(string Token, string Display);

        private sealed class ScriptFileDto
        {
            public int Version { get; set; } = 1;
            public List<ChainDto> Scripts { get; set; } = new();
        }

        private sealed class ChainDto
        {
            public double X { get; set; }
            public double Y { get; set; }
            public List<BlockDto> Blocks { get; set; } = new();
        }

        private sealed class BlockDto
        {
            public BlockKind Kind { get; set; }
            public string? TriggerKey { get; set; }
            public int WaitValue { get; set; }
            public bool WaitInSeconds { get; set; }
            public int LoopCount { get; set; }
            public bool LoopUntilDuration { get; set; }
            public double LoopDurationSeconds { get; set; }
            public int RandomMin { get; set; }
            public int RandomMax { get; set; }
            public string? PressKey { get; set; }
            public List<BlockDto>? Children { get; set; }
        }
    }
}
