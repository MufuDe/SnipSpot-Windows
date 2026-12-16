using System.Drawing;
using System.Windows.Forms;

namespace SnipSpot;

/// <summary>托盘菜单显示配置：按分区勾选，有快捷键的条目固定常驻、不给关</summary>
sealed class MenuSettingsForm : Form
{
    readonly Panel list;
    readonly List<(string id, CheckBox box)> boxes = new List<(string, CheckBox)>();

    public MenuSettingsForm()
    {
        Text = "菜单显示 — 勾了才在托盘菜单里出现";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(430, 560);
        Font = new Font("Microsoft YaHei UI", 9f);
        BackColor = DarkUi.WinBg;

        list = new Panel
        {
            Location = new Point(12, 12),
            Size = new Size(406, 476),
            AutoScroll = true,
            BackColor = DarkUi.FieldBg,
            BorderStyle = BorderStyle.FixedSingle
        };
        Controls.Add(list);
        BuildList();

        var btnAll = new Button { Text = "全部显示", Location = new Point(14, 502), Size = new Size(100, 30) };
        btnAll.Click += (s, e) =>
        {
            foreach (var (id, box) in boxes)
            {
                if (!box.Enabled) continue;
                box.Checked = true;
            }
        };
        Controls.Add(btnAll);

        var btnDefault = new Button { Text = "恢复默认", Location = new Point(122, 502), Size = new Size(100, 30) };
        btnDefault.Click += (s, e) =>
        {
            // 恢复默认 = 全部显示（有快捷键的那些本来就不受配置影响）
            Config.MenuHidden.Clear();
            Config.Save();
            foreach (var (id, box) in boxes)
                if (box.Enabled) box.Checked = !Config.IsMenuHidden(id);
        };
        Controls.Add(btnDefault);

        var btnClose = new Button
        {
            Text = "关闭",
            Location = new Point(320, 502),
            Size = new Size(80, 30),
            DialogResult = DialogResult.OK
        };
        // 托盘里是 Show() 打开的，DialogResult 不会关窗
        btnClose.Click += (s, e) => Close();
        Controls.Add(btnClose);

        DarkUi.Apply(this);
        list.BackColor = DarkUi.FieldBg;
        foreach (var (id, box) in boxes)
            if (!box.Enabled) box.ForeColor = DarkUi.MutedFg;
        AcceptButton = btnClose;
        CancelButton = btnClose;
    }

    void BuildList()
    {
        int y = 8;
        string current = null;
        foreach (var item in TrayContext.Catalog)
        {
            if (item.section != current)
            {
                current = item.section;
                list.Controls.Add(new Label
                {
                    Text = current,
                    Location = new Point(10, y + 6),
                    AutoSize = true,
                    Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold),
                    ForeColor = Color.FromArgb(90, 90, 96)
                });
                y += 28;
            }

            var box = new CheckBox
            {
                Text = item.hasHotkey ? item.title + "（有快捷键，常驻）" : item.title,
                Location = new Point(24, y),
                AutoSize = true,
                Checked = item.hasHotkey || !Config.IsMenuHidden(item.id),
                Enabled = !item.hasHotkey,
                ForeColor = item.hasHotkey ? Color.Gray : Color.Black
            };
            string id = item.id;
            box.CheckedChanged += (s, e) =>
            {
                if (Config.IsMenuHidden(id) == !box.Checked) return;   // 没变
                if (box.Checked) Config.MenuHidden.Remove(id);
                else Config.MenuHidden.Add(id);
                Config.Save();
            };
            list.Controls.Add(box);
            boxes.Add((id, box));
            y += 26;
        }
    }
}
