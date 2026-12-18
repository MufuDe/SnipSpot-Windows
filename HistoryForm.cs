using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace SnipSpot
{
    /// <summary>
    /// 截屏历史面板：托盘菜单里只能一条条看文字，这里给一整面能看能删的墙。
    /// 贴回 / 贴回原图 / 用原图替换 的实际动作交给 TrayContext（和托盘菜单走同一套代码）。
    /// </summary>
    public class HistoryForm : Form
    {
        readonly ComboBox filterBox = new ComboBox();
        readonly Label countLabel = new Label();
        readonly ListView list = new ListView();
        readonly ImageList thumbs = new ImageList { ImageSize = new Size(96, 64), ColorDepth = ColorDepth.Depth32Bit };
        readonly Label orphanLabel = new Label();
        readonly Button orphanButton = new Button();

        readonly Action<string> onPin;
        readonly Action<string> onPinOriginal;
        readonly Action<string> onReplaceOriginal;
        readonly Action onChanged;

        // 当前列表里每一项对应的文件路径
        readonly Dictionary<string, string> pathOf = new Dictionary<string, string>();

        public HistoryForm(Action<string> pin, Action<string> pinOriginal, Action<string> replaceOriginal, Action changed)
        {
            onPin = pin;
            onPinOriginal = pinOriginal;
            onReplaceOriginal = replaceOriginal;
            onChanged = changed;

            Text = "截屏历史";
            ClientSize = new Size(560, 600);
            MinimumSize = new Size(420, 340);
            StartPosition = FormStartPosition.CenterScreen;
            ShowInTaskbar = true;

            filterBox.DropDownStyle = ComboBoxStyle.DropDownList;
            filterBox.Items.AddRange(new object[] { "全部", "原图", "已标注" });
            filterBox.SelectedIndex = 0;
            filterBox.Location = new Point(16, 14);
            filterBox.Size = new Size(110, 24);
            filterBox.SelectedIndexChanged += (s, e) => Reload();
            Controls.Add(filterBox);

            countLabel.AutoSize = true;
            countLabel.Location = new Point(138, 18);
            countLabel.ForeColor = DarkUi.MutedFg;
            Controls.Add(countLabel);

            var btnFolder = new Button { Text = "打开文件夹", Location = new Point(392, 12), Size = new Size(110, 28) };
            btnFolder.Click += (s, e) => OpenPath(Config.HistoryDir);
            Controls.Add(btnFolder);

            list.View = View.LargeIcon;
            list.LargeImageList = thumbs;
            list.MultiSelect = false;
            list.BorderStyle = BorderStyle.FixedSingle;
            list.Location = new Point(16, 48);
            list.Size = new Size(528, 470);
            list.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
            list.ShowItemToolTips = true;
            list.DoubleClick += (s, e) => { if (SelectedPath() is string p) onPin?.Invoke(p); };
            list.MouseUp += List_MouseUp;
            list.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Delete && SelectedPath() is string p) DeleteOne(p);
            };
            Controls.Add(list);

            orphanLabel.AutoSize = true;
            orphanLabel.ForeColor = DarkUi.MutedFg;
            orphanLabel.Location = new Point(16, 572);
            orphanLabel.Anchor = AnchorStyles.Left | AnchorStyles.Bottom;
            Controls.Add(orphanLabel);

            orphanButton.Text = "清理孤立备份";
            orphanButton.Location = new Point(424, 566);
            orphanButton.Size = new Size(120, 26);
            orphanButton.Anchor = AnchorStyles.Right | AnchorStyles.Bottom;
            orphanButton.Click += (s, e) => CleanOrphans();
            Controls.Add(orphanButton);

            DarkUi.Apply(this);
            Load += (s, e) => Reload();
        }

        string SelectedPath()
        {
            if (list.SelectedItems.Count == 0) return null;
            var key = list.SelectedItems[0].Name;
            return pathOf.TryGetValue(key, out var p) ? p : null;
        }

        /// <summary>按当前筛选重排列表（缩略图每次重读，历史回写后不会显示旧图）</summary>
        public void Reload()
        {
            thumbs.Images.Clear();
            pathOf.Clear();
            list.Items.Clear();

            var all = new List<RecentItem>();
            foreach (var r in Enumerable.Reverse(Config.Recents))
                if (File.Exists(r.Path)) all.Add(r);

            int idx = filterBox.SelectedIndex;
            IEnumerable<RecentItem> shown = all;
            if (idx == 1) shown = all.Where(r => !r.Edited);
            else if (idx == 2) shown = all.Where(r => r.Edited);
            var list2 = shown.ToList();

            foreach (var r in list2)
            {
                string key = r.Path;
                try
                {
                    using (var fs = new FileStream(r.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    using (var src = new Bitmap(fs))
                    {
                        var thumb = new Bitmap(96, 64);
                        using (var g = Graphics.FromImage(thumb))
                        {
                            g.Clear(Color.White);
                            double k = Math.Min(96.0 / src.Width, 64.0 / src.Height);
                            int w = Math.Max(1, (int)Math.Round(src.Width * k));
                            int h = Math.Max(1, (int)Math.Round(src.Height * k));
                            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                            g.DrawImage(src, new Rectangle((96 - w) / 2, (64 - h) / 2, w, h));
                        }
                        thumbs.Images.Add(key, thumb);
                    }
                }
                catch (Exception)
                {
                    continue;   // 读不出来的图直接不进列表
                }
                var item = new ListViewItem
                {
                    Name = key,
                    Text = (r.Edited ? "✎ " : "") + Path.GetFileName(r.Path),
                    ImageKey = key,
                    ToolTipText = r.Path
                };
                list.Items.Add(item);
                pathOf[key] = r.Path;
            }

            countLabel.Text = list2.Count + " 条 · " + SizeText(all);
            RefreshOrphans();
        }

        static string SizeText(List<RecentItem> items)
        {
            long total = 0;
            foreach (var r in items)
            {
                try { total += new FileInfo(r.Path).Length; } catch (Exception) { }
            }
            double mb = total / 1024.0 / 1024.0;
            return mb < 0.1 ? "< 0.1 MB" : mb.ToString("0.0") + " MB";
        }

        void RefreshOrphans()
        {
            int n = Orphans().Count;
            orphanLabel.Text = n == 0 ? "没有孤立的原图备份" : "有 " + n + " 份原图备份找不到对应历史";
            orphanButton.Enabled = n > 0;
        }

        /// <summary>history\原始\ 里找不到对应历史的备份</summary>
        public static List<string> Orphans()
        {
            var list = new List<string>();
            try
            {
                if (!Directory.Exists(Config.OriginalsDir)) return list;
                foreach (var f in Directory.GetFiles(Config.OriginalsDir, "*.png"))
                {
                    if (!File.Exists(Path.Combine(Config.HistoryDir, Path.GetFileName(f)))) list.Add(f);
                }
            }
            catch (Exception) { }
            return list;
        }

        void CleanOrphans()
        {
            var list = Orphans();
            foreach (var f in list) { try { File.Delete(f); } catch (Exception) { } }
            CrashLog.Note("清理孤立原图备份 " + list.Count + " 份");
            RefreshOrphans();
            Reload();
        }

        void DeleteOne(string path)
        {
            try
            {
                if (File.Exists(path)) File.Delete(path);
                var backup = Path.Combine(Config.OriginalsDir, Path.GetFileName(path));
                if (File.Exists(backup)) File.Delete(backup);
                Config.Recents.RemoveAll(r => string.Equals(r.Path, path, StringComparison.OrdinalIgnoreCase));
                Config.Save();
                CrashLog.Note("面板删除历史 · " + Path.GetFileName(path));
                onChanged?.Invoke();
                Reload();
            }
            catch (Exception ex) { CrashLog.Report("删除历史", ex, true); }
        }

        void List_MouseUp(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Right) return;
            var hit = list.GetItemAt(e.X, e.Y);
            if (hit == null) return;
            hit.Selected = true;
            string path = pathOf.TryGetValue(hit.Name, out var p) ? p : null;
            if (path == null) return;

            var backup = Path.Combine(Config.OriginalsDir, Path.GetFileName(path));
            var menu = new ContextMenuStrip();
            menu.Items.Add("贴回屏幕", null, (s2, e2) => onPin?.Invoke(path));
            if (File.Exists(backup))
            {
                menu.Items.Add("贴回原图（未标注）", null, (s2, e2) => onPinOriginal?.Invoke(path));
                menu.Items.Add("用原图替换这条历史（去掉标注）", null, (s2, e2) =>
                {
                    onReplaceOriginal?.Invoke(path);
                    Reload();
                });
            }
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("在资源管理器中显示", null, (s2, e2) =>
            {
                try
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                        "explorer.exe", "/select,\"" + path + "\"") { UseShellExecute = true });
                }
                catch (Exception) { }
            });
            menu.Items.Add("删除这条", null, (s2, e2) => DeleteOne(path));
            menu.Show(list, e.Location);
        }

        static void OpenPath(string dir)
        {
            try
            {
                Directory.CreateDirectory(dir);
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", "\"" + dir + "\"")
                { UseShellExecute = true });
            }
            catch (Exception) { }
        }
    }
}