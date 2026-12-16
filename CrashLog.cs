using System.Text;

namespace SnipSpot;

/// <summary>
/// 全局兜底：把没被接住的异常先写进 %APPDATA%\SnipSpot\crash.log，再弹一个看得懂的提示。
/// 之前 Win 版出问题经常是"窗口一下没了"（闪退），既没有日志也没有提示，完全没法查。
/// </summary>
static class CrashLog
{
    public static string FilePath
    {
        get
        {
            try { return Path.Combine(Config.Dir, "crash.log"); }
            catch (Exception) { return Path.Combine(Path.GetTempPath(), "snipspot-crash.log"); }
        }
    }

    /// <summary>必须在建任何窗口之前调</summary>
    public static void Install()
    {
        // 默认 .NET 会弹那个英文的「Unhandled exception has occurred…」框，换成我们自己的
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);

        // 界面线程：弹提示后还能继续用
        Application.ThreadException += (s, e) => Report("界面线程", e.Exception, true);

        // 后台线程（录制线程、OCR 任务之类）：这里已经救不回来了，但至少留下现场
        AppDomain.CurrentDomain.UnhandledException +=
            (s, e) => Report("后台线程", e.ExceptionObject as Exception, false);

        TaskScheduler.UnobservedTaskException += (s, e) =>
        {
            Report("后台任务", e.Exception, false);
            e.SetObserved();
        };
    }

    public static void Report(string where, Exception ex, bool canContinue)
    {
        string text;
        try
        {
            text = "=== " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " · " + where +
                   " · 版本 " + AppInfo.Version + " ===\r\n" +
                   (ex == null ? "（没有异常对象）" : ex.ToString()) + "\r\n\r\n";
        }
        catch (Exception)
        {
            text = "=== " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " · " + where + " ===\r\n";
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath) ?? Config.Dir);
            // 日志别无限长：超过 512KB 就重开一份
            try
            {
                var fi = new FileInfo(FilePath);
                if (fi.Exists && fi.Length > 512 * 1024)
                    File.WriteAllText(FilePath, "", Encoding.UTF8);
            }
            catch (Exception) { }
            File.AppendAllText(FilePath, text, Encoding.UTF8);
        }
        catch (Exception) { }

        try
        {
            var msg = "SnipSpot 遇到一个错误：\r\n\r\n" +
                      (ex?.Message ?? "未知错误") + "\r\n\r\n" +
                      "详细信息已经写到：\r\n" + FilePath + "\r\n\r\n" +
                      (canContinue ? "点「确定」继续用，如果一直复现，把上面这个文件发给我。" 
                                   : "如果 SnipSpot 随后自己退出了，重新打开后把上面这个文件发给我。");
            MessageBox.Show(msg, "SnipSpot", MessageBoxButtons.OK,
                canContinue ? MessageBoxIcon.Warning : MessageBoxIcon.Error);
        }
        catch (Exception) { }
    }
}

/// <summary>关于框、设置页、崩溃日志共用的一处版本号</summary>
static class AppInfo
{
    public const string Version = "0.13.11";
    public const string Author = "MufuDe";
    public const string Repo = "github.com/MufuDe/SnipSpot";
}