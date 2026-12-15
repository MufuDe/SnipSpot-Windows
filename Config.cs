using System.Text;

namespace SnipSpot;

/// <summary>设置与历史目录（%APPDATA%\SnipSpot）</summary>
static class Config
{
    public static readonly string Dir =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SnipSpot");

    public static string HistoryDir => Path.Combine(Dir, "history");
    static string FilePath => Path.Combine(Dir, "settings.ini");

    public static bool PinShadow { get; set; } = false;      // Win 版先不画阴影，留开关
    public static bool DirectCopy { get; set; } = false;     // 框完直接复制，不弹工具栏
    public static int HistoryMax { get; set; } = 100;
    public static bool Hints { get; set; } = true;

    static Config()
    {
        try { Directory.CreateDirectory(HistoryDir); } catch (Exception) { }
        Load();
    }

    public static void Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return;
            foreach (var raw in File.ReadAllLines(FilePath, Encoding.UTF8))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#")) continue;
                var kv = line.Split('=', 2);
                if (kv.Length != 2) continue;
                switch (kv[0].Trim())
                {
                    case "pinShadow": PinShadow = kv[1].Trim() == "1"; break;
                    case "directCopy": DirectCopy = kv[1].Trim() == "1"; break;
                    case "hints": Hints = kv[1].Trim() == "1"; break;
                    case "historyMax":
                        if (int.TryParse(kv[1].Trim(), out var n) && n > 0) HistoryMax = n;
                        break;
                }
            }
        }
        catch (Exception) { }
    }

    public static void Save()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            var lines = new[]
            {
                "# SnipSpot for Windows",
                "pinShadow=" + (PinShadow ? "1" : "0"),
                "directCopy=" + (DirectCopy ? "1" : "0"),
                "hints=" + (Hints ? "1" : "0"),
                "historyMax=" + HistoryMax
            };
            File.WriteAllLines(FilePath, lines, Encoding.UTF8);
        }
        catch (Exception) { }
    }

    /// <summary>存一张到历史目录，顺手按数量裁剪，返回路径</summary>
    public static string SaveToHistory(Bitmap bmp)
    {
        try
        {
            Directory.CreateDirectory(HistoryDir);
            var name = "SnipSpot-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + ".png";
            var path = Path.Combine(HistoryDir, name);
            bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
            Prune();
            return path;
        }
        catch (Exception)
        {
            return null;
        }
    }

    public static void Prune()
    {
        try
        {
            var files = new DirectoryInfo(HistoryDir).GetFiles("*.png");
            if (files.Length <= HistoryMax) return;
            foreach (var f in files.OrderByDescending(f => f.LastWriteTime).Skip(HistoryMax))
            {
                try { f.Delete(); } catch (Exception) { }
            }
        }
        catch (Exception) { }
    }

    public static int HistoryCount()
    {
        try { return new DirectoryInfo(HistoryDir).GetFiles("*.png").Length; }
        catch (Exception) { return 0; }
    }
}