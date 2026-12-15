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
        Application.Run(new TrayContext());
    }
}