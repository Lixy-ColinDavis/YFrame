using System.Collections.ObjectModel;
using YF_Manager;

namespace YFrame.Model.Toolbox
{
    /// <summary>
    /// 积木类型。
    /// </summary>
    public enum BlockKind
    {
        /// <summary>按下指定键时触发脚本。</summary>
        WhenKey,

        /// <summary>点击画布时触发脚本。</summary>
        WhenClick,

        /// <summary>等待指定时间。</summary>
        Wait,

        /// <summary>循环执行内部积木。</summary>
        Loop,

        /// <summary>生成随机数并写入日志。</summary>
        Random,

        /// <summary>等待用户按下一个键并写入日志。</summary>
        KeyIn,

        /// <summary>在指定时长内按随机间隔连续模拟按键。</summary>
        RepeatKey,

        /// <summary>模拟按下一次指定按键。</summary>
        PressKey
    }

    /// <summary>
    /// 一条积木链：根脚本或循环体。
    /// </summary>
    public sealed class BlockChain : ViewModelBase
    {
        /// <summary>链中的积木列表。</summary>
        public ObservableCollection<BlockNode> Blocks { get; } = new();

        private double _x;

        /// <summary>根脚本在画布上的 X 坐标；循环体不使用。</summary>
        public double X
        {
            get => _x;
            set => SetProperty(ref _x, value);
        }

        private double _y;

        /// <summary>根脚本在画布上的 Y 坐标；循环体不使用。</summary>
        public double Y
        {
            get => _y;
            set => SetProperty(ref _y, value);
        }
    }

    /// <summary>
    /// 单个积木节点，保存类型、参数和循环体。
    /// </summary>
    public sealed class BlockNode : ViewModelBase
    {
        private BlockKind _kind;

        /// <summary>积木类型。</summary>
        public BlockKind Kind
        {
            get => _kind;
            set
            {
                if (SetProperty(ref _kind, value))
                {
                    OnPropertyChanged(nameof(IsHat));
                    OnPropertyChanged(nameof(Title));
                    OnPropertyChanged(nameof(Category));
                    OnPropertyChanged(nameof(ColorHex));
                    OnPropertyChanged(nameof(Icon));
                }
            }
        }

        private string _triggerKey = "any";

        /// <summary>WhenKey 的触发键标记。</summary>
        public string TriggerKey
        {
            get => _triggerKey;
            set => SetProperty(ref _triggerKey, value);
        }

        private int _waitValue = 1000;

        /// <summary>等待数值。</summary>
        public int WaitValue
        {
            get => _waitValue;
            set => SetProperty(ref _waitValue, value);
        }

        private bool _waitInSeconds;

        /// <summary>等待单位是否为秒。</summary>
        public bool WaitInSeconds
        {
            get => _waitInSeconds;
            set => SetProperty(ref _waitInSeconds, value);
        }

        private int _loopCount = 3;

        /// <summary>循环次数；仅次数模式使用，0 表示无限循环。</summary>
        public int LoopCount
        {
            get => _loopCount;
            set => SetProperty(ref _loopCount, value);
        }

        private bool _loopUntilDuration;

        /// <summary>是否使用“直到时长”循环模式。</summary>
        public bool LoopUntilDuration
        {
            get => _loopUntilDuration;
            set => SetProperty(ref _loopUntilDuration, value);
        }

        private double _loopDurationSeconds = 15.2;

        /// <summary>“直到时长”模式的持续秒数。</summary>
        public double LoopDurationSeconds
        {
            get => _loopDurationSeconds;
            set => SetProperty(ref _loopDurationSeconds, value);
        }

        private int _randomMin = 1;

        /// <summary>随机数最小值。</summary>
        public int RandomMin
        {
            get => _randomMin;
            set => SetProperty(ref _randomMin, value);
        }

        private int _randomMax = 100;

        /// <summary>随机数最大值。</summary>
        public int RandomMax
        {
            get => _randomMax;
            set => SetProperty(ref _randomMax, value);
        }

        private string _pressKey = "2";

        /// <summary>连按按键的目标键。</summary>
        public string PressKey
        {
            get => _pressKey;
            set => SetProperty(ref _pressKey, value);
        }

        private double _burstDuration = 3;

        /// <summary>连按持续时间（秒）。</summary>
        public double BurstDuration
        {
            get => _burstDuration;
            set => SetProperty(ref _burstDuration, value);
        }

        private double _burstMinMs = 0.8;

        /// <summary>连按最小间隔（毫秒）。</summary>
        public double BurstMinMs
        {
            get => _burstMinMs;
            set => SetProperty(ref _burstMinMs, value);
        }

        private double _burstMaxMs = 1.4;

        /// <summary>连按最大间隔（毫秒）。</summary>
        public double BurstMaxMs
        {
            get => _burstMaxMs;
            set => SetProperty(ref _burstMaxMs, value);
        }

        /// <summary>循环体；仅 Loop 使用。</summary>
        public BlockChain Children { get; } = new();

        /// <summary>是否为脚本起点帽子块。</summary>
        public bool IsHat => Kind is BlockKind.WhenKey or BlockKind.WhenClick;

        /// <summary>积木显示名称。</summary>
        public string Title => Kind switch
        {
            BlockKind.WhenKey => "开始 · 监听键盘按下",
            BlockKind.WhenClick => "开始 · 监听鼠标点击",
            BlockKind.Wait => "等待",
            BlockKind.Loop => "循环",
            BlockKind.Random => "随机数",
            BlockKind.KeyIn => "等待键盘输入",
            BlockKind.RepeatKey => "连按按键",
            BlockKind.PressKey => "按下按键",
            _ => "积木"
        };

        /// <summary>所属分类。</summary>
        public string Category => Kind switch
        {
            BlockKind.WhenKey or BlockKind.WhenClick => "事件",
            BlockKind.Wait or BlockKind.Loop => "控制",
            BlockKind.Random => "运算",
            BlockKind.KeyIn => "输入",
            BlockKind.RepeatKey => "输入",
            BlockKind.PressKey => "输入",
            _ => "其他"
        };

        /// <summary>分类颜色。</summary>
        public string ColorHex => Kind switch
        {
            BlockKind.WhenKey or BlockKind.WhenClick => "#f59e0b",
            BlockKind.Wait or BlockKind.Loop => "#fb923c",
            BlockKind.Random => "#10b981",
            BlockKind.KeyIn => "#38bdf8",
            BlockKind.RepeatKey => "#38bdf8",
            BlockKind.PressKey => "#38bdf8",
            _ => "#64748b"
        };

        /// <summary>积木图标字符。</summary>
        public string Icon => Kind switch
        {
            BlockKind.WhenKey => "🏁",
            BlockKind.WhenClick => "🏁",
            BlockKind.Wait => "⏱",
            BlockKind.Loop => "🔁",
            BlockKind.Random => "🎲",
            BlockKind.KeyIn => "⌨",
            BlockKind.RepeatKey => "⌨",
            BlockKind.PressKey => "⌨",
            _ => "▪"
        };
    }

    /// <summary>
    /// 运行日志条目。
    /// </summary>
    public sealed class BlockLogEntry
    {
        /// <summary>日志时间。</summary>
        public string Time { get; init; } = string.Empty;

        /// <summary>日志级别：sys/evt/out/inp/err。</summary>
        public string Level { get; init; } = "sys";

        /// <summary>日志文本。</summary>
        public string Message { get; init; } = string.Empty;
    }
}
