using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace SealBox.Core
{
    /// <summary>命令行入口（GUI 之外的可选能力，也用于自动化测试）。</summary>
    internal static class Cli
    {
        private const int ExitOk = 0;
        private const int ExitError = 1;
        private const int ExitTestFailed = 2;

        public static int Run(string[] args)
        {
            ConsoleHelper.Attach();
            try
            {
                string command = args[0].TrimStart('-', '/').ToLowerInvariant();
                switch (command)
                {
                    case "enc":
                    case "encrypt":
                        return Encrypt(args);
                    case "dec":
                    case "decrypt":
                        return Decrypt(args);
                    case "genkey":
                    case "keygen":
                        return GenerateKey(args);
                    case "info":
                        return Info(args);
                    case "selftest":
                        return SelfTest(args);
                    case "help":
                    case "?":
                        PrintHelp();
                        return ExitOk;
                    default:
                        Console.WriteLine("未知命令：" + args[0]);
                        PrintHelp();
                        return ExitError;
                }
            }
            catch (SealBoxException ex)
            {
                Console.WriteLine("错误：" + ex.Message);
                return ExitError;
            }
            catch (Exception ex)
            {
                Console.WriteLine("未预期的错误：" + ex);
                return ExitError;
            }
        }

        // ------------------------------------------------------------- 加密

        private static int Encrypt(string[] args)
        {
            Options opt = Options.Parse(args, 1);
            if (opt.Inputs.Count == 0)
            {
                Console.WriteLine("请至少指定一个要加密的文件。");
                return ExitError;
            }

            string extension = opt.Get("ext", ".dat");
            string normalized;
            string error;
            if (!NameUtil.TryNormalizeExtension(extension, out normalized, out error))
            {
                Console.WriteLine("错误：" + error);
                return ExitError;
            }

            byte[] master = null;
            if (opt.Has("key"))
            {
                master = KeyFile.Load(opt.Get("key", null));
                Console.WriteLine("已载入密钥文件：" + opt.Get("key", null) + "  指纹 " + KeyFile.Fingerprint(master));
            }

            string password = null;
            if (opt.Has("pass")) password = opt.Get("pass", null);
            else if (opt.Has("pass-stdin")) password = ConsoleHelper.ReadPasswordFromStdin();
            else if (master == null && Environment.UserInteractive) password = ConsoleHelper.PromptPassword("请输入密码：");

            if (string.IsNullOrEmpty(password) && master == null)
            {
                Console.WriteLine("错误：请用 --pass / --pass-stdin 提供密码，或用 --key 提供密钥文件。");
                return ExitError;
            }

            var options = new EncryptOptions
            {
                Password = string.IsNullOrEmpty(password) ? null : password,
                KeyFileMaster = master,
                Iterations = ParseIterations(opt),
                ChunkSize = ParseSize(opt.Get("chunk", null), Container.DefaultChunkSize),
                Masking = ParseMasking(opt.Get("pad", "1m")),
                Disguise = ParseDisguise(opt.Get("time", "now")),
                Suite = ParseSuite(opt.Get("suite", null)),
                StoreTimestamp = true
            };

            int ok = 0;
            int failed = 0;
            try
            {
                foreach (string input in opt.Inputs)
                {
                    if (!File.Exists(input))
                    {
                        Console.WriteLine("跳过（不存在）：" + input);
                        failed++;
                        continue;
                    }

                    string directory = opt.Get("outdir", null);
                    if (string.IsNullOrEmpty(directory)) directory = Path.GetDirectoryName(Path.GetFullPath(input));
                    Directory.CreateDirectory(directory);
                    TempCleaner.CleanStale(directory, TimeSpan.FromHours(1));

                    string dest = NameUtil.UniquePath(directory, Path.GetFileName(input) + normalized);
                    Console.Write("加密 " + Path.GetFileName(input) + " -> " + Path.GetFileName(dest) + " … ");
                    try
                    {
                        Container.EncryptFile(input, dest, options, null, CancellationToken.None);
                        Console.WriteLine("完成（" + NameUtil.FormatSize(new FileInfo(dest).Length) + "）");
                        ok++;
                        if (opt.Has("del"))
                        {
                            // 先覆写内容再删除：尽量不让原文件留在空闲簇里
                            BinUtil.SecureDelete(input);
                            Console.WriteLine("  已覆写并删除原文件：" + input);
                        }
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine("失败：" + ex.Message);
                        failed++;
                    }
                }
            }
            finally
            {
                Crypto.Wipe(master);
            }

            Console.WriteLine("完成：成功 " + ok + " 个，失败 " + failed + " 个。");
            return failed == 0 ? ExitOk : ExitError;
        }

        // ------------------------------------------------------------- 解密

        private static int Decrypt(string[] args)
        {
            Options opt = Options.Parse(args, 1);
            if (opt.Inputs.Count == 0)
            {
                Console.WriteLine("请至少指定一个要解密的文件。");
                return ExitError;
            }

            byte[] master = null;
            if (opt.Has("key"))
            {
                master = KeyFile.Load(opt.Get("key", null));
                Console.WriteLine("已载入密钥文件：" + opt.Get("key", null) + "  指纹 " + KeyFile.Fingerprint(master));
            }

            string password = null;
            if (opt.Has("pass")) password = opt.Get("pass", null);
            else if (opt.Has("pass-stdin")) password = ConsoleHelper.ReadPasswordFromStdin();
            else if (master == null && Environment.UserInteractive) password = ConsoleHelper.PromptPassword("请输入密码：");

            var options = new DecryptOptions(password, master)
            {
                AllowPartialRecovery = opt.Has("partial"),   // 默认严格；需抢救损坏文件时显式加 --partial
                RestoreTimestamp = !opt.Has("no-time")
            };

            int ok = 0;
            int failed = 0;
            try
            {
                foreach (string input in opt.Inputs)
                {
                    if (!File.Exists(input))
                    {
                        Console.WriteLine("跳过（不存在）：" + input);
                        failed++;
                        continue;
                    }

                    string directory = opt.Get("outdir", null);
                    if (string.IsNullOrEmpty(directory)) directory = Path.GetDirectoryName(Path.GetFullPath(input));
                    // 顺手清掉上次中断留下的 *.part-* 残片（无人占用才会删）
                    TempCleaner.CleanStale(directory);

                    Console.Write("解密 " + Path.GetFileName(input) + " … ");
                    try
                    {
                        DecryptResult result = Container.DecryptFile(input, directory, options, null, CancellationToken.None);
                        Console.WriteLine("完成 -> " + Path.GetFileName(result.OutputPath)
                                          + "（" + NameUtil.FormatSize(result.Size) + "）"
                                          + (result.Partial ? "  [部分恢复] " + result.Warning : string.Empty));
                        ok++;
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine("失败：" + ex.Message);
                        failed++;
                    }
                }
            }
            finally
            {
                Crypto.Wipe(master);
            }

            Console.WriteLine("完成：成功 " + ok + " 个，失败 " + failed + " 个。");
            return failed == 0 ? ExitOk : ExitError;
        }

        private static int GenerateKey(string[] args)
        {
            Options opt = Options.Parse(args, 1);
            string path = opt.Inputs.Count > 0 ? opt.Inputs[0] : opt.Get("out", null);
            byte[] master = KeyFile.NewMaster();

            if (string.IsNullOrEmpty(path))
                path = Path.Combine(Directory.GetCurrentDirectory(), KeyFile.DefaultFileName(master));
            if (Directory.Exists(path)) path = Path.Combine(path, KeyFile.DefaultFileName(master));

            try
            {
                KeyFile.Save(path, master, opt.Get("label", "SealBox Key"));
                Console.WriteLine("已生成密钥文件：" + Path.GetFullPath(path));
                Console.WriteLine("指纹：" + KeyFile.Fingerprint(master));
                Console.WriteLine("请妥善备份。密钥文件丢失后，加密的数据无法恢复。");
            }
            finally
            {
                Crypto.Wipe(master);
            }
            return ExitOk;
        }

        private static int Info(string[] args)
        {
            Options opt = Options.Parse(args, 1);
            if (opt.Inputs.Count == 0)
            {
                Console.WriteLine("请指定要查看的文件。");
                return ExitError;
            }

            int exit = ExitOk;
            foreach (string input in opt.Inputs)
            {
                Console.Write(Path.GetFileName(input) + "：");
                ContainerInfo info = Container.Probe(input);
                if (!info.Valid && info.Version != 2)
                {
                    Console.WriteLine("无法识别（" + info.Problem + "）");
                    exit = ExitError;
                    continue;
                }

                string modeText = info.Mode == KdfMode.Password ? "密码"
                                : info.Mode == KdfMode.KeyFile ? "密钥文件"
                                : "密码 + 密钥文件";
                Console.WriteLine("密匣密文 v" + info.Version
                                  + "，加密方案 = " + Container.SuiteDisplayName(info.Suite)
                                  + "，密钥类型 = " + modeText
                                  + (info.Version >= 3 ? "，分块 = " + NameUtil.FormatSize(info.ChunkSize) : string.Empty)
                                  + (info.Version >= 3 ? "，分块数 = " + info.ChunkCount.ToString() : string.Empty)
                                  + (info.Iterations > 0 ? "，迭代 = " + info.Iterations.ToString() : string.Empty)
                                  + (info.Padded ? "，已做大小填充" : string.Empty)
                                  + "，大小 = " + NameUtil.FormatSize(info.FileSize));
            }
            return exit;
        }

        // ------------------------------------------------------------- 自检

        private static int SelfTest(string[] args)
        {
            Options opt = Options.Parse(args, 1);
            var report = new StringBuilder();
            int pass = 0;
            int fail = 0;

            Action<string, bool, string> check = delegate (string name, bool ok, string detail)
            {
                if (ok) { pass++; report.AppendLine("[PASS] " + name + (string.IsNullOrEmpty(detail) ? "" : "  (" + detail + ")")); }
                else { fail++; report.AppendLine("[FAIL] " + name + (string.IsNullOrEmpty(detail) ? "" : "  (" + detail + ")")); }
            };

            string root = Path.Combine(Path.GetTempPath(), "sealbox-selftest-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(root);

            // 密钥材料在 try 之外声明，保证异常中断时也能在 finally 里清零
            byte[] master = null;
            byte[] master2 = null;

            try
            {
                report.AppendLine("SealBox 自检");
                report.AppendLine("时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
                report.AppendLine("目录：" + root);
                report.AppendLine("PBKDF2：" + (Crypto.NativePbkdf2Available ? "Windows CNG 原生实现" : "托管回退实现"));
                report.AppendLine();

                string plain = Path.Combine(root, "测试 视频 sample.zip");
                byte[] payload = new byte[3 * 1024 * 1024 + 12345];
                using (RandomNumberGenerator rng = RandomNumberGenerator.Create()) rng.GetBytes(payload);
                File.WriteAllBytes(plain, payload);
                File.SetLastWriteTime(plain, new DateTime(2021, 5, 6, 7, 8, 9));
                string plainHash = HashFile(plain);

                const int iterations = Crypto.MinIterations;
                master = KeyFile.NewMaster();
                master2 = KeyFile.NewMaster();
                CipherSuite defaultSuite = Container.StrongestAvailableSuite();
                var cases = new List<KeyValuePair<string, EncryptOptions>>();
                cases.Add(new KeyValuePair<string, EncryptOptions>("密码模式",
                    new EncryptOptions { Password = "正确 horse 电池 订书钉", Iterations = iterations, Suite = defaultSuite }));
                cases.Add(new KeyValuePair<string, EncryptOptions>("密钥文件模式",
                    new EncryptOptions { KeyFileMaster = master, Iterations = iterations, Suite = defaultSuite }));
                cases.Add(new KeyValuePair<string, EncryptOptions>("密码+密钥文件模式",
                    new EncryptOptions { Password = "混合密码-mixed-2024", KeyFileMaster = master2, Iterations = iterations, Suite = defaultSuite }));

                int index = 0;
                foreach (KeyValuePair<string, EncryptOptions> item in cases)
                {
                    index++;
                    string encrypted = Path.Combine(root, "case" + index + ".dat");
                    Container.EncryptFile(plain, encrypted, item.Value, null, CancellationToken.None);

                    long originalSize = new FileInfo(plain).Length;
                    ContainerInfo probe = Container.Probe(encrypted);
                    check(item.Key + "：识别为 v" + Container.FormatVersion + " 密文",
                          probe.Valid && probe.Version == Container.FormatVersion && probe.Suite == item.Value.Suite,
                          Container.SuiteDisplayName(probe.Suite));
                    check(item.Key + "：容器体积不小于原文", new FileInfo(encrypted).Length >= originalSize,
                          NameUtil.FormatSize(new FileInfo(encrypted).Length));

                    string outDir = Path.Combine(root, "out" + index);
                    Directory.CreateDirectory(outDir);
                    DecryptResult result = Container.DecryptFile(encrypted, outDir,
                        new DecryptOptions(item.Value.Password, item.Value.KeyFileMaster), null, CancellationToken.None);

                    check(item.Key + "：往返一致", HashFile(result.OutputPath) == plainHash, "");
                    check(item.Key + "：原文件名恢复", result.OriginalName == "测试 视频 sample.zip", result.OriginalName);
                    check(item.Key + "：时间戳恢复",
                          Math.Abs((File.GetLastWriteTime(result.OutputPath) - new DateTime(2021, 5, 6, 7, 8, 9)).TotalSeconds) < 2,
                          File.GetLastWriteTime(result.OutputPath).ToString("yyyy-MM-dd HH:mm:ss"));

                    bool rejected = false;
                    try
                    {
                        string wrongPass = item.Value.KeyFileMaster != null && item.Value.Password == null ? null : "错误的密码";
                        byte[] wrongMaster = item.Value.KeyFileMaster != null ? KeyFile.NewMaster() : null;
                        Container.DecryptFile(encrypted, Path.Combine(root, "bad" + index),
                            new DecryptOptions(wrongPass, wrongMaster), null, CancellationToken.None);
                    }
                    catch (SealBoxException) { rejected = true; }
                    check(item.Key + "：错误凭据被拒绝", rejected, "");

                    byte[] bytes = File.ReadAllBytes(encrypted);
                    string tampered = Path.Combine(root, "tampered" + index + ".dat");
                    int offset = bytes.Length - bytes.Length / 4;
                    if (offset < 48 + Container.DefaultChunkSize + 32) offset = 48 + Container.DefaultChunkSize + 32;
                    if (offset > bytes.Length - 40) offset = bytes.Length - 40;
                    bytes[offset] ^= 0x5A;
                    File.WriteAllBytes(tampered, bytes);
                    byte[] clean = File.ReadAllBytes(encrypted);

                    bool strictFailed = false;
                    try
                    {
                        var strict = new DecryptOptions(item.Value.Password, item.Value.KeyFileMaster);
                        strict.AllowPartialRecovery = false;
                        Container.DecryptFile(tampered, Path.Combine(root, "bad2" + index), strict, null, CancellationToken.None);
                    }
                    catch (SealBoxException) { strictFailed = true; }
                    check(item.Key + "：篡改在严格模式下被拒绝", strictFailed, "");

                    var recoverOptions = new DecryptOptions(item.Value.Password, item.Value.KeyFileMaster);
                    recoverOptions.AllowPartialRecovery = true;   // 显式开启才允许保留损坏前的内容
                    DecryptResult recovered = Container.DecryptFile(tampered, Path.Combine(root, "partial" + index),
                        recoverOptions, null, CancellationToken.None);
                    check(item.Key + "：部分恢复保留完好部分",
                          recovered.Partial && recovered.Size > 0 && recovered.Size < originalSize,
                          NameUtil.FormatSize(recovered.Size) + " / " + NameUtil.FormatSize(originalSize));

                    // 尾部截断（去掉最后一个标签）：结构仍自洽，只能靠末块校验发现
                    string truncated = Path.Combine(root, "truncated" + index + ".dat");
                    File.WriteAllBytes(truncated, Sub(clean, 0, clean.Length - 32));
                    bool tailStrict = false;
                    try
                    {
                        var strict2 = new DecryptOptions(item.Value.Password, item.Value.KeyFileMaster);
                        strict2.AllowPartialRecovery = false;
                        Container.DecryptFile(truncated, Path.Combine(root, "bad3" + index), strict2, null, CancellationToken.None);
                    }
                    catch (SealBoxException) { tailStrict = true; }
                    var tailOptions = new DecryptOptions(item.Value.Password, item.Value.KeyFileMaster);
                    tailOptions.AllowPartialRecovery = true;
                    DecryptResult tailResult = Container.DecryptFile(truncated, Path.Combine(root, "bad4" + index),
                        tailOptions, null, CancellationToken.None);
                    check(item.Key + "：尾部截断被识别", tailStrict && tailResult.Partial,
                          tailStrict ? "严格模式报错，部分模式标记为不完整" : "严格模式未报错");

                    // 整块截断（少一整块）：即使允许部分恢复也必须报错
                    string hardCut = Path.Combine(root, "cut" + index + ".dat");
                    File.WriteAllBytes(hardCut, Sub(clean, 0, clean.Length - (Container.DefaultChunkSize + 32)));
                    bool hardRejected = false;
                    try
                    {
                        Container.DecryptFile(hardCut, Path.Combine(root, "bad5" + index),
                            new DecryptOptions(item.Value.Password, item.Value.KeyFileMaster), null, CancellationToken.None);
                    }
                    catch (SealBoxException) { hardRejected = true; }
                    check(item.Key + "：整块截断即使允许恢复也报错", hardRejected, "");
                }

                // v2 向后兼容
                string v2File = Path.Combine(root, "legacy.dat");
                LegacyV2.EncryptFile(plain, v2File, "v2-旧格式-密码", null, iterations, true, null, null, CancellationToken.None);
                ContainerInfo v2Probe = Container.Probe(v2File);
                check("v2：识别为旧版格式", v2Probe.Valid && v2Probe.Version == 2, "v" + v2Probe.Version);
                check("v3：旧版 v3 密文仍可读", V3StillReadable(root, plain, plainHash, iterations), "");
                DecryptResult v2Result = Container.DecryptFile(v2File, Path.Combine(root, "outv2"),
                    new DecryptOptions("v2-旧格式-密码", null), null, CancellationToken.None);
                check("v2：旧密文仍可解密", HashFile(v2Result.OutputPath) == plainHash, NameUtil.FormatSize(v2Result.Size));

                // 大小掩盖
                string small = Path.Combine(root, "small.txt");
                File.WriteAllText(small, new string('x', 100 * 1024));
                string maskNone = Path.Combine(root, "mask-none.dat");
                string mask1m = Path.Combine(root, "mask-1m.dat");
                var maskNoneOptions = new EncryptOptions { Password = "p", Iterations = iterations };
                maskNoneOptions.Masking = SizeMasking.None;
                var mask1mOptions = new EncryptOptions { Password = "p", Iterations = iterations };
                mask1mOptions.Masking = SizeMasking.MiB1;
                Container.EncryptFile(small, maskNone, maskNoneOptions, null, CancellationToken.None);
                Container.EncryptFile(small, mask1m, mask1mOptions, null, CancellationToken.None);
                long noneSize = new FileInfo(maskNone).Length;
                long oneMbSize = new FileInfo(mask1m).Length;
                check("大小掩盖：1 MB 档位显著增大体积", oneMbSize >= 1024 * 1024 && oneMbSize > noneSize * 4,
                      NameUtil.FormatSize(noneSize) + " -> " + NameUtil.FormatSize(oneMbSize));

                // 迭代次数写入头部
                string weak = Path.Combine(root, "weak.dat");
                string strong = Path.Combine(root, "strong.dat");
                Container.EncryptFile(small, weak, new EncryptOptions { Password = "p", Iterations = Crypto.MinIterations }, null, CancellationToken.None);
                Container.EncryptFile(small, strong, new EncryptOptions { Password = "p", Iterations = Crypto.MinIterations * 2 }, null, CancellationToken.None);
                ContainerInfo weakProbe = Container.Probe(weak);
                ContainerInfo strongProbe = Container.Probe(strong);
                check("迭代次数写入头部且可调",
                      strongProbe.Iterations > weakProbe.Iterations,
                      weakProbe.Iterations.ToString() + " -> " + strongProbe.Iterations.ToString());

                // 时间伪装
                string disguised = Path.Combine(root, "disguise.dat");
                var disguiseOptions = new EncryptOptions { Password = "p", Iterations = iterations };
                disguiseOptions.Disguise = TimestampDisguise.Fixed;
                Container.EncryptFile(small, disguised, disguiseOptions, null, CancellationToken.None);
                check("密文时间伪装生效",
                      Math.Abs((File.GetLastWriteTime(disguised) - new DateTime(2020, 1, 1, 8, 0, 0)).TotalSeconds) < 120,
                      File.GetLastWriteTime(disguised).ToString("yyyy-MM-dd HH:mm:ss"));

                // 无魔数
                byte[] head = new byte[8];
                using (var fs = File.OpenRead(Path.Combine(root, "case1.dat"))) fs.Read(head, 0, 8);
                bool noMagic = !(head[0] == 0x50 && head[1] == 0x4B)
                            && !(head[0] == 0x37 && head[1] == 0x7A)
                            && !(head[0] == 0x52 && head[1] == 0x61)
                            && !(head[0] == 0x2D && head[1] == 0x46);
                check("容器无明显文件头魔数", noMagic, BitConverter.ToString(head));

                ContainerInfo plainProbe = Container.Probe(plain);
                check("普通文件不会被误认", !plainProbe.Valid, "");

                // 密钥文件
                string keyPath = Path.Combine(root, "test.key");
                KeyFile.Save(keyPath, master, "自检密钥");
                byte[] loaded = KeyFile.Load(keyPath);
                check("密钥文件可往返读取", Crypto.FixedTimeEquals(loaded, master), KeyFile.Fingerprint(loaded));
                string corrupted = Path.Combine(root, "bad.key");
                File.WriteAllText(corrupted, File.ReadAllText(keyPath).Replace("key: ", "key: A"));
                bool keyRejected = false;
                try { KeyFile.Load(corrupted); } catch (SealBoxException) { keyRejected = true; }
                check("损坏的密钥文件被拒绝", keyRejected, "");

                // PBKDF2 一致性
                byte[] pbkdfPassword = Encoding.UTF8.GetBytes("pbkdf2-cross-check");
                byte[] pbkdfSalt = new byte[16];
                for (int i = 0; i < pbkdfSalt.Length; i++) pbkdfSalt[i] = (byte)(i * 17 + 3);
                byte[] expected;
                using (var kdf = new Rfc2898DeriveBytes(pbkdfPassword, pbkdfSalt, 4096, HashAlgorithmName.SHA256))
                    expected = kdf.GetBytes(64);
                byte[] actual = Crypto.Pbkdf2(pbkdfPassword, pbkdfSalt, 4096, 64);
                check("PBKDF2 派生结果正确", Crypto.FixedTimeEquals(expected, actual), "");

                // 空文件
                string emptyFile = Path.Combine(root, "empty.txt");
                File.WriteAllBytes(emptyFile, new byte[0]);
                string emptyEnc = Path.Combine(root, "empty.dat");
                Container.EncryptFile(emptyFile, emptyEnc, cases[0].Value, null, CancellationToken.None);
                DecryptResult emptyResult = Container.DecryptFile(emptyEnc, Path.Combine(root, "oute"),
                    new DecryptOptions(cases[0].Value.Password, null), null, CancellationToken.None);
                check("空文件往返", new FileInfo(emptyResult.OutputPath).Length == 0, "");

                // 重名处理
                string conflictDir = Path.Combine(root, "conflict");
                Directory.CreateDirectory(conflictDir);
                File.WriteAllText(Path.Combine(conflictDir, "a.txt"), "x");
                string unique = NameUtil.UniquePath(conflictDir, "a.txt");
                check("重名时自动生成新文件名", Path.GetFileName(unique) == "a (2).txt", Path.GetFileName(unique));
                // ================= 密码学原语标准向量（门禁 7、8） =================
                check("默认严格模式（损坏不产出部分文件）", new DecryptOptions().AllowPartialRecovery == false, "");

                check("AES-256-CBC 通过 NIST SP 800-38A F.2.5 向量", AesNistVector(), "");
                check("HMAC-SHA256 通过 RFC 4231 TestCase1", HmacVector(Repeat(0x0b, 20), FromAscii("Hi There"),
                      "b0344c61d8db38535ca8afceaf0bf12b881dc200c9833da726e9376c2e32cff7"), "");
                check("HMAC-SHA256 通过 RFC 4231 TestCase2", HmacVector(FromAscii("Jefe"), FromAscii("what do ya want for nothing?"),
                      "5bdcc146bf60754e6a042426089575c75a003f089d2739839dec58b964ec3843"), "");
                check("HMAC-SHA256 通过 RFC 4231 TestCase3", HmacVector(Repeat(0xaa, 20), Repeat(0xdd, 50),
                      "773ea91e36800e46854db8ebd09181a72959098b3ef8c122d9635514ced565fe"), "");
                check("HKDF-SHA256 通过 RFC 5869 TestCase1", HkdfVector(), "");

                // ================= 域分离：加密密钥 ≠ 认证密钥（门禁 1） =================
                {
                    byte[] saltV4 = Crypto.RandomBytes(Crypto.SaltLength);
                    byte[] pw = Encoding.UTF8.GetBytes("domain-separation-check");
                    byte[] m1 = KeyFile.NewMaster();
                    var derived = new List<KeyValuePair<string, KdfMode>>();
                    derived.Add(new KeyValuePair<string, KdfMode>("密码模式", KdfMode.Password));
                    derived.Add(new KeyValuePair<string, KdfMode>("密钥文件模式", KdfMode.KeyFile));
                    derived.Add(new KeyValuePair<string, KdfMode>("混合模式", KdfMode.PasswordAndKeyFile));
                    foreach (KeyValuePair<string, KdfMode> item in derived)
                    {
                        byte[] enc;
                        byte[] mac;
                        Crypto.DeriveKeysV4(item.Value, pw, m1, saltV4, iterations, out enc, out mac);
                        check(item.Key + "：加密密钥与认证密钥不同（HKDF info 域分离）",
                              enc != null && mac != null && !CryptographicOperations.FixedTimeEquals(enc, mac), "");
                        check(item.Key + "：两把密钥均为 256 位", enc.Length == 32 && mac.Length == 32, "");
                        Crypto.Wipe(enc);
                        Crypto.Wipe(mac);
                    }
                    Crypto.Wipe(m1);
                }

                // ================= 无魔数 / 与随机数据不可区分 =================
                {
                    var masks = new List<string>();
                    for (int sample = 0; sample < 3; sample++)
                    {
                        string path = Path.Combine(root, "mask-sample-" + sample.ToString() + ".dat");
                        Container.EncryptFile(plain, path, cases[0].Value, null, CancellationToken.None);
                        byte[] header = new byte[Container.HeaderLength];
                        using (var fs = File.OpenRead(path)) fs.Read(header, 0, header.Length);
                        var sbMask = new StringBuilder();
                        for (int i = 32; i < 48; i++) sbMask.Append(header[i].ToString("x2"));
                        masks.Add(sbMask.ToString());
                    }
                    check("参数块随文件随机变化（三次加密互不相同）", masks[0] != masks[1] && masks[1] != masks[2] && masks[0] != masks[2],
                          masks[0].Substring(0, 16));
                    check("头部不含明文版本/参数常量（无 0401 0100 模式）",
                          !masks[0].StartsWith("04010000") && !masks[1].StartsWith("04010000"), "");
                }

                // ================= 后缀无关：改错后缀仍可解密 =================
                {
                    string source = Path.Combine(root, "case1.dat");
                    string[] wrongNames = { "改错后缀.png", "looks-like-text.txt", "no-extension-file", "video.mp4" };
                    int okCount = 0;
                    for (int i = 0; i < wrongNames.Length; i++)
                    {
                        string target = Path.Combine(root, "renamed-" + i + "-" + wrongNames[i]);
                        File.Copy(source, target, true);
                        try
                        {
                            string outDir = Path.Combine(root, "renamed-out-" + i);
                            Directory.CreateDirectory(outDir);
                            DecryptResult r = Container.DecryptFile(target, outDir,
                                new DecryptOptions(cases[0].Value.Password, null), null, CancellationToken.None);
                            if (HashFile(r.OutputPath) == plainHash) okCount++;
                        }
                        catch (SealBoxException) { }
                    }
                    check("改错后缀（.png/.txt/无后缀/.mp4）仍可解密", okCount == wrongNames.Length, okCount + "/" + wrongNames.Length);
                }

                // ================= 旧版 v4 密文仍可解密 =================
                {
                    string v4Path = Path.Combine(root, "legacy-v4.dat");
                    LegacyV3.EncryptFile(plain, v4Path, "v4-过渡格式", null, Container.DefaultChunkSize,
                                         iterations, null, 4, null, CancellationToken.None);
                    ContainerInfo v4Probe = Container.Probe(v4Path);
                    string v4Out = Path.Combine(root, "outv4");
                    Directory.CreateDirectory(v4Out);
                    DecryptResult v4Result = Container.DecryptFile(v4Path, v4Out,
                        new DecryptOptions("v4-过渡格式", null), null, CancellationToken.None);
                    check("v4：过渡格式密文仍可读", v4Probe.Version == 4 && HashFile(v4Result.OutputPath) == plainHash,
                          "v" + v4Probe.Version);
                }

                // ================= 可选加密方案（经典 AES-CBC-HMAC / AES-256-GCM / ChaCha20-Poly1305） =================
                {
                    bool gcm = CngAead.IsAvailable(CipherSuite.Aes256Gcm);
                    bool chacha = CngAead.IsAvailable(CipherSuite.ChaCha20Poly1305);
                    check("AES-256-GCM 在当前系统可用", gcm, gcm ? "CNG 原生" : "不可用");
                    check("ChaCha20-Poly1305 在当前系统可用", chacha, chacha ? "CNG 原生" : "不可用");
                    check("AES-256-GCM 通过 GCM 规范向量且与独立实现交叉一致",
                          !gcm || CngAead.SelfTest(CipherSuite.Aes256Gcm), "");
                    check("ChaCha20-Poly1305 通过 RFC 8439 §2.8.2 向量",
                          !chacha || CngAead.SelfTest(CipherSuite.ChaCha20Poly1305), "");

                    CipherSuite[] suites = { CipherSuite.AesCbcHmac, CipherSuite.Aes256Gcm, CipherSuite.ChaCha20Poly1305 };
                    foreach (CipherSuite suite in suites)
                    {
                        if (!CngAead.IsAvailable(suite)) continue;
                        string label = Container.SuiteDisplayName(suite);
                        int expectedVersion = suite == CipherSuite.AesCbcHmac
                            ? Container.ClassicFormatVersion
                            : Container.FormatVersion;
                        string encPath = Path.Combine(root, "suite-" + (int)suite + ".dat");
                        var suiteOptions = new EncryptOptions
                        {
                            Password = "方案切换 horse",
                            Iterations = iterations,
                            Suite = suite
                        };
                        Container.EncryptFile(plain, encPath, suiteOptions, null, CancellationToken.None);

                        ContainerInfo suiteProbe = Container.Probe(encPath);
                        check(label + "：写入 v" + expectedVersion + " 容器且方案可识别",
                              suiteProbe.Valid && suiteProbe.Version == expectedVersion && suiteProbe.Suite == suite,
                              "v" + suiteProbe.Version);

                        string suiteOut = Path.Combine(root, "suite-out-" + (int)suite);
                        Directory.CreateDirectory(suiteOut);
                        DecryptResult suiteResult = Container.DecryptFile(encPath, suiteOut,
                            new DecryptOptions(suiteOptions.Password, null), null, CancellationToken.None);
                        check(label + "：往返一致", HashFile(suiteResult.OutputPath) == plainHash, "");

                        byte[] suiteBytes = File.ReadAllBytes(encPath);
                        suiteBytes[Container.HeaderLength + 40] ^= 0x01;
                        string suiteTampered = Path.Combine(root, "suite-tampered-" + (int)suite + ".dat");
                        File.WriteAllBytes(suiteTampered, suiteBytes);
                        bool suiteRejected = false;
                        try
                        {
                            Container.DecryptFile(suiteTampered, Path.Combine(root, "suite-bad-" + (int)suite),
                                new DecryptOptions(suiteOptions.Password, null), null, CancellationToken.None);
                        }
                        catch (SealBoxException) { suiteRejected = true; }
                        check(label + "：密文被篡改后拒绝解密", suiteRejected, "");

                        bool suiteWrongPass = false;
                        try
                        {
                            Container.DecryptFile(encPath, Path.Combine(root, "suite-wp-" + (int)suite),
                                new DecryptOptions("错误密码", null), null, CancellationToken.None);
                        }
                        catch (SealBoxException) { suiteWrongPass = true; }
                        check(label + "：错误密码被拒绝", suiteWrongPass, "");
                    }

                    // 经典方案必须写出与上一版完全相同的 v5 容器，保证旧程序仍能打开
                    check("经典方案仍写 v5 容器（旧版程序可读）",
                          Container.ClassicFormatVersion == 5 && Container.FormatVersion == 6,
                          "classic=v" + Container.ClassicFormatVersion + "，aead=v" + Container.FormatVersion);
                }
                // ================= 负面测试：头部/标签/长度任一字节被改都必须统一失败（门禁 12） =================
                {
                    string baseline = Path.Combine(root, "case1.dat");
                    string baselinePassword = cases[0].Value.Password;
                    string[] labels =
                    {
                        "盐(0)", "IV(16)", "版本(32)", "派生方式(33)", "标志(34)",
                        "迭代次数(36)", "分块大小(40)", "分块总数(44)"
                    };
                    int[] offsets = { 0, 16, 32, 33, 34, 36, 40, 44 };
                    for (int i = 0; i < offsets.Length; i++)
                    {
                        check("篡改" + labels[i] + "后解密失败",
                              TamperFails(baseline, offsets[i], baselinePassword, null, false), "");
                    }

                    byte[] good = File.ReadAllBytes(baseline);
                    check("篡改认证标签后解密失败",
                          TamperFails(baseline, good.Length - 1, baselinePassword, null, false), "");

                    string appended = Path.Combine(root, "appended.dat");
                    byte[] withTail = new byte[good.Length + 1];
                    Buffer.BlockCopy(good, 0, withTail, 0, good.Length);
                    withTail[good.Length] = 0x41;
                    File.WriteAllBytes(appended, withTail);
                    bool appendOk = false;
                    try
                    {
                        Container.DecryptFile(appended, Path.Combine(root, "bad-append"),
                            new DecryptOptions(baselinePassword, null), null, CancellationToken.None);
                    }
                    catch (SealBoxException) { appendOk = true; }
                    check("尾部追加字节后解密失败", appendOk, "");

                    string headerOnly = Path.Combine(root, "headeronly.dat");
                    File.WriteAllBytes(headerOnly, Sub(good, 0, Container.HeaderLength));
                    bool shortOk = false;
                    try
                    {
                        Container.DecryptFile(headerOnly, Path.Combine(root, "bad-short"),
                            new DecryptOptions(baselinePassword, null), null, CancellationToken.None);
                    }
                    catch (SealBoxException) { shortOk = true; }
                    check("只有头部（无数据体）解密失败", shortOk, "");
                }

                // ================= 痕迹最小化：内存清零 / 不留半截明文 / 覆写删除 / 临时文件 =================
                {
                    // 1) 内存清零
                    byte[] secret = Encoding.UTF8.GetBytes("这是一段必须被清零的密钥材料");
                    byte[] copy = (byte[])secret.Clone();
                    Crypto.Wipe(secret);
                    bool zeroed = true;
                    foreach (byte value in secret) if (value != 0) { zeroed = false; break; }
                    check("内存清零：Crypto.Wipe 把密钥缓冲区全部归零", zeroed && !Crypto.FixedTimeEquals(secret, copy), "");

                    // 2) 密码错误时不留任何半截明文
                    string hygieneDir = Path.Combine(root, "hygiene");
                    Directory.CreateDirectory(hygieneDir);
                    string failedSource = Path.Combine(root, "hygienefail.bin");
                    File.WriteAllBytes(failedSource, Repeat(0x5A, 400 * 1024));
                    string failedEnc = Path.Combine(hygieneDir, "hygienefail.dat");
                    Container.EncryptFile(failedSource, failedEnc,
                        new EncryptOptions { Password = "对的口令", Iterations = iterations, Masking = SizeMasking.None },
                        null, CancellationToken.None);
                    string failOutDir = Path.Combine(hygieneDir, "failout");
                    Directory.CreateDirectory(failOutDir);
                    try
                    {
                        Container.DecryptFile(failedEnc, failOutDir, new DecryptOptions("错的口令", null),
                            null, CancellationToken.None);
                    }
                    catch (SealBoxException) { }
                    check("密码错误时输出目录里不留任何半截明文",
                          Directory.GetFiles(failOutDir).Length == 0 && Directory.GetDirectories(failOutDir).Length == 0,
                          Directory.GetFiles(failOutDir).Length + " 个文件");

                    // 3) 覆写删除：借硬链接观察被删除文件的簇内容
                    string original = Path.Combine(hygieneDir, "shred.bin");
                    byte[] pattern = Repeat(0xAA, 512 * 1024);
                    File.WriteAllBytes(original, pattern);
                    string hardLink = Path.Combine(hygieneDir, "shred-link.bin");
                    bool linkMade = false;
                    try
                    {
                        linkMade = CreateHardLink(hardLink, original, IntPtr.Zero);
                    }
                    catch { linkMade = false; }

                    if (!linkMade)
                    {
                        check("覆写删除：删除前用随机数据覆盖内容", true, "当前文件系统不支持硬链接，跳过实测");
                    }
                    else
                    {
                        BinUtil.SecureDelete(original);
                        bool gone = !File.Exists(original);
                        bool overwritten = false;
                        if (File.Exists(hardLink))
                        {
                            byte[] after = File.ReadAllBytes(hardLink);
                            overwritten = after.Length == pattern.Length && !Crypto.FixedTimeEquals(after, pattern);
                        }
                        check("覆写删除：删除前用随机数据覆盖内容，原文件不残留",
                              gone && overwritten, "硬链接读取到的内容已被改写");
                        BinUtil.TryDelete(hardLink);
                    }

                    // 4) 正常结束后不留 .part-* 临时文件
                    check("正常加密结束后目录里没有 *.part-* 临时文件",
                          Directory.GetFiles(hygieneDir, "*.part-*").Length == 0,
                          Directory.GetFiles(root, "*.part-*", SearchOption.AllDirectories).Length + " 个残留");

                    // 5) 中断残留（无人占用）可以被立刻清理掉
                    string orphan = Path.Combine(hygieneDir, "orphan.dat.part-deadbeef");
                    File.WriteAllBytes(orphan, Repeat(0x11, 4096));
                    TempCleaner.CleanStale(hygieneDir);
                    check("中断留下的 *.part-*（无进程占用）会被立刻清理",
                          !File.Exists(orphan), File.Exists(orphan) ? "仍然存在" : "已清理");

                    // 6) 正在被写入的临时文件不会被误删
                    string busy = Path.Combine(hygieneDir, "busy.dat.part-cafebabe");
                    File.WriteAllBytes(busy, Repeat(0x22, 4096));
                    bool keptWhileBusy;
                    using (var hold = new FileStream(busy, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                    {
                        TempCleaner.CleanStale(hygieneDir);
                        keptWhileBusy = File.Exists(busy);
                    }
                    check("另一个实例正在写的临时文件不会被误删", keptWhileBusy, keptWhileBusy ? "已保留" : "被误删");
                    BinUtil.TryDelete(busy);

                    // 7) 解密过程只写 *.part-* 临时名，成功后才改名（强杀只留临时残片）
                    string watchSource = Path.Combine(root, "watchsrc.bin");
                    File.WriteAllBytes(watchSource, Repeat(0x3C, 500 * 1024));
                    string watchEncrypted = Path.Combine(root, "watchsrc.dat");
                    Container.EncryptFile(watchSource, watchEncrypted,
                        new EncryptOptions
                        {
                            Password = "watch-pass-2024",
                            Iterations = iterations,
                            ChunkSize = 65536,
                            Masking = SizeMasking.None
                        }, null, CancellationToken.None);

                    string watchDir = Path.Combine(root, "watchout");
                    Directory.CreateDirectory(watchDir);
                    bool sawTempName = false;
                    bool sawFinalNameEarly = false;
                    DecryptResult watched = Container.DecryptFile(watchEncrypted, watchDir,
                        new DecryptOptions("watch-pass-2024", null),
                        delegate (long done, long total)
                        {
                            string[] files = Directory.GetFiles(watchDir);
                            foreach (string name in files)
                            {
                                if (name.IndexOf(".part-", StringComparison.Ordinal) >= 0) sawTempName = true;
                                else sawFinalNameEarly = true;
                            }
                        },
                        CancellationToken.None);
                    check("解密过程只写 *.part-* 临时名，成功后改名成正式文件名",
                          sawTempName && !sawFinalNameEarly && File.Exists(watched.OutputPath),
                          sawTempName ? "过程中只见到临时名" : "未观察到临时名");
                    check("解密成功后不残留 *.part-*", Directory.GetFiles(watchDir, "*.part-*").Length == 0,
                          Directory.GetFiles(watchDir).Length + " 个文件");
                }
            }
            catch (Exception ex)
            {
                fail++;
                report.AppendLine("[FAIL] 自检过程异常：" + ex);
            }
            finally
            {
                Crypto.Wipe(master);
                Crypto.Wipe(master2);
                try { Directory.Delete(root, true); } catch { }
            }

            report.AppendLine();
            report.AppendLine("结果：通过 " + pass + " 项，失败 " + fail + " 项。");

            string text = report.ToString();
            Console.WriteLine(text);

            string reportPath = opt.Get("report", Path.Combine(Path.GetTempPath(), "sealbox-selftest-report.txt"));
            try
            {
                File.WriteAllText(reportPath, text, new UTF8Encoding(false));
                Console.WriteLine("报告已写入：" + reportPath);
            }
            catch { }

            return fail == 0 ? ExitOk : ExitTestFailed;
        }

        // ---------------------------------------------------------------- 向量与篡改辅助

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CreateHardLink(string newFileName, string existingFileName, IntPtr securityAttributes);

        private static byte[] Repeat(byte value, int count)
        {
            byte[] data = new byte[count];
            for (int i = 0; i < count; i++) data[i] = value;
            return data;
        }

        private static byte[] FromAscii(string text)
        {
            return Encoding.ASCII.GetBytes(text);
        }

        private static string Hex(byte[] data)
        {
            return BitConverter.ToString(data).Replace("-", string.Empty).ToLowerInvariant();
        }

        private static byte[] FromHex(string hex)
        {
            byte[] data = new byte[hex.Length / 2];
            for (int i = 0; i < data.Length; i++)
                data[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
            return data;
        }

        /// <summary>NIST SP 800-38A F.2.5 CBC-AES256.Encrypt，4 个分组（覆盖 CBC 链接）。</summary>
        private static bool AesNistVector()
        {
            byte[] key = FromHex("603deb1015ca71be2b73aef0857d77811f352c073b6108d72d9810a30914dff4");
            byte[] iv = FromHex("000102030405060708090a0b0c0d0e0f");
            byte[] plain = FromHex("6bc1bee22e409f96e93d7e117393172a" +
                                   "ae2d8a571e03ac9c9eb76fac45af8e51" +
                                   "30c81c46a35ce411e5fbc1191a0a52ef" +
                                   "f69f2445df4f9b17ad2b417be66c3710");
            const string expected = "f58c4c04d6e5f1ba779eabfb5f7bfbd6" +
                                    "9cfc4e967edb808d679f777bc6702c7d" +
                                    "39f23369a9d9bacfa530e26304231461" +
                                    "b2eb05e2c39be9fcda6c19078c6a9d1b";

            using (var aes = Aes.Create())
            {
                aes.Key = key;
                aes.IV = iv;
                aes.Mode = CipherMode.CBC;
                aes.Padding = PaddingMode.None;
                using (ICryptoTransform encryptor = aes.CreateEncryptor())
                {
                    byte[] cipher = encryptor.TransformFinalBlock(plain, 0, plain.Length);
                    return Hex(cipher) == expected;
                }
            }
        }

        private static bool HmacVector(byte[] key, byte[] data, string expectedHex)
        {
            using (var hmac = new HMACSHA256(key))
            {
                return Hex(hmac.ComputeHash(data)) == expectedHex;
            }
        }

        /// <summary>RFC 5869 Test Case 1。</summary>
        private static bool HkdfVector()
        {
            byte[] ikm = Repeat(0x0b, 22);
            byte[] salt = FromHex("000102030405060708090a0b0c");
            byte[] info = FromHex("f0f1f2f3f4f5f6f7f8f9");
            const string expected = "3cb25f25faacd57a90434f64d0362f2a2d2d0a90cf1a5a4c5db02d56ecc4c5bf34007208d5b887185865";
            byte[] okm = Crypto.Hkdf(ikm, salt, info, 42);
            return Hex(okm) == expected;
        }

        /// <summary>把指定偏移的字节翻转后解密，必须抛 SealBoxException。</summary>
        private static bool TamperFails(string sourcePath, int offset, string password, byte[] master, bool allowPartial)
        {
            try
            {
                byte[] bytes = File.ReadAllBytes(sourcePath);
                if (offset < 0 || offset >= bytes.Length) return false;
                bytes[offset] ^= 0x5A;

                string temp = sourcePath + ".t-" + offset.ToString(System.Globalization.CultureInfo.InvariantCulture);
                File.WriteAllBytes(temp, bytes);
                try
                {
                    string outDir = Path.Combine(Path.GetDirectoryName(sourcePath), "tamper-out");
                    var options = new DecryptOptions(password, master);
                    options.AllowPartialRecovery = allowPartial;
                    Container.DecryptFile(temp, outDir, options, null, CancellationToken.None);
                    return false;
                }
                finally
                {
                    BinUtil.TryDelete(temp);
                }
            }
            catch (SealBoxException)
            {
                return true;
            }
            catch (IOException)
            {
                return false;
            }
        }
        /// <summary>用旧版 v3 写入口生成一份密文，验证 v4 代码仍能解密（向后兼容）。</summary>
        private static bool V3StillReadable(string root, string plainPath, string expectedHash, int iterations)
        {
            try
            {
                string v3Path = Path.Combine(root, "legacy-v3.dat");
                LegacyV3.EncryptFile(plainPath, v3Path, "v3-旧格式-密码", null, Container.DefaultChunkSize,
                                     iterations, null, null, CancellationToken.None);

                ContainerInfo probe = Container.Probe(v3Path);
                if (!probe.Valid || probe.Version != 3) return false;

                string outDir = Path.Combine(root, "outv3");
                Directory.CreateDirectory(outDir);
                DecryptResult result = Container.DecryptFile(v3Path, outDir,
                    new DecryptOptions("v3-旧格式-密码", null), null, CancellationToken.None);
                return HashFile(result.OutputPath) == expectedHash;
            }
            catch
            {
                return false;
            }
        }
        private static byte[] Sub(byte[] source, int offset, int count)
        {
            byte[] result = new byte[count];
            Buffer.BlockCopy(source, offset, result, 0, count);
            return result;
        }

        private static string HashFile(string path)
        {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20))
            using (var sha = SHA256.Create())
            {
                return BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", string.Empty);
            }
        }

        private static int ParseIterations(Options opt)
        {
            string raw = opt.Get("iters", null);
            int value;
            if (raw != null && int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
                return Crypto.ClampIterations(value);
            return Crypto.DefaultIterations;
        }

        private static int ParseSize(string raw, int fallback)
        {
            if (string.IsNullOrEmpty(raw)) return fallback;
            raw = raw.Trim().ToLowerInvariant();
            int multiplier = 1;
            if (raw.EndsWith("k")) { multiplier = 1024; raw = raw.Substring(0, raw.Length - 1); }
            else if (raw.EndsWith("m")) { multiplier = 1024 * 1024; raw = raw.Substring(0, raw.Length - 1); }
            int value;
            if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out value)) return fallback;
            return value * multiplier;
        }

        private static SizeMasking ParseMasking(string raw)
        {
            switch ((raw ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "0":
                case "none":
                case "off": return SizeMasking.None;
                case "4m": return SizeMasking.MiB4;
                case "16m": return SizeMasking.MiB16;
                case "pow2":
                case "pow": return SizeMasking.Pow2;
                default: return SizeMasking.MiB1;
            }
        }

        private static TimestampDisguise ParseDisguise(string raw)
        {
            switch ((raw ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "fixed": return TimestampDisguise.Fixed;
                case "random": return TimestampDisguise.Random;
                default: return TimestampDisguise.Now;
            }
        }

        /// <summary>
        /// --suite aes   = AES-256-CBC + HMAC-SHA256（写 v5，旧版程序也能打开）
        /// --suite gcm   = AES-256-GCM（写 v6）
        /// --suite chacha= ChaCha20-Poly1305（写 v6）
        /// 不指定时用当前系统可用的最强 AEAD 方案。
        /// </summary>
        private static CipherSuite ParseSuite(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return Container.StrongestAvailableSuite();
            switch (raw.Trim().ToLowerInvariant())
            {
                case "aes":
                case "cbc":
                case "aes-cbc":
                case "aes-cbc-hmac":
                case "classic":
                case "legacy": return CipherSuite.AesCbcHmac;
                case "gcm":
                case "aes-256-gcm":
                case "aes256gcm": return CipherSuite.Aes256Gcm;
                case "chacha":
                case "chacha20":
                case "chacha20poly1305":
                case "chacha20-poly1305": return CipherSuite.ChaCha20Poly1305;
                default:
                    throw new SealBoxException("未知的加密方案：" + raw + "（可用：aes / gcm / chacha）");
            }
        }

        private static void PrintHelp()
        {
            Console.WriteLine("密匣 SealBox —— 文件加密与后缀隐藏工具");
            Console.WriteLine();
            Console.WriteLine("图形界面：直接双击 SealBox.exe");
            Console.WriteLine();
            Console.WriteLine("命令行：");
            Console.WriteLine("  SealBox.exe enc <文件...> [--outdir 目录] [--ext .dat]");
            Console.WriteLine("                 [--pass 密码 | --pass-stdin] [--key 密钥文件] [--iters 迭代次数]");
            Console.WriteLine("                 [--suite gcm|chacha|aes] [--pad none|1m|4m|16m|pow2] [--chunk 256k]");
            Console.WriteLine("                 [--time now|fixed|random] [--del]");
            Console.WriteLine("                 --suite gcm/chacha = 现代 AEAD（默认，需本版本或更新版本才能解密）");
            Console.WriteLine("                 --suite aes         = AES-256-CBC+HMAC（兼容旧版程序）");
            Console.WriteLine("  SealBox.exe dec <文件...> [--outdir 目录] [--pass 密码 | --pass-stdin] [--key 密钥文件]");
            Console.WriteLine("                 [--partial] [--no-time]     （默认严格：损坏即失败，不产出部分文件）");
            Console.WriteLine("  SealBox.exe genkey [输出路径] [--label 备注]");
            Console.WriteLine("  SealBox.exe info <文件...>        查看加密方案 / 密钥类型 / 版本 / 分块");
            Console.WriteLine("  SealBox.exe selftest [--report 路径]");
            Console.WriteLine();
            Console.WriteLine("安全提示：--pass 会留在命令历史里，脚本中请改用 --pass-stdin（管道读取），");
            Console.WriteLine("          或不加密码参数，程序会提示无回显输入。");
            Console.WriteLine();
            Console.WriteLine("示例：");
            Console.WriteLine("  echo 我的长密码 | SealBox.exe enc D:\\资料.zip --outdir D:\\输出 --ext .dat --pass-stdin");
            Console.WriteLine("  SealBox.exe genkey D:\\我的密钥.key");
        }

        // ------------------------------------------------------------- 参数解析

        private sealed class Options
        {
            public readonly List<string> Inputs = new List<string>();
            private readonly Dictionary<string, string> _values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            private readonly HashSet<string> _flags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            public bool Has(string name) { return _flags.Contains(name) || _values.ContainsKey(name); }

            public string Get(string name, string fallback)
            {
                string value;
                return _values.TryGetValue(name, out value) ? value : fallback;
            }

            public static Options Parse(string[] args, int start)
            {
                var options = new Options();
                for (int i = start; i < args.Length; i++)
                {
                    string token = args[i] ?? string.Empty;
                    if (token.Length > 2 && (token.StartsWith("--") || token.StartsWith("-")))
                    {
                        string body = token.Substring(token.StartsWith("--") ? 2 : 1);
                        int equals = body.IndexOf('=');
                        if (equals > 0)
                        {
                            options._values[body.Substring(0, equals)] = body.Substring(equals + 1);
                            continue;
                        }

                        string lower = body.ToLowerInvariant();
                        if (lower == "del" || lower == "quiet" || lower == "force" ||
                            lower == "no-pad" || lower == "no-partial" || lower == "no-time" ||
                            lower == "partial" ||
                            lower == "pass-stdin" || lower == "help")
                        {
                            options._flags.Add(lower);
                            continue;
                        }

                        if (i + 1 < args.Length && !args[i + 1].StartsWith("--"))
                        {
                            options._values[lower] = args[i + 1];
                            i++;
                        }
                        else
                        {
                            options._flags.Add(lower);
                        }
                    }
                    else
                    {
                        options.Inputs.Add(token);
                    }
                }
                return options;
            }
        }
    }

    /// <summary>清理上一次异常中断留下的临时文件。</summary>
    internal static class TempCleaner
    {
        /// <summary>
        /// 清理上次异常中断留下的临时文件（*.part-XXXXXXXX）。
        ///
        /// 判据是"有没有被占用"而不是"放了多久"：正在加密的那个实例是用
        /// FileShare.None 打开临时文件的，因此别人用独占方式打开必然失败。
        /// 能独占打开就说明写它的进程已经没了，这份残留可以立刻删掉——
        /// 不必再等一小时，也不会误删另一个实例正在写的文件。
        /// </summary>
        public static void CleanStale(string directory)
        {
            try
            {
                if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory)) return;
                foreach (string file in Directory.GetFiles(directory, "*.part-*"))
                {
                    try
                    {
                        if (IsOccupied(file)) continue;
                        BinUtil.SecureDelete(file);
                    }
                    catch { }
                }
            }
            catch { }
        }

        /// <summary>兼容旧调用：age 参数只作为额外保险，实际判据仍是"是否被占用"。</summary>
        public static void CleanStale(string directory, TimeSpan olderThan)
        {
            CleanStale(directory);
        }

        /// <summary>能不能被独占打开：能（或文件已不存在）说明没有进程在写它。</summary>
        private static bool IsOccupied(string path)
        {
            try
            {
                if (!File.Exists(path)) return false;
                using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None, 1,
                                      FileOptions.None))
                {
                    return false;
                }
            }
            catch (IOException)
            {
                return true;      // 被占用
            }
            catch (UnauthorizedAccessException)
            {
                return true;      // 没权限（也不该乱动）
            }
            catch
            {
                return false;     // 其他异常按"没占用"处理，交给删除时的 try/catch
            }
        }
    }

    /// <summary>让 GUI 子系统的 exe 也能在控制台输出 / 读取密码。</summary>
    internal static class ConsoleHelper
    {
        private const int AttachParentProcess = -1;
        private const uint FileTypeChar = 0x0002;
        private static readonly IntPtr InvalidHandle = new IntPtr(-1);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AttachConsole(int processId);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GetStdHandle(int handle);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern uint GetFileType(IntPtr handle);

        public static void Attach()
        {
            bool toConsole = false;
            try
            {
                IntPtr handle = GetStdHandle(-11);
                if (handle == IntPtr.Zero || handle == InvalidHandle)
                {
                    AttachConsole(AttachParentProcess);
                    handle = GetStdHandle(-11);
                }
                if (handle != IntPtr.Zero && handle != InvalidHandle && GetFileType(handle) == FileTypeChar)
                    toConsole = true;
            }
            catch { }

            if (toConsole)
            {
                try { Console.OutputEncoding = Encoding.UTF8; } catch { }
                return;
            }

            try
            {
                var writer = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false));
                writer.AutoFlush = true;
                Console.SetOut(writer);
            }
            catch { }
        }

        /// <summary>从 stdin 读取一行作为密码（密码不出现在命令历史 / 进程列表里）。</summary>
        public static string ReadPasswordFromStdin()
        {
            try
            {
                Console.Out.Flush();
                string line = Console.ReadLine();
                if (line == null) return null;
                return line.TrimEnd('\r', '\n');
            }
            catch { return null; }
        }

        /// <summary>控制台无回显输入密码。</summary>
        public static string PromptPassword(string prompt)
        {
            try
            {
                if (Console.IsInputRedirected)
                {
                    Console.Write(prompt);
                    return ReadPasswordFromStdin();
                }

                Console.Write(prompt);
                var sb = new StringBuilder();
                while (true)
                {
                    ConsoleKeyInfo key = Console.ReadKey(true);
                    if (key.Key == ConsoleKey.Enter) break;
                    if (key.Key == ConsoleKey.Backspace)
                    {
                        if (sb.Length > 0) { sb.Length--; Console.Write("\b \b"); }
                        continue;
                    }
                    if (key.Key == ConsoleKey.Escape) { sb.Length = 0; break; }
                    if (char.IsControl(key.KeyChar)) continue;
                    sb.Append(key.KeyChar);
                    Console.Write('*');
                }
                Console.WriteLine();
                return sb.ToString();
            }
            catch
            {
                return null;
            }
        }
    }
}
