using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace YF_Manager
{
    /// <summary>
    /// 密码单向哈希工具，使用 PBKDF2-HMAC-SHA256 和每用户随机盐。
    /// 数据库只保存本工具生成的哈希串，不保存明文密码；相同密码每次生成的哈希串不同。
    /// 存储格式：pbkdf2-sha256$迭代次数$盐Base64$哈希Base64。
    /// </summary>
    public static class YF_PasswordHasher
    {
        /// <summary>算法标识，写入哈希串第一段，用于后续算法升级和格式识别。</summary>
        private const string AlgorithmName = "pbkdf2-sha256";

        /// <summary>
        /// 当前默认迭代次数。
        /// 修改后旧哈希仍可按原迭代次数验证，NeedsRehash 会提示用新参数重新生成。
        /// </summary>
        private const int DefaultIterations = 600_000;

        /// <summary>随机盐字节数（128 位），每次哈希新生成。</summary>
        private const int SaltSize = 16;

        /// <summary>派生哈希字节数（256 位）。</summary>
        private const int HashSize = 32;

        /// <summary>解析哈希串时允许的最大迭代次数，避免异常数据导致登录线程长时间占用。</summary>
        private const int MaxIterations = 10_000_000;

        /// <summary>哈希串各段的分隔符；Base64 字符集中不包含 $，不会产生歧义。</summary>
        private const char Separator = '$';

        /// <summary>
        /// 对明文密码执行 PBKDF2-HMAC-SHA256，返回可直接写入数据库的哈希串。
        /// </summary>
        /// <param name="password">明文密码，不能为 null 或空字符串。</param>
        /// <returns>格式为 pbkdf2-sha256$迭代次数$盐Base64$哈希Base64 的字符串。</returns>
        /// <exception cref="ArgumentException">密码为空时抛出。</exception>
        public static string HashPassword(string password)
        {
            ArgumentException.ThrowIfNullOrEmpty(password);

            // 每次生成新的随机盐，保证相同密码得到不同哈希，避免彩虹表和批量比对。
            byte[] salt = RandomNumberGenerator.GetBytes(SaltSize);
            byte[] hash = DeriveHash(password, salt, DefaultIterations, HashSize);

            string saltText = Convert.ToBase64String(salt);
            string hashText = Convert.ToBase64String(hash);
            return $"{AlgorithmName}{Separator}{DefaultIterations}{Separator}{saltText}{Separator}{hashText}";
        }

        /// <summary>
        /// 验证明文密码是否与数据库中的哈希串匹配。
        /// </summary>
        /// <param name="password">用户输入的明文密码。</param>
        /// <param name="storedHash">数据库保存的哈希串。</param>
        /// <returns>匹配返回 true；密码为空、格式错误、算法不支持或不匹配返回 false。</returns>
        public static bool VerifyPassword(string password, string? storedHash)
        {
            if (string.IsNullOrEmpty(password) || string.IsNullOrWhiteSpace(storedHash))
                return false;

            // 解析失败按校验失败处理，避免损坏的记录导致登录接口抛出异常或泄露细节。
            if (!TryParse(storedHash, out int iterations, out byte[] salt, out byte[] expectedHash))
                return false;

            byte[] actualHash = DeriveHash(password, salt, iterations, expectedHash.Length);

            // 固定时间比较，避免通过响应时间推测哈希前缀。
            return CryptographicOperations.FixedTimeEquals(actualHash, expectedHash);
        }

        /// <summary>
        /// 判断数据库中的哈希串是否需要使用当前算法和迭代次数重新生成。
        /// 建议在 VerifyPassword 成功后调用；需要升级时重新 HashPassword 并写回数据库。
        /// </summary>
        /// <param name="storedHash">数据库保存的哈希串。</param>
        /// <returns>格式无效、算法不同或迭代次数低于当前值时返回 true。</returns>
        public static bool NeedsRehash(string? storedHash)
        {
            if (!TryParse(storedHash, out int iterations, out _, out _))
                return true;

            // 迭代次数低于当前值说明安全参数已落后；更高次数可以保留，避免无意义地降级。
            return iterations < DefaultIterations;
        }

        /// <summary>
        /// 使用 UTF-8 明文密码执行 PBKDF2-HMAC-SHA256 派生。
        /// 显式指定 UTF-8，保证跨语言实现或后续迁移时编码一致。
        /// </summary>
        /// <param name="password">明文密码。</param>
        /// <param name="salt">随机盐。</param>
        /// <param name="iterations">迭代次数。</param>
        /// <param name="length">派生哈希字节数。</param>
        /// <returns>指定长度的派生哈希。</returns>
        private static byte[] DeriveHash(
            string password,
            byte[] salt,
            int iterations,
            int length)
        {
            byte[] passwordBytes = Encoding.UTF8.GetBytes(password);
            return Rfc2898DeriveBytes.Pbkdf2(
                passwordBytes,
                salt,
                iterations,
                HashAlgorithmName.SHA256,
                length);
        }

        /// <summary>
        /// 解析并校验哈希串格式。
        /// 只接受当前算法标识、合法迭代次数以及固定长度的盐和哈希。
        /// </summary>
        /// <param name="storedHash">待解析的哈希串。</param>
        /// <param name="iterations">解析出的迭代次数。</param>
        /// <param name="salt">解析出的随机盐。</param>
        /// <param name="hash">解析出的派生哈希。</param>
        /// <returns>格式合法返回 true，否则返回 false。</returns>
        private static bool TryParse(
            string? storedHash,
            out int iterations,
            out byte[] salt,
            out byte[] hash)
        {
            iterations = 0;
            salt = Array.Empty<byte>();
            hash = Array.Empty<byte>();

            if (string.IsNullOrWhiteSpace(storedHash))
                return false;

            // 固定四段：算法标识、迭代次数、盐、哈希；格式不符直接拒绝。
            string[] parts = storedHash.Split(Separator);
            if (parts.Length != 4)
                return false;

            if (!string.Equals(parts[0], AlgorithmName, StringComparison.Ordinal))
                return false;

            // 使用固定区域性解析数字，避免受系统区域设置影响。
            if (!int.TryParse(
                    parts[1],
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out iterations)
                || iterations <= 0
                || iterations > MaxIterations)
            {
                return false;
            }

            try
            {
                salt = Convert.FromBase64String(parts[2]);
                hash = Convert.FromBase64String(parts[3]);
            }
            catch (FormatException)
            {
                return false;
            }

            // 当前格式固定盐和哈希长度；长度不符说明数据损坏或不是本算法产物。
            return salt.Length == SaltSize && hash.Length == HashSize;
        }
    }
}
