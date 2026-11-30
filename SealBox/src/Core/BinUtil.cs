using System;
using System.IO;
using System.Security.Cryptography;

namespace SealBox.Core
{
    /// <summary>二进制读写与流包装小工具（v2 / v3 共用）。</summary>
    internal static class BinUtil
    {
        public static void ReadExact(Stream stream, byte[] buffer, int offset, int count)
        {
            int read = 0;
            while (read < count)
            {
                int n = stream.Read(buffer, offset + read, count - read);
                if (n <= 0) throw new SealBoxException("数据不完整，文件可能已被截断。");
                read += n;
            }
        }

        public static void SkipExact(Stream stream, long count, System.Threading.CancellationToken token)
        {
            byte[] buffer = new byte[64 * 1024];
            long remaining = count;
            while (remaining > 0)
            {
                token.ThrowIfCancellationRequested();
                int want = (int)Math.Min(buffer.Length, remaining);
                int read = stream.Read(buffer, 0, want);
                if (read <= 0) throw new SealBoxException("数据不完整，文件可能已被截断。");
                remaining -= read;
            }
        }

        public static void PutUInt32(byte[] buffer, int offset, uint value)
        {
            buffer[offset] = (byte)(value & 0xFF);
            buffer[offset + 1] = (byte)((value >> 8) & 0xFF);
            buffer[offset + 2] = (byte)((value >> 16) & 0xFF);
            buffer[offset + 3] = (byte)((value >> 24) & 0xFF);
        }

        public static void PutInt64(byte[] buffer, int offset, long value)
        {
            for (int i = 0; i < 8; i++) buffer[offset + i] = (byte)((value >> (8 * i)) & 0xFF);
        }

        public static uint GetUInt32(byte[] buffer, int offset)
        {
            return (uint)(buffer[offset] | (buffer[offset + 1] << 8) | (buffer[offset + 2] << 16) | (buffer[offset + 3] << 24));
        }

        public static long GetInt64(byte[] buffer, int offset)
        {
            long value = 0;
            for (int i = 7; i >= 0; i--) value = (value << 8) | buffer[offset + i];
            return value;
        }

        public static void TryDelete(string path)
        {
            try
            {
                if (path != null && File.Exists(path))
                {
                    File.SetAttributes(path, FileAttributes.Normal);
                    File.Delete(path);
                }
            }
            catch { }
        }

        /// <summary>
        /// 删除前先用随机数据覆写整份文件内容，尽量不让明文留在空闲簇里。
        ///
        /// 适用范围：解密失败时清理已写出的半截明文、清理中断留下的临时文件、
        /// 以及用户明确要求「删除原文件」的场景。
        ///
        /// 必须说清的边界：这不是物理擦除。SSD 磨损均衡、NTFS 日志/事务记录、
        /// 卷影副本（VSS）、云同步盘的历史版本都可能保留旧内容；
        /// 真正需要不可恢复时，请对这些介质使用全盘加密或整盘擦除工具。
        /// 覆写只是把「随便一个恢复工具就能捞回来」降到「需要专业手段」。
        /// </summary>
        public static void SecureDelete(string path, System.Threading.CancellationToken? token)
        {
            if (path == null) return;
            try
            {
                if (!File.Exists(path)) return;
                File.SetAttributes(path, FileAttributes.Normal);

                long length;
                try { length = new FileInfo(path).Length; }
                catch { length = 0; }

                if (length > 0)
                {
                    byte[] buffer = new byte[64 * 1024];
                    using (RandomNumberGenerator rng = RandomNumberGenerator.Create())
                    using (var stream = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.None,
                                                       64 * 1024, FileOptions.WriteThrough))
                    {
                        long remaining = length;
                        while (remaining > 0)
                        {
                            if (token.HasValue && token.Value.IsCancellationRequested) break;
                            int want = (int)Math.Min(buffer.Length, remaining);
                            rng.GetBytes(buffer);
                            stream.Write(buffer, 0, want);
                            remaining -= want;
                        }
                        try { stream.Flush(true); } catch { }
                    }
                }

                File.Delete(path);
            }
            catch
            {
                TryDelete(path);
            }
        }

        public static void SecureDelete(string path)
        {
            SecureDelete(path, null);
        }

        /// <summary>长路径兼容：超过 240 字符时加上 \\?\ 前缀。</summary>
        public static string LongPath(string path)
        {
            if (string.IsNullOrEmpty(path)) return path;
            if (path.StartsWith(@"\\?\", StringComparison.Ordinal)) return path;
            if (path.Length < 240) return path;
            string full;
            try { full = Path.GetFullPath(path); }
            catch { return path; }
            if (full.StartsWith(@"\\", StringComparison.Ordinal)) return @"\\?\" + full.Substring(1);
            return @"\\?\" + full;
        }

        /// <summary>把明文缓冲填到 16 字节整数倍（末尾补随机字节，读取方按长度丢弃）。</summary>
        public static int PadToBlock(byte[] buffer, int count)
        {
            if (count % 16 == 0) return count;
            int padded = ((count + 15) / 16) * 16;
            for (int i = count; i < padded; i++) buffer[i] = (byte)(i - count);
            return padded;
        }
    }

    /// <summary>只读取内部流指定长度的一段（不接管内部流生命周期）。</summary>
    internal sealed class RangeReadStream : Stream
    {
        private readonly Stream _inner;
        private readonly long _length;
        private long _position;

        public RangeReadStream(Stream inner, long length)
        {
            _inner = inner;
            _length = length;
            _position = 0;
        }

        public override bool CanRead { get { return true; } }
        public override bool CanSeek { get { return false; } }
        public override bool CanWrite { get { return false; } }
        public override long Length { get { return _length; } }
        public override long Position
        {
            get { return _position; }
            set { throw new NotSupportedException(); }
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            long remaining = _length - _position;
            if (remaining <= 0) return 0;
            if (count > remaining) count = (int)remaining;
            int read = _inner.Read(buffer, offset, count);
            if (read > 0) _position += read;
            return read;
        }

        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) { throw new NotSupportedException(); }
        public override void SetLength(long value) { throw new NotSupportedException(); }
        public override void Write(byte[] buffer, int offset, int count) { throw new NotSupportedException(); }
    }
}
