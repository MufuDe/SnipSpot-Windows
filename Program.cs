namespace SnipSpot;

static class Program
{
    [STAThread]
    static void Main()
    {
        try
        {
            using var mutex = new Mutex(true, "SnipSpot.Windows.SingleInstance", out bool isFirst);
            if (!isFirst) return;

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            CrashLog.Install();      // 先装兜底：后面任何异常都不会"窗口一下没了"还没有线索
            ZoomBadge.Install();     // 缩放百分比角标的定时器只装一次
            TipChip.Install();       // 首次贴图提示的定时器
            Application.Run(new TrayContext());
        }
        catch (Exception ex)
        {
            CrashLog.Report("启动", ex, false);
        }
    }
}