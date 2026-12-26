using System;
using System.Threading.Tasks;
using YF_Manager;
using YFrame.Service.Abstractions;
using YFrame.Service.Auth;

namespace YFrame.ViewModel;

/// <summary>
/// 登录窗口 ViewModel：负责输入校验、调用 YServer、自动登录 Token 保存和错误文案映射。
/// </summary>
public sealed class LoginViewModel : ViewModelBase
{
    private readonly IAuthApiService _authService;
    private readonly IAuthTokenStore _tokenStore;
    private readonly IResourceService _resource;
    private readonly YF_Manager_Log _logger;

    private string _username = string.Empty;
    private bool _autoLogin = true;
    private string _errorMessage = string.Empty;
    private bool _isBusy;

    /// <summary>用户名，绑定到登录输入框。</summary>
    public string Username
    {
        get => _username;
        set => SetProperty(ref _username, value);
    }

    /// <summary>是否保存自动登录 Token，绑定到复选框。</summary>
    public bool AutoLogin
    {
        get => _autoLogin;
        set => SetProperty(ref _autoLogin, value);
    }

    /// <summary>登录错误提示；为空表示没有错误。</summary>
    public string ErrorMessage
    {
        get => _errorMessage;
        private set
        {
            if (!SetProperty(ref _errorMessage, value))
            {
                return;
            }

            OnPropertyChanged(nameof(HasError));
        }
    }

    /// <summary>是否存在登录错误。</summary>
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    /// <summary>是否正在执行登录请求。</summary>
    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (!SetProperty(ref _isBusy, value))
            {
                return;
            }

            OnPropertyChanged(nameof(IsNotBusy));
        }
    }

    /// <summary>是否允许再次点击登录。</summary>
    public bool IsNotBusy => !IsBusy;

    /// <summary>登录成功后的会话；未成功时为 null。</summary>
    public AuthSession? Session { get; private set; }

    /// <summary>创建登录 ViewModel，并从本地读取上次用户名。</summary>
    /// <param name="authService">认证接口。</param>
    /// <param name="tokenStore">自动登录 Token 存储。</param>
    /// <param name="resource">本地化资源服务。</param>
    /// <param name="logger">日志服务。</param>
    public LoginViewModel(
        IAuthApiService authService,
        IAuthTokenStore tokenStore,
        IResourceService resource,
        YF_Manager_Log logger)
    {
        _authService = authService;
        _tokenStore = tokenStore;
        _resource = resource;
        _logger = logger;

        StoredAuthToken stored = _tokenStore.Load();
        Username = stored.Username?.Trim() ?? string.Empty;
    }

    /// <summary>
    /// 执行一次登录。密码由 View 的 PasswordBox 传入，ViewModel 不持久化明文密码。
    /// </summary>
    /// <param name="password">明文密码。</param>
    /// <returns>登录成功返回 true。</returns>
    public async Task<bool> LoginAsync(string password)
    {
        if (IsBusy)
        {
            return false;
        }

        string username = Username.Trim();
        if (username.Length == 0)
        {
            ErrorMessage = _resource.GetString("key_LoginUsernameRequired");
            return false;
        }

        if (string.IsNullOrEmpty(password))
        {
            ErrorMessage = _resource.GetString("key_LoginPasswordRequired");
            return false;
        }

        IsBusy = true;
        ErrorMessage = string.Empty;
        try
        {
            AuthLoginResult result = await _authService.LoginAsync(username, password);
            if (!result.Success || result.Session is null)
            {
                ErrorMessage = MapError(result.Error);
                if (!string.IsNullOrWhiteSpace(result.Detail))
                {
                    _logger.ErrorInfo("Login", $"{result.Error}: {result.Detail}");
                }

                return false;
            }

            Session = result.Session;

            // 勾选自动登录时保存 DPAPI 数据；否则清掉旧 Token，避免下次意外自动登录。
            if (AutoLogin)
            {
                _tokenStore.Save(new StoredAuthToken
                {
                    Token = result.Session.Token,
                    Username = result.Session.Username,
                    ExpiresAt = result.Session.ExpiresAt
                });
            }
            else
            {
                _tokenStore.Clear();
            }

            return true;
        }
        catch (Exception ex)
        {
            _logger.ErrorInfo("Login", ex.Message);
            ErrorMessage = _resource.GetString("key_LoginServerError");
            return false;
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>把服务端登录错误类型映射为本地化文案。</summary>
    /// <param name="error">错误类型。</param>
    /// <returns>本地化错误文案。</returns>
    private string MapError(AuthErrorKind error)
    {
        string key = error switch
        {
            AuthErrorKind.InvalidCredentials => "key_LoginInvalid",
            AuthErrorKind.InvalidServerUrl => "key_LoginServerInvalid",
            AuthErrorKind.Network => "key_LoginNetworkError",
            _ => "key_LoginServerError"
        };

        return _resource.GetString(key);
    }
}
