using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using YF_Manager;

namespace YFrame.Service.Auth
{
    /// <summary>
    /// 访问 YServer 登录接口的 HTTP 客户端。
    /// 登录接口与硬件上报共用 Config.HardwareServerUrl，客户端不保存用户名密码。
    /// </summary>
    public static class AuthApiService
    {
        /// <summary>登录接口路径。</summary>
        private const string LoginPath = "api/v1/auth/login";

        /// <summary>当前会话查询路径。</summary>
        private const string MePath = "api/v1/auth/me";

        /// <summary>退出登录路径。</summary>
        private const string LogoutPath = "api/v1/auth/logout";

        /// <summary>进程内复用的登录 HTTP 客户端。</summary>
        private static readonly HttpClient Http = new()
        {
            Timeout = TimeSpan.FromSeconds(20)
        };

        /// <summary>YServer 返回 camelCase JSON，使用 Web 默认规则反序列化。</summary>
        private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

        /// <summary>
        /// 使用用户名密码登录，成功后返回包含 Token 和过期时间的会话。
        /// 网络异常和业务失败都会转换为 <see cref="AuthLoginResult"/>，不会把密码写入日志。
        /// </summary>
        /// <param name="username">用户名。</param>
        /// <param name="password">明文密码。</param>
        /// <param name="cancellationToken">取消令牌。</param>
        /// <returns>登录结果。</returns>
        public static async Task<AuthLoginResult> LoginAsync(
            string username,
            string password,
            CancellationToken cancellationToken = default)
        {
            if (!TryGetBaseUri(out Uri baseUri))
            {
                return AuthLoginResult.Fail(
                    AuthErrorKind.InvalidServerUrl,
                    "HardwareServerUrl 未配置或不是有效的 http/https 地址。");
            }

            try
            {
                using HttpResponseMessage response = await Http
                    .PostAsJsonAsync(
                        BuildEndpointUri(baseUri, LoginPath),
                        new { username, password },
                        cancellationToken)
                    .ConfigureAwait(false);

                if (response.StatusCode == HttpStatusCode.Unauthorized)
                {
                    return AuthLoginResult.Fail(AuthErrorKind.InvalidCredentials);
                }

                if (!response.IsSuccessStatusCode)
                {
                    string body = await response.Content
                        .ReadAsStringAsync(cancellationToken)
                        .ConfigureAwait(false);
                    return AuthLoginResult.Fail(
                        AuthErrorKind.Server,
                        $"HTTP {(int)response.StatusCode}: {Truncate(body)}");
                }

                AuthLoginResponseDto? payload = await response.Content
                    .ReadFromJsonAsync<AuthLoginResponseDto>(JsonOptions, cancellationToken)
                    .ConfigureAwait(false);
                if (payload is null
                    || string.IsNullOrWhiteSpace(payload.Token)
                    || string.IsNullOrWhiteSpace(payload.Username))
                {
                    return AuthLoginResult.Fail(AuthErrorKind.Server, "登录响应缺少 Token 或用户名。");
                }

                var session = new AuthSession
                {
                    UserId = payload.UserId,
                    Username = payload.Username,
                    Role = payload.Role,
                    Token = payload.Token,
                    ExpiresAt = payload.ExpiresAt
                };

                return AuthLoginResult.Ok(session);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (HttpRequestException ex)
            {
                LogError("登录请求网络异常", ex);
                return AuthLoginResult.Fail(AuthErrorKind.Network, ex.Message);
            }
            catch (TaskCanceledException ex)
            {
                LogError("登录请求超时", ex);
                return AuthLoginResult.Fail(AuthErrorKind.Network, ex.Message);
            }
            catch (Exception ex)
            {
                LogError("登录请求异常", ex);
                return AuthLoginResult.Fail(AuthErrorKind.Unknown, ex.Message);
            }
        }

        /// <summary>
        /// 校验已保存的 Token 是否仍然有效。
        /// 返回 null 表示服务端明确返回 401（无效、过期或已删除）；网络异常会抛出，由调用方决定是否保留本地 Token。
        /// </summary>
        /// <param name="token">本地保存的原始 Token。</param>
        /// <param name="cancellationToken">取消令牌。</param>
        /// <returns>Token 有效时返回会话信息，401 时返回 null。</returns>
        public static async Task<AuthSession?> ValidateTokenAsync(
            string token,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(token))
            {
                return null;
            }

            if (!TryGetBaseUri(out Uri baseUri))
            {
                throw new InvalidOperationException("HardwareServerUrl 未配置或不是有效的 http/https 地址。");
            }

            using var request = new HttpRequestMessage(
                HttpMethod.Get,
                BuildEndpointUri(baseUri, MePath));
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

            using HttpResponseMessage response = await Http
                .SendAsync(request, cancellationToken)
                .ConfigureAwait(false);

            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                return null;
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new InvalidOperationException(
                    $"校验登录状态失败：HTTP {(int)response.StatusCode}");
            }

            AuthMeResponseDto? payload = await response.Content
                .ReadFromJsonAsync<AuthMeResponseDto>(JsonOptions, cancellationToken)
                .ConfigureAwait(false);
            if (payload is null || string.IsNullOrWhiteSpace(payload.Username))
            {
                throw new InvalidOperationException("会话校验响应格式不正确。");
            }

            return new AuthSession
            {
                UserId = payload.UserId,
                Username = payload.Username,
                Role = payload.Role,
                Token = token,
                ExpiresAt = payload.ExpiresAt
            };
        }

        /// <summary>
        /// 通知服务端删除当前 Token；失败只记录调试信息，本地登出流程不会被阻断。
        /// </summary>
        /// <param name="token">本地保存的原始 Token。</param>
        /// <param name="cancellationToken">取消令牌。</param>
        public static async Task LogoutAsync(
            string token,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(token) || !TryGetBaseUri(out Uri baseUri))
            {
                return;
            }

            try
            {
                using var request = new HttpRequestMessage(
                    HttpMethod.Post,
                    BuildEndpointUri(baseUri, LogoutPath));
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                using HttpResponseMessage response = await Http
                    .SendAsync(request, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // 服务端登出失败不影响本地清理 Token，只保留调试信息。
                System.Diagnostics.Debug.WriteLine($"[AuthApiService] 登出请求失败: {ex.Message}");
            }
        }

        /// <summary>
        /// 读取并校验配置的 YServer 基础地址。
        /// </summary>
        /// <param name="baseUri">解析成功时输出基础地址。</param>
        /// <returns>配置有效返回 true。</returns>
        private static bool TryGetBaseUri(out Uri baseUri)
        {
            string configured = (Config.HardwareServerUrl ?? string.Empty).Trim();
            if (!Uri.TryCreate(configured, UriKind.Absolute, out Uri? parsed)
                || (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps))
            {
                baseUri = null!;
                return false;
            }

            baseUri = parsed;
            return true;
        }

        /// <summary>
        /// 在基础地址后拼接接口路径，保留配置中可能存在的反向代理路径前缀。
        /// </summary>
        /// <param name="baseUri">YServer 基础地址。</param>
        /// <param name="relativePath">接口相对路径。</param>
        /// <returns>完整请求地址。</returns>
        private static Uri BuildEndpointUri(Uri baseUri, string relativePath)
        {
            return new Uri($"{baseUri.AbsoluteUri.TrimEnd('/')}/{relativePath}");
        }

        /// <summary>
        /// 截断服务端响应正文，避免日志过长；只用于错误说明，不参与业务逻辑。
        /// </summary>
        /// <param name="text">响应正文。</param>
        /// <returns>最多 300 个字符的文本。</returns>
        private static string Truncate(string text)
        {
            return text.Length > 300 ? text[..300] : text;
        }

        /// <summary>
        /// 记录登录相关异常；日志不包含密码和 Token。
        /// </summary>
        /// <param name="message">日志说明。</param>
        /// <param name="ex">异常对象。</param>
        private static void LogError(string message, Exception ex)
        {
            YF_Manager_Main.logger?.ErrorInfo("Auth", $"{message}: {ex.Message}");
        }

        /// <summary>登录接口响应。</summary>
        private sealed record AuthLoginResponseDto(
            string Token,
            DateTimeOffset ExpiresAt,
            int UserId,
            string Username,
            string? Role);

        /// <summary>当前会话接口响应。</summary>
        private sealed record AuthMeResponseDto(
            int UserId,
            string Username,
            string? Role,
            DateTimeOffset ExpiresAt);
    }
}
