using System;
using System.Drawing;
using System.Windows.Forms;

namespace SnipSpot
{
    /// <summary>整批重命名：前缀 / 后缀两个输入框</summary>
    public class RenameDialog : Form
    {
        public string PrefixText => prefixBox.Text;
        public string SuffixText => suffixBox.Text;

        readonly TextBox prefixBox = new TextBox();
        readonly TextBox suffixBox = new TextBox();

        public RenameDialog(int count)
        {
            Text = count > 1 ? "重命名这 " + count + " 条" : "重命名这条";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(360, 168);

            var hint = new Label
            {
                Text = "在原名前面加前缀、后面加后缀，时间戳主体不动。留空就只加另一边。",
                Location = new Point(16, 12),
                Size = new Size(328, 36)
            };
            Controls.Add(hint);

            var l1 = new Label { Text = "前缀", Location = new Point(16, 56), AutoSize = true };
            Controls.Add(l1);
            prefixBox.Location = new Point(60, 52);
            prefixBox.Size = new Size(284, 24);
            Controls.Add(prefixBox);

            var l2 = new Label { Text = "后缀", Location = new Point(16, 92), AutoSize = true };
            Controls.Add(l2);
            suffixBox.Location = new Point(60, 88);
            suffixBox.Size = new Size(284, 24);
            Controls.Add(suffixBox);

            var ok = new Button { Text = "重命名", Location = new Point(180, 126), Size = new Size(80, 28) };
            ok.Click += (s, e) => { DialogResult = DialogResult.OK; Close(); };
            Controls.Add(ok);
            var cancel = new Button { Text = "取消", Location = new Point(264, 126), Size = new Size(80, 28) };
            cancel.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };
            Controls.Add(cancel);

            AcceptButton = ok;
            CancelButton = cancel;
            DarkUi.Apply(this);
        }
    }

    /// <summary>整批打标签：逗号分隔，覆盖式</summary>
    public class TagDialog : Form
    {
        public string TagText => tagBox.Text;

        readonly TextBox tagBox = new TextBox();

        public TagDialog(int count, string current)
        {
            Text = count > 1 ? "给这 " + count + " 条打标签" : "给这条打标签";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(360, 132);

            var hint = new Label
            {
                Text = "多个标签用逗号隔开，会覆盖原来的标签；留空就清掉。",
                Location = new Point(16, 12),
                Size = new Size(328, 36)
            };
            Controls.Add(hint);

            tagBox.Location = new Point(16, 56);
            tagBox.Size = new Size(328, 24);
            tagBox.Text = current ?? "";
            Controls.Add(tagBox);

            var ok = new Button { Text = "保存", Location = new Point(180, 92), Size = new Size(80, 28) };
            ok.Click += (s, e) => { DialogResult = DialogResult.OK; Close(); };
            Controls.Add(ok);
            var cancel = new Button { Text = "取消", Location = new Point(264, 92), Size = new Size(80, 28) };
            cancel.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };
            Controls.Add(cancel);

            AcceptButton = ok;
            CancelButton = cancel;
            DarkUi.Apply(this);
        }
    }

    /// <summary>打标签：已有标签按钮三态（不动 / 加 / 删），新标签写在输入框</summary>
    public class TagChipsDialog : Form
    {
        readonly List<string> names = new List<string>();
        readonly List<HashSet<string>> perFile = new List<HashSet<string>>();
        readonly Dictionary<string, int> modes = new Dictionary<string, int>();   // 0 不动 1 加 2 删
        readonly Dictionary<string, Button> buttons = new Dictionary<string, Button>();
        readonly TextBox field = new TextBox();

        public HashSet<string> AddTags => new HashSet<string>(modes.Where(kv => kv.Value == 1).Select(kv => kv.Key));
        public HashSet<string> RemoveTags => new HashSet<string>(modes.Where(kv => kv.Value == 2).Select(kv => kv.Key));
        public string[] TypedTags => field.Text.Split(new[] { ',', '，', ' ' }, StringSplitOptions.RemoveEmptyEntries)
                                              .Select(t => t.Trim()).Where(t => t.Length > 0).ToArray();

        public TagChipsDialog(IEnumerable<string> files, IEnumerable<string> allTags)
        {
            foreach (var f in files)
            {
                var rec = Config.Recents.FirstOrDefault(r => string.Equals(r.Path, f, StringComparison.OrdinalIgnoreCase));
                perFile.Add(new HashSet<string>((rec?.Tags ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                                                .Select(t => t.Trim()).Where(t => t.Length > 0)));
            }
            names.AddRange(allTags.Take(12));

            int fileCount = perFile.Count;
            Text = fileCount > 1 ? "给这 " + fileCount + " 条打标签" : "给这条打标签";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;

            var hint = new Label
            {
                Text = "已有标签：点一下变＋（加到全部），再点变−（从全部删掉）；不动就不变。",
                Location = new Point(16, 10),
                Size = new Size(360, 34)
            };
            Controls.Add(hint);

            int y = 46, col = 0;
            foreach (var t in names)
            {
                var b = new Button
                {
                    Text = t,
                    Location = new Point(16 + col * 120, y),
                    Size = new Size(112, 26),
                    FlatStyle = FlatStyle.Flat,
                    Tag = t
                };
                b.Click += (s2, e2) => Cycle(t);
                Controls.Add(b);
                buttons[t] = b;
                Paint(t);
                col++;
                if (col == 3) { col = 0; y += 30; }
            }
            if (names.Count > 0 && col != 0) y += 30;

            field.Location = new Point(16, y + 6);
            field.Size = new Size(360, 24);
            field.PlaceholderText = "新标签，逗号分隔（如 项目B, 待跟进）";
            Controls.Add(field);

            var ok = new Button { Text = "保存", Location = new Point(212, y + 42), Size = new Size(80, 28) };
            ok.Click += (s2, e2) => { DialogResult = DialogResult.OK; Close(); };
            Controls.Add(ok);
            var cancel = new Button { Text = "取消", Location = new Point(296, y + 42), Size = new Size(80, 28) };
            cancel.Click += (s2, e2) => { DialogResult = DialogResult.Cancel; Close(); };
            Controls.Add(cancel);

            ClientSize = new Size(392, y + 84);
            AcceptButton = ok;
            CancelButton = cancel;
            DarkUi.Apply(this);
        }

        void Cycle(string tag)
        {
            bool allHave = perFile.All(s => s.Contains(tag));
            int cur = modes.TryGetValue(tag, out var m) ? m : 0;
            modes[tag] = cur == 0 ? (allHave ? 2 : 1) : 0;
            Paint(tag);
        }

        void Paint(string tag)
        {
            if (!buttons.TryGetValue(tag, out var b)) return;
            int mode = modes.TryGetValue(tag, out var m) ? m : 0;
            bool allHave = perFile.All(s => s.Contains(tag));
            bool someHave = perFile.Any(s => s.Contains(tag));
            if (mode == 1) { b.Text = "＋ " + tag; b.ForeColor = Color.FromArgb(80, 200, 120); }
            else if (mode == 2) { b.Text = "− " + tag; b.ForeColor = Color.FromArgb(230, 110, 110); }
            else if (allHave) { b.Text = "✓ " + tag; b.ForeColor = DarkUi.TextFg; }
            else if (someHave) { b.Text = "± " + tag; b.ForeColor = DarkUi.MutedFg; }
            else { b.Text = tag; b.ForeColor = DarkUi.MutedFg; }
        }
    }

    /// <summary>管理标签：列出标签与条数，选一个改名（改成已有名字即合并）</summary>
    public class TagAdminDialog : Form
    {
        readonly ComboBox tagList = new ComboBox();
        readonly TextBox newName = new TextBox();
        readonly List<(string Tag, int Count)> items;
        readonly List<Button> swatches = new List<Button>();
        readonly Button autoBtn = new Button();

        public string OldTag
        {
            get
            {
                int i = tagList.SelectedIndex;
                return i >= 0 && i < items.Count ? items[i].Tag : null;
            }
        }
        public string NewTag => newName.Text;

        /// <summary>-2 = 没动颜色；-1 = 回到自动；0–7 = 指定色</summary>
        public int PickedIndex { get; private set; } = -2;

        public TagAdminDialog(List<(string Tag, int Count)> counts)
        {
            items = counts;
            Text = "管理标签（共 " + counts.Count + " 个）";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(400, 258);

            var hint = new Label
            {
                Text = "选一个标签：改名保存即全局替换（改成已有名字就是合并），点色块即改颜色。",
                Location = new Point(16, 10),
                Size = new Size(368, 34)
            };
            Controls.Add(hint);

            tagList.DropDownStyle = ComboBoxStyle.DropDownList;
            tagList.Location = new Point(16, 46);
            tagList.Size = new Size(368, 24);
            foreach (var c in counts) tagList.Items.Add(c.Tag + "   （" + c.Count + " 条）");
            tagList.SelectedIndexChanged += (s2, e2) =>
            {
                if (tagList.SelectedIndex < 0) return;
                newName.Text = items[tagList.SelectedIndex].Tag;
                PickedIndex = -2;
                PaintColors();
            };
            Controls.Add(tagList);

            newName.Location = new Point(16, 82);
            newName.Size = new Size(368, 24);
            newName.PlaceholderText = "改成…（不动就不改）";
            if (counts.Count > 0) newName.Text = counts[0].Tag;
            Controls.Add(newName);

            var colorLabel = new Label
            {
                Text = "颜色",
                Location = new Point(16, 122),
                Size = new Size(36, 20),
                ForeColor = DarkUi.MutedFg
            };
            Controls.Add(colorLabel);

            for (int i = 0; i < TagColors.Keys.Length; i++)
            {
                int idx = i;
                var b = new Button
                {
                    Location = new Point(56 + i * 30, 118),
                    Size = new Size(22, 22),
                    FlatStyle = FlatStyle.Flat,
                    Image = TagColors.Swatch(i),
                    TabStop = false
                };
                b.FlatAppearance.BorderSize = 0;
                b.Click += (s2, e2) => { PickedIndex = idx; PaintColors(); };
                new ToolTip().SetToolTip(b, TagColors.Names[i]);
                Controls.Add(b);
                swatches.Add(b);
            }

            autoBtn.Text = "自动";
            autoBtn.Location = new Point(56 + TagColors.Keys.Length * 30, 117);
            autoBtn.Size = new Size(46, 24);
            autoBtn.FlatStyle = FlatStyle.Flat;
            autoBtn.Click += (s2, e2) => { PickedIndex = -1; PaintColors(); };
            new ToolTip().SetToolTip(autoBtn, "按标签名字哈希固定一个颜色");
            Controls.Add(autoBtn);

            var colorHint = new Label
            {
                Text = "「自动」按名字哈希取色，同一个标签永远是同一个色",
                Location = new Point(16, 148),
                Size = new Size(368, 18),
                ForeColor = DarkUi.MutedFg
            };
            Controls.Add(colorHint);

            var ok = new Button { Text = "保存", Location = new Point(220, 204), Size = new Size(80, 28) };
            ok.Click += (s2, e2) => { DialogResult = DialogResult.OK; Close(); };
            Controls.Add(ok);
            var cancel = new Button { Text = "取消", Location = new Point(304, 204), Size = new Size(80, 28) };
            cancel.Click += (s2, e2) => { DialogResult = DialogResult.Cancel; Close(); };
            Controls.Add(cancel);

            AcceptButton = ok;
            CancelButton = cancel;
            PaintColors();
            DarkUi.Apply(this);
        }

        /// <summary>按「当前标签存的色 / 用户刚点的色」把色块画成带勾或不带勾</summary>
        void PaintColors()
        {
            string tag = OldTag;
            int show = PickedIndex >= 0 ? PickedIndex
                     : PickedIndex == -1 ? -1
                     : (tag != null ? TagColors.StoredIndex(tag) : -1);
            for (int i = 0; i < swatches.Count; i++)
            {
                swatches[i].Image = TagColors.Swatch(i, 18, show == i);
            }
            using (var f = new Font("Microsoft YaHei UI", 9f, show < 0 ? FontStyle.Bold : FontStyle.Regular))
                autoBtn.Font = f;
            autoBtn.ForeColor = show < 0 ? DarkUi.TextFg : DarkUi.MutedFg;
        }
    }

    /// <summary>导出选项：生成标签清单 / 文件名带标签前缀，默认都不勾</summary>
    public class ExportOptionsDialog : Form
    {
        readonly CheckBox manifest = new CheckBox();
        readonly CheckBox prefix = new CheckBox();

        public bool WithManifest => manifest.Checked;
        public bool WithTagPrefix => prefix.Checked;

        public ExportOptionsDialog(int count)
        {
            Text = count > 1 ? "导出这 " + count + " 张" : "导出这 1 张";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(420, 140);

            var hint = new Label
            {
                Text = "两个都是可选的，不勾就是原样复制。",
                Location = new Point(16, 12),
                Size = new Size(388, 20)
            };
            Controls.Add(hint);

            manifest.Text = "同目录生成「标签清单.txt」（文件名 · 标签 · 尺寸 · 时间）";
            manifest.Location = new Point(16, 44);
            manifest.Size = new Size(388, 24);
            Controls.Add(manifest);

            prefix.Text = "文件名前面加上标签（多个标签用「_」连）";
            prefix.Location = new Point(16, 74);
            prefix.Size = new Size(388, 24);
            Controls.Add(prefix);

            var ok = new Button { Text = "导出", Location = new Point(240, 106), Size = new Size(80, 26) };
            ok.Click += (s2, e2) => { DialogResult = DialogResult.OK; Close(); };
            Controls.Add(ok);
            var cancel = new Button { Text = "取消", Location = new Point(324, 106), Size = new Size(80, 26) };
            cancel.Click += (s2, e2) => { DialogResult = DialogResult.Cancel; Close(); };
            Controls.Add(cancel);

            AcceptButton = ok;
            CancelButton = cancel;
            DarkUi.Apply(this);
        }
    }

    /// <summary>历史清理规则：条数 / 大小 / 天数 / 带标签保护（0 = 不限）</summary>
    public class CleanupPolicyDialog : Form
    {
        readonly NumericUpDown count = new NumericUpDown();
        readonly NumericUpDown sizeMB = new NumericUpDown();
        readonly NumericUpDown days = new NumericUpDown();
        readonly CheckBox protect = new CheckBox();
        readonly CheckBox auto = new CheckBox();
        readonly NumericUpDown hours = new NumericUpDown();

        public int MaxCount => (int)count.Value;
        public int MaxMB => (int)sizeMB.Value;
        public int KeepDays => (int)days.Value;
        public bool ProtectTagged => protect.Checked;
        public bool AutoPrune => auto.Checked;
        public int PruneHours => (int)hours.Value;

        public CleanupPolicyDialog()
        {
            Text = "历史清理规则";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(440, 320);

            var hint = new Label
            {
                Text = "填 0 表示这一项不限。改完会先算一遍预览，确认后才真删。",
                Location = new Point(16, 12),
                Size = new Size(408, 20)
            };
            Controls.Add(hint);

            var l1 = new Label { Text = "最多保留", Location = new Point(16, 46), Size = new Size(110, 22), TextAlign = ContentAlignment.MiddleLeft };
            Controls.Add(l1);
            count.Location = new Point(132, 44);
            count.Size = new Size(84, 24);
            count.Maximum = 100000;
            count.Minimum = 0;
            count.Value = Math.Max(0, Math.Min(100000, Config.HistoryMax));
            Controls.Add(count);
            Controls.Add(new Label { Text = "张", Location = new Point(222, 46), Size = new Size(24, 22), TextAlign = ContentAlignment.MiddleLeft });

            var l2 = new Label { Text = "总大小不超过", Location = new Point(16, 82), Size = new Size(110, 22), TextAlign = ContentAlignment.MiddleLeft };
            Controls.Add(l2);
            sizeMB.Location = new Point(132, 80);
            sizeMB.Size = new Size(84, 24);
            sizeMB.Maximum = 1000000;
            sizeMB.Minimum = 0;
            sizeMB.Value = Math.Max(0, Math.Min(1000000, Config.HistoryMaxMB));
            Controls.Add(sizeMB);
            Controls.Add(new Label { Text = "MB", Location = new Point(222, 82), Size = new Size(30, 22), TextAlign = ContentAlignment.MiddleLeft });

            var l3 = new Label { Text = "只保留最近", Location = new Point(16, 118), Size = new Size(110, 22), TextAlign = ContentAlignment.MiddleLeft };
            Controls.Add(l3);
            days.Location = new Point(132, 116);
            days.Size = new Size(84, 24);
            days.Maximum = 3650;
            days.Minimum = 0;
            days.Value = Math.Max(0, Math.Min(3650, Config.HistoryKeepDays));
            Controls.Add(days);
            Controls.Add(new Label { Text = "天", Location = new Point(222, 118), Size = new Size(24, 22), TextAlign = ContentAlignment.MiddleLeft });

            protect.Text = "带标签的图不自动删（保护起来）";
            protect.Location = new Point(16, 152);
            protect.Size = new Size(300, 24);
            protect.Checked = Config.ProtectTagged;
            Controls.Add(protect);

            auto.Text = "每隔";
            auto.Location = new Point(16, 184);
            auto.Size = new Size(56, 24);
            auto.Checked = Config.AutoPrune;
            Controls.Add(auto);
            hours.Location = new Point(74, 184);
            hours.Size = new Size(60, 24);
            hours.Minimum = 0;
            hours.Maximum = 720;
            hours.Value = Math.Max(0, Math.Min(720, Config.PruneHours));
            Controls.Add(hours);
            Controls.Add(new Label
            {
                Text = "小时自动按上面的规则清一次（0 = 不跑）",
                Location = new Point(142, 186),
                Size = new Size(282, 22),
                TextAlign = ContentAlignment.MiddleLeft
            });

            var last = new Label
            {
                Text = Config.PruneSummary(),
                Location = new Point(16, 214),
                Size = new Size(408, 20),
                ForeColor = DarkUi.MutedFg
            };
            Controls.Add(last);

            var ok = new Button { Text = "预览并清理", Location = new Point(200, 280), Size = new Size(110, 28) };
            ok.Click += (s2, e2) => { DialogResult = DialogResult.OK; Close(); };
            Controls.Add(ok);
            var cancel = new Button { Text = "取消", Location = new Point(324, 280), Size = new Size(84, 28) };
            cancel.Click += (s2, e2) => { DialogResult = DialogResult.Cancel; Close(); };
            Controls.Add(cancel);

            AcceptButton = ok;
            CancelButton = cancel;
            DarkUi.Apply(this);
        }
    }

    /// <summary>「清理规则…」的完整流程：改规则 → 预览 → 确认 → 真删。历史面板和设置里共用一份。</summary>
    public static class CleanupPolicyRunner
    {
        /// <summary>返回删掉的张数（取消或没东西可删都是 0）</summary>
        public static int Run(IWin32Window owner)
        {
            using (var dlg = new CleanupPolicyDialog())
            {
                if (dlg.ShowDialog(owner) != DialogResult.OK) return 0;
                Config.HistoryMax = dlg.MaxCount;
                Config.HistoryMaxMB = dlg.MaxMB;
                Config.HistoryKeepDays = dlg.KeepDays;
                Config.ProtectTagged = dlg.ProtectTagged;
                Config.AutoPrune = dlg.AutoPrune;
                Config.PruneHours = dlg.PruneHours;
                Config.Save();

                var plan = Config.PrunePlan(out var bytes);
                if (plan.Count == 0)
                {
                    MessageBox.Show(owner, "按这套规则，现在没有需要清理的（0 张）。", "历史清理规则",
                                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return 0;
                }
                var msg = "按这套规则会删 " + plan.Count + " 张。\n\n" +
                          (Config.ProtectTagged ? "带标签的图已跳过，不会被删。" : "注意：当前没开「带标签保护」，带标签的图也可能被删。") +
                          "\n删掉之后不能恢复（原始备份还在的话另算），要真删吗？";
                if (MessageBox.Show(owner, msg, "历史清理规则", MessageBoxButtons.OKCancel,
                                    MessageBoxIcon.Warning) != DialogResult.OK) return 0;

                int n = Config.Prune();
                Config.LastPruneAt = DateTime.Now;
                Config.LastPruneCount = n;
                Config.Save();
                MessageBox.Show(owner, "已删 " + n + " 张。", "历史清理规则",
                                MessageBoxButtons.OK, MessageBoxIcon.Information);
                return n;
            }
        }
    }
}
