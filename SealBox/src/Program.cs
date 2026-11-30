using System;
using System.Windows.Forms;
using SealBox.Core;
using SealBox.Ui;

namespace SealBox
{
    internal static class Program
    {
        /// <summary>
        /// 无参数启动 = 图形界面；带参数启动 = 命令行模式（enc / dec / genkey / info / selftest）。
        /// </summary>
        [STAThread]
        private static int Main(string[] args)
        {
            if (args != null && args.Length > 0)
            {
                string command = args[0].TrimStart('-', '/').ToLowerInvariant();
                if (command != "gui" && command != "ui")
                {
                    if (command == "probe") return UiProbe.Run(args);
                    if (command == "flow") return UiFlowTest.Run(args);
                    return Cli.Run(args);
                }
            }

            try
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.ThreadException += delegate(object sender, System.Threading.ThreadExceptionEventArgs e)
                {
                    ShowFatal(e.Exception);
                };
                AppDomain.CurrentDomain.UnhandledException += delegate(object sender, UnhandledExceptionEventArgs e)
                {
                    ShowFatal(e.ExceptionObject as Exception);
                };

                Application.Run(new MainForm());
                return 0;
            }
            catch (Exception ex)
            {
                ShowFatal(ex);
                return 1;
            }
        }

        private static void ShowFatal(Exception ex)
        {
            try
            {
                MessageBox.Show("程序遇到未处理的错误：\r\n\r\n" + (ex == null ? "未知错误" : ex.Message),
                    "密匣", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            catch { }
        }
    }
}
