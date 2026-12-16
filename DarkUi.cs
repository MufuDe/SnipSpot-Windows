using System.Drawing;
using System.Windows.Forms;

namespace SnipSpot;

/// <summary>
/// 把窗体的原生控件统一刷成 SnipSpot 的深色外观（跟截图编辑的工具条一致），
/// 避免同一个软件里截图侧是深色、视频侧还是浅色 WinForms 数字框。
/// </summary>
static class DarkUi
{
    public static readonly Color WinBg = Color.FromArgb(30, 31, 35);
    public static readonly Color FieldBg = Color.FromArgb(48, 50, 56);
    public static readonly Color ButtonBg = Color.FromArgb(62, 64, 70);
    public static readonly Color TextFg = Color.FromArgb(235, 235, 238);
    public static readonly Color LabelFg = Color.FromArgb(203, 206, 214);
    public static readonly Color MutedFg = Color.FromArgb(146, 148, 156);
    public static readonly Color Accent = Color.FromArgb(10, 132, 255);

    public static void Apply(Form f)
    {
        f.BackColor = WinBg;
        f.ForeColor = TextFg;
        ThemeChildren(f);
    }

    static void ThemeChildren(Control parent)
    {
        foreach (Control c in parent.Controls)
        {
            switch (c)
            {
                case LinkLabel lk:      // LinkLabel 继承自 Label，必须排在前面
                    lk.LinkColor = Color.FromArgb(120, 180, 255);
                    lk.ActiveLinkColor = Color.White;
                    lk.VisitedLinkColor = Color.FromArgb(120, 180, 255);
                    break;
                case Label lb:
                    lb.ForeColor = IsDark(lb.ForeColor) ? MutedFg : LabelFg;
                    break;
                case TextBox tb:
                    tb.BackColor = FieldBg;
                    tb.ForeColor = TextFg;
                    tb.BorderStyle = BorderStyle.FixedSingle;
                    break;
                case ComboBox cb:
                    cb.BackColor = FieldBg;
                    cb.ForeColor = TextFg;
                    cb.FlatStyle = FlatStyle.Flat;
                    break;
                case NumericUpDown num:
                    num.BackColor = FieldBg;
                    num.ForeColor = TextFg;
                    num.BorderStyle = BorderStyle.FixedSingle;
                    break;
                case CheckBox ck:
                    ck.ForeColor = LabelFg;
                    ck.BackColor = Color.Transparent;
                    break;
                case Button bt:
                    StyleButton(bt);
                    break;
                case GroupBox gb:
                    // 分组框：沿用系统边框，但底色和字色跟着走，别在深色窗体上留一块浅灰
                    gb.BackColor = WinBg;
                    gb.ForeColor = LabelFg;
                    ThemeChildren(gb);
                    break;
                case TabControl tc:
                    tc.BackColor = WinBg;
                    tc.ForeColor = TextFg;
                    ThemeChildren(tc);
                    break;
                case ListBox lb2:
                    lb2.BackColor = FieldBg;
                    lb2.ForeColor = TextFg;
                    lb2.BorderStyle = BorderStyle.FixedSingle;
                    break;
                case Panel pn:
                    pn.BackColor = FieldBg;
                    ThemeChildren(pn);
                    break;
                default:
                    ThemeChildren(c);
                    break;
            }
        }
    }

    static void StyleButton(Button b)
    {
        bool primary = b.Text == "确定";
        b.FlatStyle = FlatStyle.Flat;
        b.FlatAppearance.BorderSize = 0;
        b.BackColor = primary ? Accent : ButtonBg;
        b.ForeColor = Color.White;
        b.Font = new Font("Microsoft YaHei UI", 9f, primary ? FontStyle.Bold : FontStyle.Regular);
        b.Cursor = Cursors.Hand;
    }

    /// <summary>亮度够低就算是「浅色窗体上写的深字」，刷成浅色</summary>
    static bool IsDark(Color c)
    {
        if (c.A < 40) return true;
        double lum = 0.299 * c.R + 0.587 * c.G + 0.114 * c.B;
        return lum < 160;
    }
}