using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using YF_Manager;
using YFrame.Service.Auth;

namespace YFrame.View
{
    /// <summary>
    /// YFrame 启动登录窗口。
    /// 只负责收集用户名密码、调用 YServer 登录接口，并通过 DialogResult 返回是否登录成功。
    /// </summary>
    public partial class LoginWindow : Window
    {
        /// <summary>当前窗口内是否正在执行登录请求，防止回车和按钮重复提交。</summary>
        private bool _isBusy;

        /// <summary>登录成功后返回的会话；由 App 在 ShowDialog 返回后读取。</summary>
        public AuthSession? Session { get; private set; }

        /// <summary>
        /// 创建登录窗口。
        /// </summary>
        /// <param name="initialUsername">上次登录的用户名，可为空。</param>
        public LoginWindow(string? initialUsername = null)
        {
            InitializeComponent();

            UsernameBox.Text = initialUsername?.Trim() ?? string.Empty;
        }

        /// <summary>
        /// 从应用语言资源中读取字符串。
        /// </summary>
        /// <param name="key">资源键名。</param>
        /// <returns>本地化文本；找不到时返回键名本身。</returns>
        private static string R(string key)
            => Application.Current?.TryFindResource(key) as string ?? key;

        /// <summary>窗口加载完成后把焦点放到合适的输入框。</summary>
        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(UsernameBox.Text))
                UsernameBox.Focus();
            else
                PasswordBox.Focus();
        }

        /// <summary>拖动标题区域移动无边框登录窗口。</summary>
        private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Pressed)
            {
                try
                {
                    DragMove();
                }
                catch (InvalidOperationException)
                {
                    // 鼠标状态在拖拽开始前变化时忽略即可，不影响登录。
                }
            }
        }

        /// <summary>点击关闭按钮或取消按钮时关闭窗口，App 会按取消登录处理。</summary>
        private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

        /// <summary>点击取消按钮时关闭窗口。</summary>
        private void CancelButton_Click(object sender, RoutedEventArgs e) => Close();

        /// <summary>登录按钮点击。</summary>
        private async void LoginButton_Click(object sender, RoutedEventArgs e) => await LoginAsync();

        /// <summary>密码框按回车时触发登录。</summary>
        private async void PasswordBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                await LoginAsync();
            }
        }

        /// <summary>
        /// 执行一次登录：校验输入、调用 YServer、保存或清理 Token，并关闭对话框。
        /// </summary>
        private async Task LoginAsync()
        {
            if (_isBusy)
                return;

            string username = UsernameBox.Text.Trim();
            string password = PasswordBox.Password;
            if (username.Length == 0)
            {
                ShowError(R("key_LoginUsernameRequired"));
                UsernameBox.Focus();
                return;
            }

            if (password.Length == 0)
            {
                ShowError(R("key_LoginPasswordRequired"));
                PasswordBox.Focus();
                return;
            }

            SetBusy(true);
            ShowError(string.Empty);
            try
            {
                AuthLoginResult result = await AuthApiService.LoginAsync(username, password);
                if (!result.Success || result.Session is null)
                {
                    string message = result.Error switch
                    {
                        AuthErrorKind.InvalidCredentials => R("key_LoginInvalid"),
                        AuthErrorKind.InvalidServerUrl => R("key_LoginServerInvalid"),
                        AuthErrorKind.Network => R("key_LoginNetworkError"),
                        AuthErrorKind.Server => R("key_LoginServerError"),
                        _ => R("key_LoginServerError")
                    };

                    if (!string.IsNullOrWhiteSpace(result.Detail))
                    {
                        YF_Manager_Main.logger?.ErrorInfo(
                            "Login",
                            $"{result.Error}: {result.Detail}");
                    }

                    ShowError(message);
                    PasswordBox.SelectAll();
                    PasswordBox.Focus();
                    return;
                }

                Session = result.Session;

                // 勾选自动登录时用 DPAPI 保存 Token；否则清掉旧 Token，避免下次意外自动登录。
                if (AutoLoginCheckBox.IsChecked == true)
                {
                    AuthTokenStore.Save(new StoredAuthToken
                    {
                        Token = result.Session.Token,
                        Username = result.Session.Username,
                        ExpiresAt = result.Session.ExpiresAt
                    });
                }
                else
                {
                    AuthTokenStore.Clear();
                }

                DialogResult = true;
                Close();
            }
            catch (Exception ex)
            {
                YF_Manager_Main.logger?.ErrorInfo("Login", "登录异常: " + ex.Message);
                ShowError(R("key_LoginServerError"));
                PasswordBox.SelectAll();
                PasswordBox.Focus();
            }
            finally
            {
                SetBusy(false);
            }
        }

        /// <summary>
        /// 切换登录中的控件可用状态。
        /// </summary>
        /// <param name="busy">true 表示正在请求登录。</param>
        private void SetBusy(bool busy)
        {
            _isBusy = busy;
            UsernameBox.IsEnabled = !busy;
            PasswordBox.IsEnabled = !busy;
            AutoLoginCheckBox.IsEnabled = !busy;
            LoginButton.IsEnabled = !busy;
            LoginButton.Content = busy ? R("key_LoginLoggingIn") : R("key_LoginButton");
            Cursor = busy ? Cursors.Wait : null;
        }

        /// <summary>
        /// 显示或隐藏错误提示。
        /// </summary>
        /// <param name="message">错误文本；空字符串表示隐藏。</param>
        private void ShowError(string message)
        {
            ErrorText.Text = message;
            ErrorText.Visibility = string.IsNullOrWhiteSpace(message)
                ? Visibility.Collapsed
                : Visibility.Visible;
        }
    }
}
