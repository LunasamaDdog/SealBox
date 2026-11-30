using System;

namespace SealBox.Core
{
    /// <summary>
    /// 恒定时间比较（与 .NET Core / .NET 5+ 的
    /// <c>System.Security.Cryptography.CryptographicOperations.FixedTimeEquals</c> 语义一致）。
    ///
    /// 为什么不用 BCL 的版本：<b>.NET Framework 4.7.2 / 4.8 没有这个 API</b>
    /// （该类型在 .NET Core 2.1 / .NET Standard 2.1 才引入，实测在 net472 下无法编译），
    /// 本项目要求"单 exe、零依赖、Win10/11 自带运行时即可运行"，因此内置这份等价实现，
    /// 并让所有认证标签、密钥校验和的比较都只走这里，禁止 == / SequenceEqual。
    ///
    /// 实现约束（审计要点）：
    ///  1) 长度不同立即返回 false —— 标签长度是公开的固定值（32 字节），不构成信息泄露；
    ///  2) 长度相同时遍历完整长度，用按位或累加差异，没有任何提前返回分支；
    ///  3) 不使用 StringBuilder/字符串比较，不对数据做分支判断。
    /// </summary>
    public static class CryptographicOperations
    {
        public static bool FixedTimeEquals(byte[] left, byte[] right)
        {
            if (left == null || right == null) return false;
            if (left.Length != right.Length) return false;

            int diff = 0;
            for (int i = 0; i < left.Length; i++)
            {
                diff |= left[i] ^ right[i];
            }
            return diff == 0;
        }

        public static bool FixedTimeEquals(byte[] left, byte[] right, int offset, int length)
        {
            if (left == null || right == null) return false;
            if (offset < 0 || length < 0) return false;
            if (offset + length > left.Length || length > right.Length) return false;

            int diff = 0;
            for (int i = 0; i < length; i++)
            {
                diff |= left[offset + i] ^ right[i];
            }
            return diff == 0;
        }
    }
}
