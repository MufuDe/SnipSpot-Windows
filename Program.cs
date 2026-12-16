namespace SnipSpot;

static class Program
{
    [STAThread]
    static void Main()
    {
        using var mutex = new Mutex(true, "SnipSpot.Windows.SingleInstance", out bool isFirst);
        if (!isFirst) return;

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        ZoomBadge.Install();          // 缩放百分比角标的定时器只装一次
        Application.Run(new TrayContext());
    }
}