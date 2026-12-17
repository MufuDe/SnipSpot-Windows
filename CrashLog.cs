using System.Text;
using System.Windows.Forms;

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

    /// <summary>日志末尾最多 n 行（报错框里直接展示，省得再让人找文件）</summary>
    public static string Tail(int lines = 40)
    {
        try
        {
            if (!File.Exists(FilePath)) return "";
            var all = File.ReadAllLines(FilePath, Encoding.UTF8);
            if (all.Length <= lines) return string.Join("\r\n", all);
            return string.Join("\r\n", all.Skip(all.Length - lines));
        }
        catch (Exception ex) { return "（读日志失败：" + ex.Message + "）"; }
    }

    /// <summary>环境摘要：报错时一起带上，省得反复问「你什么系统什么版本」</summary>
    public static string Env(string extra = null)
    {
        var sb = new StringBuilder();
        try
        {
            sb.AppendLine("版本：" + AppInfo.Version + "  ·  " + AppInfo.Author + "  ·  " + AppInfo.Repo);
            sb.AppendLine("系统：" + Environment.OSVersion.VersionString + "  (" + (Environment.Is64BitOperatingSystem ? "64" : "32") + " 位)");
            sb.AppendLine("架构：" + System.Runtime.InteropServices.RuntimeInformation.OSArchitecture + "  ·  .NET " + Environment.Version);
            try
            {
                var n = Screen.AllScreens.Length;
                sb.Append("屏幕：" + n + " 块  ·  ");
                sb.AppendLine(string.Join(" | ", Screen.AllScreens.Select(sc =>
                    (sc.Primary ? "主屏" : "副屏") + " " + sc.Bounds.Width + "x" + sc.Bounds.Height)));
            }
            catch (Exception) { }
            sb.AppendLine("保存目录：" + Recorder.VideosDir);
            if (!string.IsNullOrEmpty(extra)) sb.AppendLine(extra);
        }
        catch (Exception) { }
        return sb.ToString();
    }

    /// <summary>写一行普通记录（不是错误），用于真机上核对行为，比如贴图回写的锚点</summary>
    public static void Note(string message)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath) ?? Config.Dir);
            var fi = new FileInfo(FilePath);
            if (fi.Exists && fi.Length > 512 * 1024)
                File.WriteAllText(FilePath, "", Encoding.UTF8);
            File.AppendAllText(FilePath,
                DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " · " + message + "\r\n",
                Encoding.UTF8);
        }
        catch (Exception) { }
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
    public const string Version = "0.13.18";
    public const string Author = "MufuDe";
    public const string Repo = "github.com/MufuDe/SnipSpot";
}