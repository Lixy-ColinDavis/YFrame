using System;
using Xunit;
using YF_Manager;

namespace YFrame.Tests.YF_Manager.Common.Tools
{
    /// <summary>
    /// YF_PasswordHasher 单元测试：覆盖哈希格式、随机盐、校验结果和重新哈希判断。
    /// </summary>
    public class YF_PasswordHasherTests
    {
        /// <summary>测试用明文密码，包含中文和符号以覆盖 UTF-8 场景。</summary>
        private const string SamplePassword = "P@ssw0rd-测试-2026";

        /// <summary>测试用固定盐和哈希 Base64，用于构造低迭代次数的旧格式哈希。</summary>
        private static readonly string SampleSalt = Convert.ToBase64String(new byte[16]);

        /// <summary>测试用固定哈希 Base64，长度与当前算法输出一致。</summary>
        private static readonly string SampleHash = Convert.ToBase64String(new byte[32]);

        /// <summary>
        /// 生成的哈希串应为四段格式，算法标识、迭代次数以及盐和哈希长度都符合预期。
        /// </summary>
        [Fact]
        public void HashPassword_Format_IsPbkdf2WithSaltAndIterations()
        {
            string hash = YF_PasswordHasher.HashPassword(SamplePassword);
            string[] parts = hash.Split('$');

            Assert.Equal(4, parts.Length);
            Assert.Equal("pbkdf2-sha256", parts[0]);
            Assert.Equal("600000", parts[1]);
            Assert.Equal(16, Convert.FromBase64String(parts[2]).Length);
            Assert.Equal(32, Convert.FromBase64String(parts[3]).Length);
        }

        /// <summary>
        /// 同一密码两次哈希应使用不同随机盐，因此哈希串不同，但两次都能验证通过。
        /// </summary>
        [Fact]
        public void HashPassword_SamePasswordTwice_ProducesDifferentSalts()
        {
            string first = YF_PasswordHasher.HashPassword(SamplePassword);
            string second = YF_PasswordHasher.HashPassword(SamplePassword);

            Assert.NotEqual(first, second);
            Assert.True(YF_PasswordHasher.VerifyPassword(SamplePassword, first));
            Assert.True(YF_PasswordHasher.VerifyPassword(SamplePassword, second));
        }

        /// <summary>
        /// 正确密码应通过验证，错误密码应返回 false。
        /// </summary>
        [Fact]
        public void VerifyPassword_CorrectAndWrongPassword()
        {
            string hash = YF_PasswordHasher.HashPassword(SamplePassword);

            Assert.True(YF_PasswordHasher.VerifyPassword(SamplePassword, hash));
            Assert.False(YF_PasswordHasher.VerifyPassword(SamplePassword + "x", hash));
        }

        /// <summary>
        /// 空值、空串、段数错误、算法错误或 Base64 损坏的哈希串都应返回 false，而不是抛异常。
        /// </summary>
        [Fact]
        public void VerifyPassword_InvalidStoredHash_ReturnsFalse()
        {
            Assert.False(YF_PasswordHasher.VerifyPassword(SamplePassword, null));
            Assert.False(YF_PasswordHasher.VerifyPassword(SamplePassword, string.Empty));
            Assert.False(YF_PasswordHasher.VerifyPassword(SamplePassword, "not-a-hash"));
            Assert.False(YF_PasswordHasher.VerifyPassword(SamplePassword, "md5$1$AAAA$BBBB"));
            Assert.False(YF_PasswordHasher.VerifyPassword(
                SamplePassword,
                "pbkdf2-sha256$1$not-base64$not-base64"));
        }

        /// <summary>
        /// 空密码直接返回 false；哈希生成方法则对空密码抛出参数异常。
        /// </summary>
        [Fact]
        public void EmptyPassword_IsRejected()
        {
            string hash = YF_PasswordHasher.HashPassword(SamplePassword);

            Assert.False(YF_PasswordHasher.VerifyPassword(string.Empty, hash));
            Assert.Throws<ArgumentException>(() => YF_PasswordHasher.HashPassword(string.Empty));
            Assert.Throws<ArgumentNullException>(() => YF_PasswordHasher.HashPassword(null!));
        }

        /// <summary>
        /// 使用当前参数生成的哈希不需要重新哈希。
        /// </summary>
        [Fact]
        public void NeedsRehash_FreshHash_ReturnsFalse()
        {
            string hash = YF_PasswordHasher.HashPassword(SamplePassword);
            Assert.False(YF_PasswordHasher.NeedsRehash(hash));
        }

        /// <summary>
        /// 迭代次数低于当前值、算法标识不同、格式无效或为 null 时应返回需要重新哈希。
        /// </summary>
        [Fact]
        public void NeedsRehash_OutdatedOrInvalidHash_ReturnsTrue()
        {
            Assert.True(YF_PasswordHasher.NeedsRehash(
                $"pbkdf2-sha256$1${SampleSalt}${SampleHash}"));
            Assert.True(YF_PasswordHasher.NeedsRehash($"argon2id$600000${SampleSalt}${SampleHash}"));
            Assert.True(YF_PasswordHasher.NeedsRehash("not-a-hash"));
            Assert.True(YF_PasswordHasher.NeedsRehash(null));
        }

        /// <summary>
        /// 迭代次数高于当前值时应继续接受，不因版本差异触发不必要的降级重哈希。
        /// </summary>
        [Fact]
        public void NeedsRehash_HigherIterations_ReturnsFalse()
        {
            Assert.False(YF_PasswordHasher.NeedsRehash(
                $"pbkdf2-sha256$600001${SampleSalt}${SampleHash}"));
        }
    }
}
