using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using YFrame.Service.Auth;
using YFrame.ViewModel;

namespace YFrame.View
{
    /// <summary>
    /// YFrame 登录窗口。
    /// View 只负责密码框、窗口关闭和焦点等界面行为；登录业务逻辑在 LoginViewModel。
    /// </summary>
    public partial class LoginWindow : Window
    {
        private readonly LoginViewModel _viewModel;

        /// <summary>登录成功后返回的会话；由窗口服务在 ShowDialog 返回后读取。</summary>
        public AuthSession? Session => _viewModel.Session;

        /// <summary>创建登录窗口。</summary>
        /// <param name="viewModel">登录 ViewModel。</param>
        public LoginWindow(LoginViewModel viewModel)
        {
            _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
            InitializeComponent();
            DataContext = _viewModel;
        }

        /// <summary>窗口加载完成后把焦点放到合适的输入框。</summary>
        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(_viewModel.Username))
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

        /// <summary>点击关闭按钮时关闭窗口，按取消登录处理。</summary>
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

        /// <summary>调用 ViewModel 执行登录，成功后关闭对话框。</summary>
        private async Task LoginAsync()
        {
            if (await _viewModel.LoginAsync(PasswordBox.Password))
            {
                DialogResult = true;
                Close();
                return;
            }

            if (string.IsNullOrWhiteSpace(_viewModel.Username))
                UsernameBox.Focus();
            else
            {
                PasswordBox.SelectAll();
                PasswordBox.Focus();
            }
        }
    }
}
