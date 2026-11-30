using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace SealBox.Ui
{
    /// <summary>
    /// 界面端到端自检（开发用）：不点鼠标，直接走 UI 的真实执行链路
    /// （后台线程 + 进度回调 + 完成后回到 UI 线程）。
    /// 用法：SealBox.exe flow --out 报告路径 [--lang zh-CN]
    /// </summary>
    internal static class UiFlowTest
    {
        public static int Run(string[] args)
        {
            string reportPath = Path.Combine(Path.GetTempPath(), "sealbox-ui-flow.txt");
            string langCode = null;
            for (int i = 1; i < args.Length; i++)
            {
                if (args[i] == "--out" && i + 1 < args.Length) reportPath = args[++i];
                else if (args[i] == "--lang" && i + 1 < args.Length) langCode = args[++i];
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            if (langCode != null) L.Set(L.Parse(langCode));

            var sb = new StringBuilder();
            int pass = 0;
            int fail = 0;
            string root = Path.Combine(Path.GetTempPath(), "sealbox-flow-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(root);

            Action<string, bool, string> check = delegate (string name, bool ok, string detail)
            {
                if (ok) pass++; else fail++;
                sb.AppendLine((ok ? "[PASS] " : "[FAIL] ") + name + (string.IsNullOrEmpty(detail) ? string.Empty : "  (" + detail + ")"));
            };

            var form = new MainForm();
            form.StartPosition = FormStartPosition.Manual;
            form.ShowInTaskbar = false;
            form.Bounds = new Rectangle(-4000, -4000, 1180, 820);
            form.Show();
            Application.DoEvents();

            try
            {
                const string password = "界面流程测试-UI-Flow-2024!";

                string source = Path.Combine(root, "资料 备份.zip");
                byte[] payload = new byte[1024 * 1024 + 777];
                new Random(7).NextBytes(payload);
                File.WriteAllBytes(source, payload);

                var encryptPage = (PageEncrypt)form.ProbePage(0);
                form.ProbeShowPage(0);
                Application.DoEvents();
                encryptPage.ProbeSetup(password, ".bak");
                encryptPage.ListCard.AddPaths(new[] { source });
                Application.DoEvents();
                check("加密页：文件已加入列表", encryptPage.ListCard.Files.Count == 1,
                      encryptPage.ListCard.Files.Count.ToString() + " 个");

                encryptPage.TriggerStart();
                bool finished = Pump(encryptPage, 60000);
                check("加密页：执行完毕（未卡死）", finished, finished ? "ok" : "超时");
                Application.DoEvents();

                string encrypted = source + ".bak";
                check("加密页：生成 .bak 密文", File.Exists(encrypted),
                      File.Exists(encrypted) ? Core.NameUtil.FormatSize(new FileInfo(encrypted).Length) : "缺失");
                check("加密页：成功项已移出列表", encryptPage.ListCard.Files.Count == 0,
                      encryptPage.ListCard.Files.Count.ToString() + " 个");

                var decryptPage = (PageDecrypt)form.ProbePage(1);
                form.ProbeShowPage(1);
                Application.DoEvents();
                decryptPage.ProbeSetup(password);
                decryptPage.ListCard.AddPaths(new[] { encrypted });
                Application.DoEvents();
                decryptPage.TriggerStart();
                bool finished2 = Pump(decryptPage, 60000);
                check("解密页：执行完毕（未卡死）", finished2, finished2 ? "ok" : "超时");
                Application.DoEvents();

                string restored = Path.Combine(root, "资料 备份 (2).zip");
                check("解密页：还原原文件名（重名自动加序号）", File.Exists(restored), Path.GetFileName(restored));
                if (File.Exists(restored))
                {
                    byte[] a = File.ReadAllBytes(source);
                    byte[] b = File.ReadAllBytes(restored);
                    bool same = a.Length == b.Length;
                    if (same)
                    {
                        for (int i = 0; i < a.Length; i++)
                        {
                            if (a[i] != b[i]) { same = false; break; }
                        }
                    }
                    check("解密页：内容与原文完全一致", same, Core.NameUtil.FormatSize(a.Length));
                }

                // 加密方案切换：现代 AEAD（v6 容器）在界面里同样能走通
                Core.CipherSuite[] modern =
                {
                    Core.CipherSuite.Aes256Gcm, Core.CipherSuite.ChaCha20Poly1305
                };
                foreach (Core.CipherSuite suite in modern)
                {
                    if (!Core.Container.IsSuiteAvailable(suite)) continue;
                    string label = Core.Container.SuiteDisplayName(suite);
                    form.ProbeShowPage(0);
                    Application.DoEvents();
                    var page = (PageEncrypt)form.ProbePage(0);
                    string src = Path.Combine(root, "方案 " + (int)suite + ".bin");
                    File.WriteAllBytes(src, payload);
                    page.ProbeSetup(password, ".s" + (int)suite);
                    page.ProbeSelectSuite(suite);
                    Application.DoEvents();
                    page.ListCard.AddPaths(new[] { src });
                    Application.DoEvents();
                    page.TriggerStart();
                    bool done = Pump(page, 60000);
                    Application.DoEvents();

                    string produced = src + ".s" + (int)suite;
                    Core.ContainerInfo info = Core.Container.Probe(produced);
                    check("加密页：选择「" + label + "」写出 v6 密文",
                          done && info.Valid && info.Version == 6 && info.Suite == suite,
                          info.Valid ? ("v" + info.Version + " " + Core.Container.SuiteDisplayName(info.Suite)) : "缺失");

                    var dec = (PageDecrypt)form.ProbePage(1);
                    form.ProbeShowPage(1);
                    Application.DoEvents();
                    string outDir = Path.Combine(root, "out" + (int)suite);
                    Directory.CreateDirectory(outDir);
                    dec.ProbeSetup(password, outDir);
                    dec.ListCard.AddPaths(new[] { produced });
                    Application.DoEvents();
                    dec.TriggerStart();
                    bool done2 = Pump(dec, 60000);
                    Application.DoEvents();

                    string restoredFile = Path.Combine(outDir, Path.GetFileName(src));
                    bool sameBytes = File.Exists(restoredFile) && File.ReadAllBytes(restoredFile).Length == payload.Length;
                    check("解密页：「" + label + "」密文可以还原", done2 && sameBytes,
                          sameBytes ? "ok" : "缺失或长度不符");
                }

                // 复现用户报的场景：语言下拉菜单打开着的时候切换语言（重建界面会销毁菜单宿主）
                form.ProbeShowPage(3);
                Application.DoEvents();
                var settingsPage = form.ProbePage(3) as PageSettings;
                bool menuOpened = false;
                try
                {
                    if (settingsPage != null) { settingsPage.ProbeLanguageDropdown.ProbeShowMenu(); menuOpened = true; }
                }
                catch (Exception ex) { sb.AppendLine("[WARN] 打开下拉菜单异常：" + ex.GetType().Name); }

                bool switchOk = true;
                string switchError = null;
                try { form.ProbeChangeLanguage(Lang.En); }
                catch (Exception ex) { switchOk = false; switchError = ex.GetType().Name + ": " + ex.Message; }
                Application.DoEvents();
                Application.DoEvents();
                check("菜单打开时切换语言不报错（ContextMenuStrip 已释放问题）",
                      switchOk && menuOpened, switchOk ? "ok" : switchError);

                // 语言切换会重建整个界面，这里走真实路径验证不会崩
                form.ProbeChangeLanguage(Lang.En);
                Application.DoEvents();
                Application.DoEvents();
                check("多语种：切到英文并重建界面", L.Current == Lang.En && form.ProbePageCount == 5,
                      L.T("nav.encrypt"));

                form.ProbeChangeLanguage(Lang.ZhTW);
                Application.DoEvents();
                Application.DoEvents();
                check("多语种：切到繁体", L.Current == Lang.ZhTW, L.T("nav.encrypt"));

                form.ProbeChangeLanguage(Lang.Ja);
                Application.DoEvents();
                Application.DoEvents();
                check("多语种：切到日文", L.Current == Lang.Ja && form.ProbePageCount == 5,
                      L.T("nav.encrypt"));

                form.ProbeChangeLanguage(Lang.ZhCN);
                Application.DoEvents();
                Application.DoEvents();
                check("多语种：切回简体", L.Current == Lang.ZhCN, L.T("nav.encrypt"));
            }
            catch (Exception ex)
            {
                fail++;
                sb.AppendLine("[FAIL] 流程异常：" + ex);
            }
            finally
            {
                form.Close();
                form.Dispose();
                try { Directory.Delete(root, true); } catch { }
            }

            sb.AppendLine();
            sb.AppendLine("结果：通过 " + pass + " 项，失败 " + fail + " 项。");
            string text = sb.ToString();
            File.WriteAllText(reportPath, text, new UTF8Encoding(false));
            Console.WriteLine(text);
            return fail == 0 ? 0 : 2;
        }

        private static bool Pump(TaskPage page, int timeoutMilliseconds)
        {
            var watch = Stopwatch.StartNew();
            for (int i = 0; i < 100; i++)
            {
                Application.DoEvents();
                Thread.Sleep(20);
                if (page.IsRunning) break;
            }

            int idleTicks = 0;
            while (watch.ElapsedMilliseconds < timeoutMilliseconds)
            {
                Application.DoEvents();
                Thread.Sleep(30);
                if (!page.IsRunning)
                {
                    idleTicks++;
                    if (idleTicks > 3) return true;
                }
                else
                {
                    idleTicks = 0;
                }
            }
            return false;
        }
    }
}
