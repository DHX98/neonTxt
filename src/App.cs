using System;
using System.IO;
using System.Runtime;
using System.Text;
using System.Windows;

namespace NeonTxt
{
    public static class Program
    {
        private static void InitMultiCoreJit()
        {
            try
            {
                string jitDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "neonTxt",
                    "jit");
                Directory.CreateDirectory(jitDir);
                ProfileOptimization.SetProfileRoot(jitDir);
                ProfileOptimization.StartProfile("neontxt.jitprofile");
            }
            catch { }
        }

        private static void LogCrash(string phase, Exception ex)
        {
            try
            {
                string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                string logDir = Path.Combine(localAppData, "neonTxt");
                Directory.CreateDirectory(logDir);
                string logPath = Path.Combine(logDir, "crash.log");
                string entry = string.Format("[{0}] ({1}) {2}\r\n\r\n",
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                    phase,
                    ex != null ? ex.ToString() : "null exception");
                File.AppendAllText(logPath, entry, new UTF8Encoding(false));
            }
            catch { }
        }

        [STAThread]
        public static void Main(string[] args)
        {
            InitMultiCoreJit();

            AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e)
            {
                LogCrash("AppDomain", e.ExceptionObject as Exception);
            };

            bool forceNewWindow = false;
            string fileArg = null;

            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    string a = args[i];
                    if (string.Equals(a, "--new-window", StringComparison.OrdinalIgnoreCase))
                    {
                        forceNewWindow = true;
                    }
                    else if (!a.StartsWith("--") && fileArg == null)
                    {
                        fileArg = a;
                    }
                }
            }

            try
            {
                using (SingleInstanceIpc ipc = new SingleInstanceIpc())
                {
                    if (!ipc.AcquireOrForward(fileArg, forceNewWindow))
                    {
                        return;
                    }

                    Application app = new Application();
                    app.DispatcherUnhandledException += delegate(object s, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
                    {
                        LogCrash("Dispatcher", e.Exception);
                        MessageBox.Show(
                            "neonTxt 遇到未预期异常，详情已写入 %LOCALAPPDATA%\\neonTxt\\crash.log：\n\n" + e.Exception.Message,
                            "neonTxt 错误",
                            MessageBoxButton.OK,
                            MessageBoxImage.Error);
                        e.Handled = true;
                    };

                    MainWindow win = new MainWindow(fileArg);

                    if (ipc.IsPrimary)
                    {
                        ipc.StartListening(delegate(string msg)
                        {
                            win.HandleExternalActivation(msg);
                        });
                    }

                    app.Run(win);
                }
            }
            catch (Exception ex)
            {
                LogCrash("Main", ex);
                MessageBox.Show("neonTxt 启动失败：" + ex.Message, "neonTxt 错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }
}
