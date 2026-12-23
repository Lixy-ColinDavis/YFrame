using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace YFrame.Service.Auth
{
    /// <summary>
    /// 自动登录 Token 的本地持久化存储。
    /// 使用 Windows DPAPI CurrentUser 加密保存，文件位置为
    /// %LocalAppData%\YFrame\auth.dat；换 Windows 用户或换机器后无法解密。
    /// </summary>
    public static class AuthTokenStore
    {
        /// <summary>固定的附加熵；修改后旧密文将无法解密。</summary>
        private static readonly byte[] Entropy =
            SHA256.HashData(Encoding.UTF8.GetBytes("YFrame.Auth.v1"));

        /// <summary>DPAPI 加密文件路径。</summary>
        public static string FilePath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "YFrame",
            "auth.dat");

        /// <summary>
        /// 读取已保存的自动登录数据；文件不存在或解密失败时返回空对象。
        /// </summary>
        /// <returns>自动登录数据；失败时各字段为空</returns>
        public static StoredAuthToken Load()
        {
            try
            {
                if (!File.Exists(FilePath))
                    return new StoredAuthToken();

                byte[] encrypted = File.ReadAllBytes(FilePath);
                byte[] plain = ProtectedData.Unprotect(
                    encrypted,
                    Entropy,
                    DataProtectionScope.CurrentUser);
                string json = Encoding.UTF8.GetString(plain);
                return JsonSerializer.Deserialize<StoredAuthToken>(json)
                       ?? new StoredAuthToken();
            }
            catch (Exception ex)
            {
                // 文件来自其他用户/机器、损坏或权限不足时按未登录处理，不能阻止启动。
                System.Diagnostics.Debug.WriteLine(
                    $"[AuthTokenStore] 读取自动登录数据失败: {ex.Message}");
                return new StoredAuthToken();
            }
        }

        /// <summary>
        /// 保存自动登录数据。先写临时文件再替换，避免写入中断损坏原文件。
        /// </summary>
        /// <param name="payload">要保存的完整自动登录数据。</param>
        /// <returns>保存成功返回 true；路径或权限异常返回 false，调用方可继续本次登录。</returns>
        public static bool Save(StoredAuthToken payload)
        {
            ArgumentNullException.ThrowIfNull(payload);

            try
            {
                string? dir = Path.GetDirectoryName(FilePath);
                if (!string.IsNullOrEmpty(dir))
                    Directory.CreateDirectory(dir);

                string json = JsonSerializer.Serialize(payload);
                byte[] plain = Encoding.UTF8.GetBytes(json);
                byte[] encrypted = ProtectedData.Protect(
                    plain,
                    Entropy,
                    DataProtectionScope.CurrentUser);

                string tempPath = FilePath + ".tmp";
                File.WriteAllBytes(tempPath, encrypted);
                File.Move(tempPath, FilePath, true);
                return true;
            }
            catch (Exception ex)
            {
                // 自动登录保存失败不能影响本次已经成功的登录，只输出调试信息。
                System.Diagnostics.Debug.WriteLine(
                    $"[AuthTokenStore] 保存自动登录数据失败: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// 清空自动登录数据。通过覆盖空对象实现，不删除用户目录中的文件。
        /// </summary>
        public static void Clear()
        {
            Save(new StoredAuthToken());
        }
    }
}
