namespace YF_Manager
{
    /// <summary>
    /// 轻量级消息中介（Mediator 模式）
    /// 使用示例：
    ///   // 订阅
    ///   YF_Messenger.Instance.Register<LogAppendMessage>(msg => Console.WriteLine(msg.Text));
    ///   // 发送
    ///   YF_Messenger.Instance.Send(new LogAppendMessage("Hello"));
    ///   // 取消订阅
    ///   YF_Messenger.Instance.Unregister<LogAppendMessage>(handler);
    /// </summary>
    public class YF_Messenger
    {
        #region DI 单例
        /// <summary>由组合根创建的 DI 单例；旧插件仍通过 Instance 访问同一实例。</summary>
        private static YF_Messenger? _instance;

        /// <summary>获取组合根创建的消息中介实例。</summary>
        /// <exception cref="InvalidOperationException">组合根尚未初始化</exception>
        public static YF_Messenger Instance =>
            _instance ?? throw new InvalidOperationException(
                "YF_Messenger 尚未由组合根初始化，请在 App.ConfigureServices 中调用 SetInstance。");

        /// <summary>
        /// 由组合根设置全局兼容实例；必须与 DI 容器中的单例为同一对象。
        /// </summary>
        /// <param name="instance">消息中介实例</param>
        public static void SetInstance(YF_Messenger instance)
        {
            _instance = instance ?? throw new ArgumentNullException(nameof(instance));
        }
        #endregion

        #region 订阅表
        /// <summary>
        /// 消息类型 → 订阅者列表的映射
        /// Key: 消息类型 (如 typeof(LogAppendMessage))
        /// Value: 该类型的处理委托列表
        /// </summary>
        private readonly Dictionary<Type, List<Delegate>> _subscribers = new();

        /// <summary>
        /// 线程锁，保护 _subscribers 的并发访问
        /// </summary>
        private readonly object _lock = new();
        #endregion

        public YF_Messenger() { }

        /// <summary>
        /// 订阅指定类型的消息
        /// </summary>
        /// <typeparam name="TMessage">消息类型（建议使用 record 类型）</typeparam>
        /// <param name="handler">消息处理委托</param>
        [Log(Level = LogLevel.Debug, Message = "注册消息订阅")]
        public virtual void Register<TMessage>(Action<TMessage> handler)
        {
            var messageType = typeof(TMessage);
            lock (_lock)
            {
                // 键不存在则新建列表
                if (!_subscribers.TryGetValue(messageType, out var handlers))
                {
                    handlers = new List<Delegate>();
                    _subscribers[messageType] = handlers;
                }
                // 去重，避免同一 handler 重复订阅
                if (handlers.Contains(handler))
                    return;
                handlers.Add(handler);
            }
        }

        /// <summary>
        /// 取消订阅指定类型的消息
        /// </summary>
        /// <typeparam name="TMessage">消息类型</typeparam>
        /// <param name="handler">之前注册的处理委托</param>
        [Log(Level = LogLevel.Debug, Message = "取消消息订阅")]
        public virtual void Unregister<TMessage>(Action<TMessage> handler)
        {
            var messageType = typeof(TMessage);
            lock (_lock)
            {
                if (_subscribers.TryGetValue(messageType, out var handlers))
                {
                    handlers.Remove(handler);
                    if (handlers.Count == 0)
                        _subscribers.Remove(messageType);
                }
            }
        }

        /// <summary>
        /// 发送消息：通知所有订阅了 TMessage 类型的处理器
        /// </summary>
        /// <typeparam name="TMessage">消息类型</typeparam>
        /// <param name="message">消息实例</param>
        [Log(Level = LogLevel.Debug, Message = "发送消息")]
        public virtual void Send<TMessage>(TMessage message)
        {
            List<Delegate>? handlersCopy;
            lock (_lock)
            {
                if (!_subscribers.TryGetValue(typeof(TMessage), out var handlers))
                    return;
                // 复制一份，避免遍历期间被修改
                handlersCopy = new List<Delegate>(handlers);
            }

            foreach (var handler in handlersCopy)
            {
                try
                {
                    ((Action<TMessage>)handler)(message);
                }
                catch (Exception ex)
                {
                    // 单个订阅者异常不影响其他订阅者
                    YF_Manager_Main.logger?.ErrorInfo(
                        $"YF_Messenger.Send<{typeof(TMessage).Name}>", ex.Message);
                }
            }
        }
    }
}
