using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Drawing.Imaging;
using System.Drawing.Drawing2D;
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
        readonly TextBox searchBox = new TextBox();
        readonly Panel searchHost = new Panel();
        readonly Button searchRecentBtn = new Button();
        readonly System.Windows.Forms.Timer searchDebounce = new System.Windows.Forms.Timer { Interval = 900 };
        bool refreshing;
        readonly Label countLabel = new Label();
        readonly Label emptyLabel = new Label();
        readonly ComboBox sortBox = new ComboBox();
        readonly Button tagFilterBtn = new Button();
        readonly Button tagManageBtn = new Button();
        readonly List<string> tagOptionList = new List<string>();
        /// <summary>标签筛选（多个取交集，同时带这几个标签才留下）</summary>
        HashSet<string> tagFilters = new HashSet<string>(Config.HistoryTags);
        readonly ListView list = new ListView();
        readonly ImageList thumbs = new ImageList { ImageSize = new Size(96, 84), ColorDepth = ColorDepth.Depth32Bit };
        readonly Label orphanLabel = new Label();
        readonly Button orphanButton = new Button();
        readonly Button policyButton = new Button();
        readonly Button dayJumpBtn = new Button();
        readonly Dictionary<string, ListViewGroup> dayGroupOf = new Dictionary<string, ListViewGroup>();
        bool restoreScrollPending = true;

        readonly Action<string> onPin;
        readonly Action<string> onPinOriginal;
        readonly Action<string> onReplaceOriginal;
        readonly Action onChanged;

        // 当前列表里每一项对应的文件路径
        readonly Dictionary<string, string> pathOf = new Dictionary<string, string>();

        /// <summary>自绘一行要用的东西（文件名 / 是否已标注 / 标签）</summary>
        sealed class RowMeta
        {
            public string Name;
            public bool Edited;
            public string[] Tags;
        }
        readonly Dictionary<string, RowMeta> rowOf = new Dictionary<string, RowMeta>();
        static readonly Font RowNameFont = new Font("Microsoft YaHei UI", 9f);
        static readonly Font RowChipFont = new Font("Microsoft YaHei UI", 8f);
        // 历史面板整体是深色的，列表也跟着走：底色 FieldBg，选中铺一层蓝，文字用浅色
        static readonly Color RowBg = DarkUi.FieldBg;
        static readonly Color RowSelBg = Color.FromArgb(37, 73, 112);
        static readonly Color RowSelEdge = Color.FromArgb(88, 122, 176);
        static readonly Color RowText = Color.FromArgb(226, 228, 234);
        static readonly Color RowEditText = Color.FromArgb(243, 190, 95);
        static readonly Color RowShotEdge = Color.FromArgb(70, 72, 80);

        public HistoryForm(Action<string> pin, Action<string> pinOriginal, Action<string> replaceOriginal, Action changed)
        {
            onPin = pin;
            onPinOriginal = pinOriginal;
            onReplaceOriginal = replaceOriginal;
            onChanged = changed;

            Text = "截屏历史";
            ClientSize = new Size(620, 620);
            MinimumSize = new Size(420, 340);
            StartPosition = FormStartPosition.CenterScreen;
            ShowInTaskbar = true;

            filterBox.DropDownStyle = ComboBoxStyle.DropDownList;
            filterBox.Items.AddRange(new object[] { "全部", "原图", "已标注" });
            filterBox.SelectedIndex = Math.Max(0, Math.Min(2, Config.HistoryFilter));
            filterBox.Location = new Point(16, 14);
            filterBox.Size = new Size(110, 24);
            filterBox.SelectedIndexChanged += (s, e) =>
            {
                if (refreshing) return;
                Config.HistoryFilter = filterBox.SelectedIndex;
                Config.Save();
                Reload();
            };
            Controls.Add(filterBox);

            searchBox.Location = new Point(136, 14);
            searchBox.Size = new Size(160, 24);
            searchBox.Text = Config.HistorySearch ?? "";
            searchBox.TextChanged += (s, e) =>
            {
                Config.HistorySearch = searchBox.Text;
                Config.Save();
                Reload();
                searchDebounce.Stop();
                searchDebounce.Start();
            };
            // Esc 一键清空
            searchBox.KeyDown += (s2, e2) =>
            {
                if (e2.KeyCode == Keys.Escape && searchBox.Text.Length > 0)
                {
                    searchBox.Text = "";
                    e2.SuppressKeyPress = true;
                    e2.Handled = true;
                }
            };
            searchDebounce.Tick += (s2, e2) =>
            {
                searchDebounce.Stop();
                Config.NoteSearch(searchBox.Text);
                Config.Save();
            };
            searchHost.Location = searchBox.Location;
            searchHost.Size = new Size(searchBox.Width, 24);
            searchHost.BackColor = DarkUi.FieldBg;
            searchBox.BorderStyle = BorderStyle.None;
            searchBox.BackColor = DarkUi.FieldBg;
            searchBox.ForeColor = DarkUi.TextFg;
            searchBox.Location = new Point(8, 4);
            searchBox.Size = new Size(searchHost.Width - 14 - 18, 17);

            searchRecentBtn.Text = "\u25BE";
            searchRecentBtn.Location = new Point(searchHost.Width - 19, 2);
            searchRecentBtn.Size = new Size(17, 20);
            searchRecentBtn.FlatStyle = FlatStyle.Flat;
            searchRecentBtn.FlatAppearance.BorderSize = 0;
            searchRecentBtn.BackColor = DarkUi.FieldBg;
            searchRecentBtn.ForeColor = DarkUi.MutedFg;
            searchRecentBtn.TabStop = false;
            searchRecentBtn.Cursor = Cursors.Hand;
            searchRecentBtn.Click += (s2, e2) => ShowRecentSearches();
            searchHost.Controls.Add(searchRecentBtn);
            searchHost.Controls.Add(searchBox);
            Controls.Add(searchHost);
            Round(searchHost, 6);

            countLabel.AutoSize = true;
            countLabel.Location = new Point(306, 18);
            countLabel.ForeColor = DarkUi.MutedFg;
            Controls.Add(countLabel);

            var btnFolder = new Button { Text = "打开文件夹", Location = new Point(492, 12), Size = new Size(110, 28) };
            btnFolder.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            btnFolder.Click += (s, e) => OpenPath(Config.HistoryDir);
            Controls.Add(btnFolder);

            list.View = View.LargeIcon;
            list.LargeImageList = thumbs;
            list.MultiSelect = true;
            list.BorderStyle = BorderStyle.FixedSingle;
            tagFilterBtn.Text = "标签：全部";
            tagFilterBtn.TextAlign = ContentAlignment.MiddleLeft;
            tagFilterBtn.Location = new Point(16, 44);
            tagFilterBtn.Size = new Size(180, 24);
            tagFilterBtn.FlatStyle = FlatStyle.Flat;
            tagFilterBtn.Click += (s2, e2) => ShowTagPicker();
            Controls.Add(tagFilterBtn);
            tagManageBtn.Text = "管理…";
            tagManageBtn.Location = new Point(202, 44);
            tagManageBtn.Size = new Size(64, 24);
            tagManageBtn.FlatStyle = FlatStyle.Flat;
            tagManageBtn.Click += (s2, e2) => ManageTags();
            Controls.Add(tagManageBtn);

            dayJumpBtn.Text = "跳到日期…";
            dayJumpBtn.Location = new Point(274, 44);
            dayJumpBtn.Size = new Size(110, 24);
            dayJumpBtn.FlatStyle = FlatStyle.Flat;
            dayJumpBtn.Enabled = false;
            dayJumpBtn.Click += (s2, e2) => ShowDayJump();
            Controls.Add(dayJumpBtn);

            list.ShowGroups = true;
            list.Location = new Point(16, 74);
            list.Size = new Size(588, 464);
            list.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
            list.ShowItemToolTips = true;
            list.OwnerDraw = true;
            list.DrawItem += List_DrawItem;
            list.Font = RowNameFont;
            list.BackColor = RowBg;
            list.ForeColor = DarkUi.TextFg;
            list.HandleCreated += (s2, e2) => Native.DarkenWindow(list.Handle);
            list.DoubleClick += (s, e) => { if (SelectedPath() is string p) onPin?.Invoke(p); };
            list.MouseUp += List_MouseUp;
            list.MouseMove += List_MouseMove;
            list.MouseWheel += (s2, e2) =>
            {
                hoverMutedUntil = DateTime.UtcNow.AddMilliseconds(350);
                HidePreview();
            };
            list.ItemSelectionChanged += (s2, e2) => UpdateCountLabel();
            list.MouseLeave += (s2, e2) => HidePreview();
            list.AllowDrop = true;
            list.ItemDrag += List_ItemDrag;
            list.DragEnter += List_DragEnter;
            list.DragDrop += List_DragDrop;
            list.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Delete) DeleteSelected();
                if (e.Control && e.KeyCode == Keys.I) { InvertSelection(); e.Handled = true; }
                if (e.Control && e.KeyCode == Keys.O)
                {
                    try { Process.Start(new ProcessStartInfo("explorer.exe", "\"" + Config.HistoryDir + "\"") { UseShellExecute = true }); }
                    catch (Exception) { }
                    e.Handled = true;
                }
            };
            Controls.Add(list);

            emptyLabel.AutoSize = false;
            emptyLabel.TextAlign = ContentAlignment.MiddleCenter;
            emptyLabel.ForeColor = DarkUi.MutedFg;
            emptyLabel.BackColor = Color.Transparent;
            emptyLabel.Location = new Point(16, 48);
            emptyLabel.Size = new Size(588, 490);
            emptyLabel.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
            emptyLabel.Visible = false;
            Controls.Add(emptyLabel);
            emptyLabel.BringToFront();

            sortBox.DropDownStyle = ComboBoxStyle.DropDownList;
            sortBox.Items.AddRange(new object[] { "时间 新→旧", "时间 旧→新", "大小 大→小", "大小 小→大", "名称" });
            sortBox.SelectedIndex = Math.Max(0, Math.Min(4, Config.HistorySort));
            sortBox.Location = new Point(16, 586);
            sortBox.Size = new Size(130, 24);
            sortBox.Anchor = AnchorStyles.Left | AnchorStyles.Bottom;
            sortBox.SelectedIndexChanged += (s2, e2) =>
            {
                if (refreshing) return;
                Config.HistorySort = sortBox.SelectedIndex;
                Config.Save();
                Reload();
            };
            Controls.Add(sortBox);

            orphanLabel.AutoSize = true;
            orphanLabel.ForeColor = DarkUi.MutedFg;
            orphanLabel.Location = new Point(160, 592);
            orphanLabel.Anchor = AnchorStyles.Left | AnchorStyles.Bottom;
            Controls.Add(orphanLabel);

            orphanButton.Text = "清理孤立备份";
            orphanButton.Location = new Point(484, 586);
            orphanButton.Size = new Size(120, 26);
            orphanButton.Anchor = AnchorStyles.Right | AnchorStyles.Bottom;
            orphanButton.Click += (s, e) => CleanOrphans();
            Controls.Add(orphanButton);

            policyButton.Text = "清理规则…";
            policyButton.Location = new Point(364, 586);
            policyButton.Size = new Size(110, 26);
            policyButton.Anchor = AnchorStyles.Right | AnchorStyles.Bottom;
            policyButton.FlatStyle = FlatStyle.Flat;
            policyButton.Click += (s, e) => CleanupPolicy();
            Controls.Add(policyButton);

            // 关窗前记住最上面那条，下次打开接着看
            FormClosing += (s, e) =>
            {
                try
                {
                    var top = list.TopItem;
                    if (top != null && pathOf.TryGetValue(top.Name, out var p))
                    {
                        Config.HistoryScrollTop = p;
                        Config.Save();
                    }
                }
                catch (Exception) { }
            };

            SetupPreview();
            DarkUi.Apply(this);
            StyleTopBar();
            Load += (s, e) => Reload();
        }

        /// <summary>顶栏那排控件收边：统一成「实心深灰块 + 圆角 + 无边框」，跟深色列表一个色系</summary>
        void StyleTopBar()
        {
            Native.SetCue(searchBox.Handle, "搜文件名 / #标签 / 1920x1080");

            // DarkUi.Apply 会把 TextBox 的边框又刷回 FixedSingle，这里盖回来
            searchBox.BorderStyle = BorderStyle.None;
            searchBox.BackColor = DarkUi.FieldBg;
            searchBox.ForeColor = DarkUi.TextFg;

            // 两个下拉：FlatStyle.Flat + 深色底（下拉箭头还是系统的，别用 Region 切，切了会啃掉箭头）
            foreach (var cb in new[] { filterBox, sortBox })
            {
                cb.FlatStyle = FlatStyle.Flat;
                cb.BackColor = DarkUi.FieldBg;
                cb.ForeColor = DarkUi.TextFg;
            }

            searchRecentBtn.BackColor = DarkUi.FieldBg;
            searchRecentBtn.ForeColor = DarkUi.MutedFg;
            searchRecentBtn.FlatAppearance.BorderSize = 0;
            searchRecentBtn.FlatStyle = FlatStyle.Flat;

            // 顶部三个按钮：跟下拉同色、无边框、圆角
            foreach (var b in new[] { tagFilterBtn, tagManageBtn, dayJumpBtn })
            {
                if (b == null) continue;
                b.FlatStyle = FlatStyle.Flat;
                b.FlatAppearance.BorderSize = 0;
                b.BackColor = DarkUi.FieldBg;
                b.ForeColor = DarkUi.LabelFg;
                b.Cursor = Cursors.Hand;
                Round(b, 6);
            }
        }

        /// <summary>搜索框右边那个 ▾：列出最近 5 条搜索词</summary>
        void ShowRecentSearches()
        {
            var menu = new ContextMenuStrip { ShowImageMargin = false };
            if (Config.RecentSearches.Count == 0)
            {
                menu.Items.Add(new ToolStripMenuItem("还没有搜索记录") { Enabled = false });
            }
            else
            {
                foreach (var t in Config.RecentSearches)
                {
                    var cap = t;
                    menu.Items.Add(cap, null, (s2, e2) =>
                    {
                        searchBox.Text = cap;
                        searchBox.Focus();
                        searchBox.SelectionStart = searchBox.TextLength;
                    });
                }
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add("清空记录", null, (s2, e2) =>
                {
                    Config.RecentSearches.Clear();
                    Config.Save();
                });
            }
            menu.Show(searchRecentBtn, new Point(0, searchRecentBtn.Height));
        }

        /// <summary>把控件裁成圆角（WinForms 没有圆角属性，只能给 Region）</summary>
        static void Round(Control c, int r)
        {
            void apply()
            {
                if (c.Width <= 2 * r || c.Height <= 2 * r) return;
                using (var path = new GraphicsPath())
                {
                    int d = r * 2;
                    path.AddArc(0, 0, d, d, 180, 90);
                    path.AddArc(c.Width - d, 0, d, d, 270, 90);
                    path.AddArc(c.Width - d, c.Height - d, d, d, 0, 90);
                    path.AddArc(0, c.Height - d, d, d, 90, 90);
                    path.CloseFigure();
                    var old = c.Region;
                    c.Region = new Region(path);
                    old?.Dispose();
                }
            }
            apply();
            c.SizeChanged += (s2, e2) => apply();
        }

        /// <summary>改清理规则：先按新规则算预览，确认后才真删</summary>
        void CleanupPolicy()
        {
            int n = CleanupPolicyRunner.Run(this);
            if (n >= 0)
            {
                onChanged?.Invoke();
                Reload();
            }
        }

        static string DayKeyOf(string path)
        {
            DateTime t;
            try { t = File.GetLastWriteTime(path); } catch (Exception) { t = DateTime.Now; }
            return t.ToString("yyyy-MM-dd");
        }

        static string DayTitleOf(string path)
        {
            DateTime t;
            try { t = File.GetLastWriteTime(path); } catch (Exception) { t = DateTime.Now; }
            return DayTitleOf(t);
        }

        static string DayTitleOf(DateTime t)
        {
            var d = t.Date;
            if (d == DateTime.Today) return "今天 · " + d.ToString("MM-dd ddd");
            if (d == DateTime.Today.AddDays(-1)) return "昨天 · " + d.ToString("MM-dd ddd");
            return d.Year == DateTime.Today.Year ? d.ToString("MM-dd ddd") : d.ToString("yyyy-MM-dd ddd");
        }

        static string DayTitleOf2(string key)
        {
            return DateTime.TryParse(key, out var t) ? DayTitleOf(t) : key;
        }

        /// <summary>点了「跳到日期…」：弹出当天列表，选一个就滚到那天的第一张</summary>
        void ShowDayJump()
        {
            if (dayGroupOf.Count == 0) return;
            var menu = new ContextMenuStrip();
            foreach (ListViewGroup g in list.Groups)
            {
                var it = new ToolStripMenuItem(g.Header ?? g.Name);
                var target = g;
                it.Click += (s, e) =>
                {
                    var first = list.Items.Cast<ListViewItem>().FirstOrDefault(i => i.Group == target);
                    if (first != null)
                    {
                        first.Selected = true;
                        first.Focused = true;
                        list.EnsureVisible(first.Index);
                        // EnsureVisible 只是"露出来"，再往上顶一把，让组头也进来
                        if (list.TopItem != null)
                        {
                            int back = Math.Max(0, first.Index - 1);
                            list.EnsureVisible(back);
                        }
                    }
                };
                menu.Items.Add(it);
            }
            menu.Show(dayJumpBtn, new Point(0, dayJumpBtn.Height));
        }

        /// <summary>把上次停的地方还原（只在刚打开时做一次）</summary>
        void RestoreScrollTop()
        {
            if (!restoreScrollPending) return;
            restoreScrollPending = false;
            if (string.IsNullOrEmpty(Config.HistoryScrollTop)) return;
            var hit = list.Items.Cast<ListViewItem>()
                          .FirstOrDefault(i => pathOf.TryGetValue(i.Name, out var p)
                                               && string.Equals(p, Config.HistoryScrollTop, StringComparison.OrdinalIgnoreCase));
            if (hit != null) list.EnsureVisible(hit.Index);
        }

        string SelectedPath()
        {
            if (list.SelectedItems.Count == 0) return null;
            var key = list.SelectedItems[0].Name;
            return pathOf.TryGetValue(key, out var p) ? p : null;
        }

        /// <summary>按当前筛选重排列表（缩略图每次重读，历史回写后不会显示旧图）</summary>
        // ---- 悬停预览：停在某张上 0.8 秒弹大图，最大不超过屏幕 70% ----
        readonly Form previewForm = new Form();
        readonly PictureBox previewBox = new PictureBox();
        readonly System.Windows.Forms.Timer previewTimer = new System.Windows.Forms.Timer { Interval = 800 };
        string previewPath;

        void SetupPreview()
        {
            previewForm.FormBorderStyle = FormBorderStyle.None;
            previewForm.StartPosition = FormStartPosition.Manual;
            previewForm.ShowInTaskbar = false;
            previewForm.TopMost = true;
            previewForm.BackColor = Color.Black;
            previewBox.SizeMode = PictureBoxSizeMode.Zoom;
            previewBox.Dock = DockStyle.Fill;
            previewBox.BackColor = Color.Black;
            previewForm.Controls.Add(previewBox);
            previewTimer.Tick += (s, e) => { previewTimer.Stop(); ShowPreview(previewPath); };
        }

        DateTime hoverMutedUntil = DateTime.MinValue;

        void List_MouseMove(object sender, MouseEventArgs e)
        {
            if (DateTime.UtcNow < hoverMutedUntil) { HidePreview(); return; }
            var hit = list.GetItemAt(e.X, e.Y);
            var path = hit == null ? null : (pathOf.TryGetValue(hit.Name, out var p) ? p : null);
            if (path == previewPath) return;
            previewPath = path;
            previewTimer.Stop();
            HidePreview();
            if (path != null) previewTimer.Start();
        }

        void ShowPreview(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;
            try
            {
                var img = Image.FromFile(path);
                var scr = Screen.FromControl(this).WorkingArea;
                double maxW = scr.Width * 0.7, maxH = scr.Height * 0.7;
                double k = Math.Min(1.0, Math.Min(maxW / img.Width, maxH / img.Height));
                int w = Math.Max(80, (int)(img.Width * k)), h = Math.Max(60, (int)(img.Height * k));
                previewBox.Image = img;
                var pos = Cursor.Position;
                int x = pos.X + 22, y = pos.Y - h - 22;
                if (x + w > scr.Right) x = pos.X - w - 22;
                if (y < scr.Top) y = pos.Y + 22;
                previewForm.Bounds = new Rectangle(x, y, w, h);
                previewForm.Show();
                previewForm.BringToFront();
            }
            catch (Exception ex) { CrashLog.Report("预览截屏", ex, false); }
        }

        void HidePreview()
        {
            previewTimer.Stop();
            if (!previewForm.Visible) return;
            previewForm.Hide();
            var old = previewBox.Image;
            previewBox.Image = null;
            old?.Dispose();
        }

        /// <summary>外部指定排序（托盘「按大小排」走这里）</summary>
        public void SetSort(int index)
        {
            Config.HistorySort = Math.Max(0, Math.Min(4, index));
            Config.Save();
            sortBox.SelectedIndex = Config.HistorySort;
            Reload();
        }

        public void Reload()
        {
            thumbs.Images.Clear();
            pathOf.Clear();
            rowOf.Clear();
            list.Items.Clear();

            var all = new List<RecentItem>();
            foreach (var r in Enumerable.Reverse(Config.Recents))
                if (File.Exists(r.Path)) all.Add(r);

            // 顶栏筛选带数字：全部 49 / 原图 49 / 已标注 0
            int editedCount = all.Count(r => r.Edited);
            UpdateFilterLabels(new[] {
                "全部 " + all.Count,
                "原图 " + (all.Count - editedCount),
                "已标注 " + editedCount
            });

            int idx = filterBox.SelectedIndex;
            IEnumerable<RecentItem> shown = all;
            if (idx == 1) shown = all.Where(r => !r.Edited);
            else if (idx == 2) shown = all.Where(r => r.Edited);

            // 搜索：#标签 / 1920x1080 / 普通词（文件名、日期）；空格拆词，全部命中才留下
            var q = searchBox.Text.Trim();
            if (q.Length > 0)
            {
                var tokens = q.Split(new[] { ' ', '\t', '\u3000' }, StringSplitOptions.RemoveEmptyEntries);
                if (tokens.Length > 0)
                    shown = shown.Where(r => tokens.All(t => MatchesQuery(r, t)));
            }
            if (tagFilters.Count > 0)
            {
                var need = new HashSet<string>(tagFilters);
                shown = shown.Where(r =>
                {
                    var set = new HashSet<string>((r.Tags ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                                                  .Select(t => t.Trim()).Where(t => t.Length > 0));
                    return need.IsSubsetOf(set);
                });
            }
            var list2 = shown.ToList();
            switch (Config.HistorySort)
            {
                case 1:
                    list2 = list2.OrderBy(r => { try { return File.GetLastWriteTime(r.Path); } catch { return DateTime.MinValue; } }).ToList();
                    break;
                case 2:
                    list2 = list2.OrderByDescending(r => { try { return new FileInfo(r.Path).Length; } catch { return 0L; } }).ToList();
                    break;
                case 3:
                    list2 = list2.OrderBy(r => { try { return new FileInfo(r.Path).Length; } catch { return 0L; } }).ToList();
                    break;
                case 4:
                    list2 = list2.OrderBy(r => Path.GetFileName(r.Path), StringComparer.CurrentCultureIgnoreCase).ToList();
                    break;
                default:
                    list2 = list2.OrderByDescending(r => { try { return File.GetLastWriteTime(r.Path); } catch { return DateTime.MinValue; } }).ToList();
                    break;
            }
            var selectedPaths = new HashSet<string>(
                list.SelectedItems.Cast<ListViewItem>()
                    .Select(i => pathOf.TryGetValue(i.Name, out var p) ? p : null)
                    .Where(p => p != null));

            // 按天分组：同一天一个组头，标题写「今天 · 12-18 周五   7 张 · 7.4 MB」
            list.Groups.Clear();
            dayGroupOf.Clear();
            var dayStat = new Dictionary<string, (int count, long bytes)>();
            foreach (var r in list2)
            {
                var dk = DayKeyOf(r.Path);
                var cur = dayStat.TryGetValue(dk, out var e) ? e : (0, 0L);
                cur.Item1 += 1;
                try { cur.Item2 += new FileInfo(r.Path).Length; } catch (Exception) { }
                dayStat[dk] = cur;
                if (!dayGroupOf.ContainsKey(dk))
                {
                    var head = new ListViewGroup(dk, DayTitleOf(r.Path) + "   " + cur.Item1 + " 张");
                    dayGroupOf[dk] = head;
                    list.Groups.Add(head);
                }
            }
            // 组头文字等统计齐了再回填（先建组占位，保证顺序跟列表一致）
            foreach (var kv in dayGroupOf)
            {
                var st = dayStat.TryGetValue(kv.Key, out var e2) ? e2 : (0, 0L);
                kv.Value.Header = DayTitleOf2(kv.Key) + "   " + st.Item1 + " 张 · " + KBText(st.Item2);
            }

            foreach (var r in list2)
            {
                string key = r.Path;
                try
                {
                    using (var fs = new FileStream(r.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    using (var src = new Bitmap(fs))
                    {
                        var thumb = new Bitmap(96, 84);
                        using (var g = Graphics.FromImage(thumb))
                        {
                            g.Clear(Color.Transparent);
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
                    Text = (r.Edited ? "✎ " : "") + Path.GetFileName(r.Path) + TagSuffix(r.Tags),
                    ImageKey = key,
                    ToolTipText = r.Path
                };
                if (dayGroupOf.TryGetValue(DayKeyOf(r.Path), out var dg)) item.Group = dg;
                list.Items.Add(item);
                pathOf[key] = r.Path;
                rowOf[key] = new RowMeta
                {
                    Name = Path.GetFileName(r.Path),
                    Edited = r.Edited,
                    Tags = (r.Tags ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                                         .Select(t => t.Trim()).Where(t => t.Length > 0).ToArray()
                };
                if (selectedPaths.Contains(r.Path)) item.Selected = true;
            }

            RefreshTagBox(all);
            dayJumpBtn.Enabled = dayGroupOf.Count > 0;
            RestoreScrollTop();
            totalAll = all;
            baseCountText = list2.Count + " 条 · " + SizeText(all);
            UpdateCountLabel();

            // 命中 0 条时给一句人话，别让人以为历史丢了
            bool filtered = q.Length > 0 || idx != 0;
            if (list2.Count == 0)
            {
                string head = q.Length > 0 ? "没有匹配的截屏"
                    : (idx == 1 ? "这里没有未标注的原图" : (idx == 2 ? "还没有标注过的截屏" : "这里还没有截屏"));
                emptyLabel.Text = head + (filtered
                    ? (q.Length > 0 ? "\n换个词试试，或者清掉搜索条件" : "\n换个筛选，或者切回「全部」")
                    : "");
            }
            emptyLabel.Visible = list2.Count == 0;
            RefreshOrphans();
        }

        /// <summary>标签下拉：所有出现过的标签 + 「全部标签」；正在筛的标签没了也留着（标「已无」）</summary>
        void RefreshTagBox(List<RecentItem> all)
        {
            var tags = all.SelectMany(r => (r.Tags ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                          .Select(t => t.Trim()).Where(t => t.Length > 0).Distinct().OrderBy(t => t).ToList();
            tagOptionList.Clear();
            tagOptionList.AddRange(tags);
            foreach (var t in tagFilters) if (!tags.Contains(t)) tagOptionList.Add(t);
            tagFilterBtn.Enabled = tagOptionList.Count > 0;
            RefreshTagButtonText();
        }

        void RefreshTagButtonText()
        {
            if (tagFilters.Count == 0)
            {
                tagFilterBtn.Text = tagOptionList.Count == 0 ? "标签：还没有" : "标签：全部";
                tagFilterBtn.ForeColor = DarkUi.MutedFg;
                return;
            }
            var names = tagFilters.OrderBy(t => t).ToList();
            string txt = "标签：" + string.Join(" ∩ ", names.Take(2));
            if (names.Count > 2) txt += "  +" + (names.Count - 2);
            tagFilterBtn.Text = txt;
            tagFilterBtn.ForeColor = DarkUi.Accent;
        }

        /// <summary>「＋ 标签」式勾选菜单：勾上 = 加进筛选（取交集）</summary>
        void ShowTagPicker()
        {
            var menu = new ContextMenuStrip();
            if (tagOptionList.Count == 0)
            {
                menu.Items.Add(new ToolStripMenuItem("还没有标签") { Enabled = false });
            }
            foreach (var t in tagOptionList)
            {
                string tt = t;
                var it = new ToolStripMenuItem(tt) { CheckOnClick = false, Checked = tagFilters.Contains(tt) };
                it.Image = TagColors.Dot(tt);
                it.Click += (s2, e2) =>
                {
                    if (!tagFilters.Remove(tt)) tagFilters.Add(tt);
                    Config.HistoryTags = tagFilters.OrderBy(x => x).ToList();
                    Config.Save();
                    Reload();
                };
                menu.Items.Add(it);
            }
            if (tagFilters.Count > 0)
            {
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add("清空标签筛选", null, (s2, e2) =>
                {
                    tagFilters.Clear();
                    Config.HistoryTags = new List<string>();
                    Config.Save();
                    Reload();
                });
            }
            menu.Show(tagFilterBtn, new Point(0, tagFilterBtn.Height));
        }

        List<RecentItem> totalAll = new List<RecentItem>();
        string baseCountText = "";

        /// <summary>底栏：多选时补「已选 N 条 · 共 X · 最早→最新」</summary>
        /// <summary>自绘一行：缩略图 + 彩色标签块 + 文件名（ListView 的 LargeIcon 不支持局部着色，只能自己画）</summary>
        void List_DrawItem(object sender, DrawListViewItemEventArgs e)
        {
            try
            {
                if (e.Item == null) { e.DrawDefault = true; return; }
                var b = e.Bounds;
                if (b.Width <= 8 || b.Height <= 8) { e.DrawDefault = true; return; }
                RowMeta meta;
                if (!rowOf.TryGetValue(e.Item.Name, out meta)) { e.DrawDefault = true; return; }

                var g = e.Graphics;
                bool sel = e.Item.Selected;
                using (var back = new SolidBrush(sel ? RowSelBg : RowBg))
                    g.FillRectangle(back, b);
                if (sel)
                    using (var pen = new Pen(RowSelEdge))
                        g.DrawRectangle(pen, b.X, b.Y, b.Width - 1, b.Height - 1);

                // 缩略图（图本身就画在 96×84 的上半截，下半截留白给标签块）
                const int iw = 96, ih = 84, shot = 64;
                int ix = b.X + Math.Max(0, (b.Width - iw) / 2);
                int iy = b.Y + 3;
                if (thumbs.Images.ContainsKey(e.Item.Name))
                {
                    var img = thumbs.Images[e.Item.Name];
                    g.DrawImage(img, new Rectangle(ix, iy, iw, ih));
                }
                using (var edge = new Pen(RowShotEdge))
                    g.DrawRectangle(edge, ix, iy, iw - 1, shot - 1);

                // 彩色标签块：左对齐排在缩略图下方那条空行里，放不下就省略成「+N」
                int cx = ix;
                int right = b.X + b.Width - 4;
                int cy = iy + shot + 4;
                int chipH = 16;
                int rest = 0;
                foreach (var tag in meta.Tags)
                {
                    var sz = TextRenderer.MeasureText(tag, RowChipFont, new Size(int.MaxValue, chipH),
                        TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
                    int cw = Math.Min(sz.Width + 12, Math.Max(20, right - cx));
                    if (cw < sz.Width + 12) { rest++; continue; }
                    if (cx + cw > right) { rest++; continue; }
                    DrawChip(g, new Rectangle(cx, cy, cw, chipH), tag, TagColors.ColorFor(tag));
                    cx += cw + 4;
                }
                if (rest > 0)
                {
                    var more = "+" + rest;
                    var sz = TextRenderer.MeasureText(more, RowChipFont, new Size(int.MaxValue, chipH),
                        TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
                    int cw = Math.Min(sz.Width + 12, Math.Max(18, right - cx));
                    if (cw >= 18)
                    {
                        using (var back = new SolidBrush(Color.FromArgb(26, 235, 235, 240)))
                            FillRound(g, new Rectangle(cx, cy, cw, chipH), 8, back);
                        TextRenderer.DrawText(g, more, RowChipFont, new Rectangle(cx, cy, cw, chipH),
                            DarkUi.MutedFg,
                            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine
                            | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
                    }
                }

                // 文件名：已标注过的用另一种颜色 + ✎ 前缀，跟 mac 那边一致
                int fy = iy + ih + 2;
                if (fy + 16 <= b.Y + b.Height)
                {
                    string title = (meta.Edited ? "✎ " : "") + meta.Name;
                    TextRenderer.DrawText(g, title, RowNameFont,
                        new Rectangle(b.X + 2, fy, b.Width - 4, 18),
                        meta.Edited ? RowEditText : RowText,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine
                        | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                }
                e.DrawDefault = false;
            }
            catch (Exception)
            {
                e.DrawDefault = true;
            }
        }

        /// <summary>一个标签小色块：同色底 26% + 提亮后的同色字（深色底上 16% 会糊掉）</summary>
        static void DrawChip(Graphics g, Rectangle r, string tag, Color tint)
        {
            using (var back = new SolidBrush(Color.FromArgb(66, tint)))
                FillRound(g, r, 8, back);
            TextRenderer.DrawText(g, tag, RowChipFont, r, Lighten(tint, 0.45),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine
                | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
        }

        /// <summary>往白色方向提亮，深色背景上彩色小字要亮一点才立得住</summary>
        static Color Lighten(Color c, double f)
        {
            f = Math.Max(0, Math.Min(1, f));
            return Color.FromArgb(c.A,
                (int)Math.Round(c.R + (255 - c.R) * f),
                (int)Math.Round(c.G + (255 - c.G) * f),
                (int)Math.Round(c.B + (255 - c.B) * f));
        }

        static void FillRound(Graphics g, Rectangle r, int radius, Brush brush)
        {
            using (var path = new GraphicsPath())
            {
                int d = radius * 2;
                d = Math.Min(d, Math.Min(r.Width, r.Height));
                if (d <= 2) { g.FillRectangle(brush, r); return; }
                path.AddArc(r.X, r.Y, d, d, 180, 90);
                path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
                path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
                path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
                path.CloseFigure();
                g.FillPath(brush, path);
            }
        }

        void UpdateCountLabel()
        {
            var sel = SelectedPaths();
            if (sel.Count <= 1)
            {
                countLabel.Text = baseCountText;
                return;
            }
            long bytes = 0;
            DateTime lo = DateTime.MaxValue, hi = DateTime.MinValue;
            foreach (var p in sel)
            {
                try
                {
                    var fi = new FileInfo(p);
                    bytes += fi.Length;
                    if (fi.LastWriteTime < lo) lo = fi.LastWriteTime;
                    if (fi.LastWriteTime > hi) hi = fi.LastWriteTime;
                }
                catch (Exception) { }
            }
            countLabel.Text = baseCountText + "   ·   已选 " + sel.Count + " 条 · 共 " + KBText(bytes)
                + (hi > lo || hi != DateTime.MinValue
                    ? "   ·   " + lo.ToString("MM-dd HH:mm") + " → " + hi.ToString("MM-dd HH:mm")
                    : "");
        }

        static string KBText(long bytes)
        {
            if (bytes < 1024) return bytes + " B";
            if (bytes < 1024 * 1024) return (bytes / 1024.0).ToString("0.#") + " KB";
            return (bytes / 1024.0 / 1024.0).ToString("0.#") + " MB";
        }

        /// <summary>更新下拉框文字（带计数）。改 Items 会触发 SelectedIndexChanged，用 refreshing 挡掉重入</summary>
        void UpdateFilterLabels(string[] labels)
        {
            refreshing = true;
            int keep = Math.Max(0, filterBox.SelectedIndex);
            filterBox.Items.Clear();
            filterBox.Items.AddRange(labels);
            filterBox.SelectedIndex = keep;
            refreshing = false;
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

        /// <summary>列表项文字尾巴：最多两个标签，多的折成 +N</summary>
        static string TagSuffix(string tags)
        {
            if (string.IsNullOrEmpty(tags)) return "";
            var arr = tags.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                          .Select(t => t.Trim()).Where(t => t.Length > 0).ToList();
            if (arr.Count == 0) return "";
            var shown = arr.Take(2).Select(t => "#" + t).ToList();
            if (arr.Count > 2) shown.Add("+" + (arr.Count - 2));
            return "\n" + string.Join("  ", shown);
        }

        /// <summary>多选拼长图：按当前列表顺序竖着拼，说明条 + 8px 间距，超高自动分页</summary>
        void StitchSelected()
        {
            var files = SelectedPaths();
            if (files.Count < 2) return;
            var plan = Stitch.Plan(files);
            var pick = MessageBox.Show(this,
                "把 " + files.Count + " 张按当前顺序竖着拼起来？\n\n" +
                "每张上方会加一行「文件名 · 时间」，张间留 8px 白边；单张最高 20000px，"
                + "按现在的高度会出 " + plan.pages + " 张长图。\n\n"
                + "「是」放进历史，「否」另存到文件夹。",
                "拼成一张长图", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (pick == DialogResult.Cancel) return;

            var pages = Stitch.Compose(files);
            if (pages.Count == 0)
            {
                MessageBox.Show(this, "这几张读不出来了。", "拼长图", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (pick == DialogResult.No)
            {
                using (var dlg = new FolderBrowserDialog())
                {
                    dlg.Description = "长图按 长图-1.png、长图-2.png 存进去";
                    if (dlg.ShowDialog(this) != DialogResult.OK) return;
                    int saved = 0;
                    for (int i = 0; i < pages.Count; i++)
                    {
                        string name = pages.Count > 1 ? "长图-" + (i + 1) + ".png" : "长图.png";
                        string dst = UniquePath(dlg.SelectedPath, name);
                        try { pages[i].Save(dst, System.Drawing.Imaging.ImageFormat.Png); saved++; }
                        catch (Exception ex) { CrashLog.Report("另存长图", ex, false); }
                    }
                    MessageBox.Show(this, saved > 0 ? "存了 " + saved + " 张长图。" : "没存成。",
                                    "拼长图", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
            }

            int ok = 0;
            foreach (var page in pages)
            {
                var path = Config.SaveToHistory(page);
                if (path == null) continue;
                Config.RecordRecent(path, 0, 0, 1f);   // 不登记的话列表里不会出现
                ok++;
            }
            foreach (var pg in pages) pg.Dispose();
            Reload();
            MessageBox.Show(this, ok > 0 ? "拼成 " + ok + " 张长图，已进历史。" : "没拼出来。",
                            "拼长图", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        /// <summary>按天出 PDF：一天一个文件、每页一张图</summary>
        void ExportDayPdf()
        {
            var days = DayExport.Days(SelectedPaths());
            if (days.Count == 0) return;
            using (var dlg = new FolderBrowserDialog())
            {
                dlg.Description = days.Count > 1
                    ? "这 " + days.Count + " 天各出一个 PDF，一天一个文件、每页一张图"
                    : DayTitleOf2(days[0].Key) + " 的 " + days[0].Files.Count + " 张做成一个 PDF";
                var fallback = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
                dlg.SelectedPath = SaveDir.LastValid ?? fallback;
                if (dlg.ShowDialog(this) != DialogResult.OK) return;

                int made = 0, pages = 0;
                foreach (var d in days)
                {
                    var dst = UniquePath(dlg.SelectedPath, DayExport.PdfName(d.Key));
                    int p = 0;
                    try { p = DayExport.WritePdf(d, dst); }
                    catch (Exception ex) { CrashLog.Report("按天导出 PDF", ex, false); }
                    if (p > 0) { made++; pages += p; }
                    else { try { if (File.Exists(dst)) File.Delete(dst); } catch (Exception) { } }
                }
                SaveDir.NoteDir(dlg.SelectedPath);
                MessageBox.Show(this,
                    made > 0 ? "出了 " + made + " 个 PDF，共 " + pages + " 页。" : "没生出来，看看这几张还能不能读。",
                    "按天导出 PDF", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }

        /// <summary>一整天打包成一个 zip</summary>
        void ZipDay()
        {
            var days = DayExport.Days(SelectedPaths());
            if (days.Count == 0) return;
            using (var dlg = new FolderBrowserDialog())
            {
                dlg.Description = days.Count > 1
                    ? "这 " + days.Count + " 天各打一个 zip"
                    : "把 " + DayTitleOf2(days[0].Key) + " 的 " + days[0].Files.Count + " 张打成一个 zip";
                var fallback = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
                dlg.SelectedPath = SaveDir.LastValid ?? fallback;
                if (dlg.ShowDialog(this) != DialogResult.OK) return;

                int made = 0, count = 0;
                foreach (var d in days)
                {
                    var dst = UniquePath(dlg.SelectedPath, DayExport.ZipName(d.Key));
                    int n = DayExport.WriteZip(d, dst);
                    if (n > 0) { made++; count += n; }
                    else { try { if (File.Exists(dst)) File.Delete(dst); } catch (Exception) { } }
                }
                SaveDir.NoteDir(dlg.SelectedPath);
                MessageBox.Show(this,
                    made > 0 ? "打了 " + made + " 个 zip，共 " + count + " 张。" : "打包失败，看看磁盘权限。",
                    "整天打包", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }

        List<string> SelectedPaths()
        {
            var paths = new List<string>();
            foreach (ListViewItem it in list.SelectedItems)
                if (pathOf.TryGetValue(it.Name, out var p)) paths.Add(p);
            return paths;
        }

        /// <summary>目标目录里重名就加 -1、-2</summary>
        static string UniquePath(string dir, string name)
        {
            var candidate = Path.Combine(dir, name);
            if (!File.Exists(candidate)) return candidate;
            var baseName = Path.GetFileNameWithoutExtension(name);
            var ext = Path.GetExtension(name);
            int i = 1;
            while (File.Exists(candidate))
            {
                candidate = Path.Combine(dir, baseName + "-" + i + ext);
                i++;
            }
            return candidate;
        }

        /// <summary>搜索词：`#标签` 只看标签、`1920x1080` 只看尺寸、其余按文件名/修改日期</summary>
        static bool MatchesQuery(RecentItem r, string query)
        {
            var q = query.Trim();
            if (q.Length == 0) return true;

            if (q.StartsWith("#"))
            {
                var want = q.Substring(1).Trim();
                if (want.Length == 0) return true;
                return (r.Tags ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                                     .Select(t => t.Trim())
                                     .Any(t => t.IndexOf(want, StringComparison.OrdinalIgnoreCase) >= 0);
            }

            int w, h;
            if (TryParseSize(q, out w, out h))
            {
                var sz = ReadSize(r.Path);
                return sz.HasValue && sz.Value.Width == w && sz.Value.Height == h;
            }

            if (Path.GetFileName(r.Path).IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            try { return File.GetLastWriteTime(r.Path).ToString("yyyy-MM-dd HH:mm").Contains(q); }
            catch (Exception) { return false; }
        }

        /// <summary>「1920x1080」拆宽高（x / × / * / 空格都认）</summary>
        static bool TryParseSize(string text, out int w, out int h)
        {
            w = h = 0;
            var t = text.ToLowerInvariant().Replace("×", "x").Replace("*", "x").Replace("＊", "x").Replace(" ", "");
            var parts = t.Split(new[] { 'x' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 2) return false;
            if (!int.TryParse(parts[0], out w) || !int.TryParse(parts[1], out h)) return false;
            return w > 0 && h > 0;
        }

        // 按尺寸搜的时候要读图头，一张几十毫秒，缓存一下（路径 + 修改时间当键）
        static readonly Dictionary<string, Size?> sizeCache = new Dictionary<string, Size?>();

        /// <summary>内容指纹：缩到 8×8 灰度按均值二值化，64 位存成 16 个十六进制字符</summary>
        static string Fingerprint(string path)
        {
            try
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var src = Image.FromStream(fs, false, false))
                using (var small = new Bitmap(8, 8, System.Drawing.Imaging.PixelFormat.Format24bppRgb))
                {
                    using (var g = Graphics.FromImage(small))
                    {
                        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
                        g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                        g.DrawImage(src, new Rectangle(0, 0, 8, 8));
                    }
                    var vals = new double[64];
                    double sum = 0;
                    for (int y = 0; y < 8; y++)
                        for (int x = 0; x < 8; x++)
                        {
                            var c = small.GetPixel(x, y);
                            // 与 mac 的 deviceWhite 对齐：0.299R + 0.587G + 0.114B
                            double v = (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255.0;
                            vals[y * 8 + x] = v;
                            sum += v;
                        }
                    double avg = sum / 64.0;
                    ulong bits = 0;
                    for (int i = 0; i < 64; i++) if (vals[i] >= avg) bits |= (1UL << i);
                    return bits.ToString("x16");
                }
            }
            catch (Exception) { return ""; }
        }

        /// <summary>差分指纹：缩到 17×16 灰度，逐行比较相邻像素明暗，得 256 位（64 个十六进制字符）</summary>
        static string Fingerprint2(string path)
        {
            try
            {
                const int W = 17, H = 16;
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var src = Image.FromStream(fs, false, false))
                using (var small = new Bitmap(W, H, System.Drawing.Imaging.PixelFormat.Format24bppRgb))
                {
                    using (var g = Graphics.FromImage(small))
                    {
                        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
                        g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                        g.DrawImage(src, new Rectangle(0, 0, W, H));
                    }
                    var grid = new double[W * H];
                    for (int y = 0; y < H; y++)
                        for (int x = 0; x < W; x++)
                        {
                            var c = small.GetPixel(x, y);
                            grid[y * W + x] = (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255.0;
                        }
                    var words = new ulong[4];
                    int i = 0;
                    for (int y = 0; y < H; y++)
                        for (int x = 0; x < W - 1; x++)
                        {
                            if (grid[y * W + x] > grid[y * W + x + 1]) words[i / 64] |= (1UL << (i % 64));
                            i++;
                        }
                    return string.Concat(words.Select(w => w.ToString("x16")));
                }
            }
            catch (Exception) { return ""; }
        }

        /// <summary>判同阈值：64 位指纹 8 位以内、256 位指纹 24 位以内算同一张</summary>
        static int Threshold(int hexLen) { return hexLen > 16 ? 24 : 8; }

        /// <summary>两个指纹差多少位（0 = 一样；64 位满值 64、256 位满值 256）</summary>
        static int HashDistance(string a, string b)
        {
            if (a.Length == 0 || a.Length != b.Length || a.Length % 16 != 0)
                return Math.Max(a.Length, b.Length) * 4;
            int total = 0;
            for (int i = 0; i < a.Length; i += 16)
            {
                ulong x, y;
                if (!ulong.TryParse(a.Substring(i, 16), System.Globalization.NumberStyles.HexNumber, null, out x))
                    return a.Length * 4;
                if (!ulong.TryParse(b.Substring(i, 16), System.Globalization.NumberStyles.HexNumber, null, out y))
                    return a.Length * 4;
                ulong z = x ^ y;
                while (z != 0) { z &= (z - 1); total++; }
            }
            return total;
        }

        static Size? ReadSize(string path)
        {
            string key;
            try { key = path + "|" + File.GetLastWriteTime(path).Ticks; }
            catch (Exception) { key = path; }
            lock (sizeCache)
            {
                if (sizeCache.TryGetValue(key, out var hit)) return hit;
            }
            Size? got = null;
            try
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var img = Image.FromStream(fs, false, false))
                    got = new Size(img.Width, img.Height);
            }
            catch (Exception) { }
            lock (sizeCache)
            {
                if (sizeCache.Count > 400) sizeCache.Clear();
                sizeCache[key] = got;
            }
            return got;
        }

        /// <summary>标签名 + 它现在的颜色，写清单时一眼能对上行尾的色块</summary>
        static string ColorNameOf(string tag) => tag + "=" + TagColors.Names[TagColors.IndexFor(tag)];

        /// <summary>这条记录上的标签（逗号 split 去空）</summary>
        static string[] TagsOf(string path)
        {
            var rec = Config.Recents.FirstOrDefault(r => string.Equals(r.Path, path, StringComparison.OrdinalIgnoreCase));
            return (rec?.Tags ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                                    .Select(t => t.Trim()).Where(t => t.Length > 0).ToArray();
        }

        /// <summary>把选中的几张拷进一个文件夹（默认记住上次保存位置）</summary>
        /// <summary>导入标签清单：先算一遍给个数，确认了才真写（颜色名 → 色号；文件名 → 标签）</summary>
        void ImportTagList()
        {
            string path;
            using (var dlg = new OpenFileDialog())
            {
                dlg.Title = "导入标签清单";
                dlg.Filter = "文本文件|*.txt|所有文件|*.*";
                var fallback = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                dlg.InitialDirectory = SaveDir.LastValid ?? fallback;
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                path = dlg.FileName;
            }

            string text;
            try { text = File.ReadAllText(path, System.Text.Encoding.UTF8); }
            catch (Exception ex)
            {
                MessageBox.Show(this, "读不出来：" + ex.Message, "导入标签清单",
                                MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            // 换机器以后图常堆在某个文件夹里：问一句要不要把那个文件夹也算进候选
            var extraFiles = new List<string>();
            var ask = MessageBox.Show(this,
                "图已经拷到本机某个文件夹、历史里没有的话，可以再指一个图片文件夹一起匹配。\r\n\r\n是：选文件夹\r\n否：只在历史里找",
                "导入标签清单", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (ask == DialogResult.Cancel) return;
            if (ask == DialogResult.Yes)
            {
                using (var fb = new FolderBrowserDialog())
                {
                    fb.Description = "选图片所在的文件夹（会往下翻 4 层，只认图片文件）";
                    if (fb.ShowDialog(this) != DialogResult.OK) return;
                    extraFiles = ScanImages(fb.SelectedPath);
                }
                if (extraFiles.Count == 0)
                {
                    MessageBox.Show(this, "这个文件夹里没找到图（只认 png / jpg / heic / tiff / gif / bmp / webp）。",
                                    "导入标签清单", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
            }

            // 解析：先汇总段（标签/张数/颜色），遇到「文件名」表头转映射段
            var colors = new List<KeyValuePair<string, string>>();      // 标签 → 颜色名
            var mapping = new List<string[]>();                        // { 文件名, 标签, 尺寸, 时间 }
            bool inMapping = false;
            foreach (var raw in text.Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.None))
            {
                var line = raw.TrimEnd();
                if (line.Trim().Length == 0) continue;
                var cols = line.Split('\t');
                if (cols.Length >= 2 && cols[0] == "文件名") { inMapping = true; continue; }
                if (cols.Length >= 2 && cols[0] == "标签") continue;
                if (inMapping)
                {
                    if (cols.Length < 2) continue;
                    var name = cols[0].Trim();
                    var tags = cols[1].Split(',').Select(t => t.Trim()).Where(t => t.Length > 0).Distinct().ToArray();
                    if (name.Length == 0 || tags.Length == 0) continue;
                    mapping.Add(new[]
                    {
                        name,
                        string.Join(",", tags),
                        cols.Length >= 3 ? cols[2].Trim() : "",
                        cols.Length >= 4 ? cols[3].Trim() : "",
                        cols.Length >= 5 ? cols[4].Trim() : "",
                        cols.Length >= 6 ? cols[5].Trim() : ""
                    });
                }
                else
                {
                    if (cols.Length < 2) continue;
                    var tag = cols[0].Trim();
                    if (tag.Length == 0) continue;
                    colors.Add(new KeyValuePair<string, string>(tag, cols.Length >= 3 ? cols[2].Trim() : ""));
                }
            }

            // 现有标签集合
            var existing = new HashSet<string>(Config.Recents
                .SelectMany(r => (r.Tags ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                                      .Select(t => t.Trim()).Where(t => t.Length > 0)));

            // 候选：历史里的 + 图片文件夹里的。同名以历史为准；文件夹内部重名的分不清，不用
            var byName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var inHistory = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in Config.Recents)
            {
                var n = Path.GetFileName(r.Path);
                byName[n] = r.Path;
                inHistory.Add(n);
            }
            var extraCount = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in extraFiles)
            {
                var n = Path.GetFileName(f);
                extraCount[n] = extraCount.ContainsKey(n) ? extraCount[n] + 1 : 1;
            }
            var dupNames = new List<string>();
            var externalPaths = new List<string>();
            foreach (var f in extraFiles)
            {
                var n = Path.GetFileName(f);
                if (inHistory.Contains(n)) continue;
                if (extraCount[n] > 1)
                {
                    if (!dupNames.Contains(n)) dupNames.Add(n);
                    continue;
                }
                byName[n] = f;
                externalPaths.Add(f);
            }
            var candidates = Config.Recents.Select(r => r.Path).ToList();
            candidates.AddRange(externalPaths);

            var colorPlan = new List<KeyValuePair<string, int>>();
            var assignPlan = new List<KeyValuePair<string, string>>();          // 路径 → 标签
            var externalPlan = new List<KeyValuePair<string, string>>();        // 文件夹里对上的
            var missing = new List<string>();
            var fuzzyHits = new List<string>();
            var newTags = new List<string>();
            foreach (var c in colors)
            {
                if (!existing.Contains(c.Key) && !newTags.Contains(c.Key)) newTags.Add(c.Key);
                int idx = Array.IndexOf(TagColors.Names, c.Value);
                if (idx < 0) idx = Array.IndexOf(TagColors.Keys, c.Value);
                if (idx >= 0 && TagColors.IndexFor(c.Key) != idx)
                    colorPlan.Add(new KeyValuePair<string, int>(c.Key, idx));
            }
            var claimed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Func<string, DateTime?> stampOf = path2 =>
            {
                try { return File.GetLastWriteTime(path2); } catch (Exception) { return null; }
            };
            Func<string, string> haveTags = path2 =>
            {
                var rec = Config.Recents.FirstOrDefault(r => string.Equals(r.Path, path2, StringComparison.OrdinalIgnoreCase));
                return rec == null ? "" : (rec.Tags ?? "");
            };
            foreach (var m in mapping)
            {
                var mTags = m[1].Split(',').Where(t => t.Length > 0).ToArray();
                foreach (var t in mTags) if (!existing.Contains(t) && !newTags.Contains(t)) newTags.Add(t);
                string mSize = m.Length > 2 ? m[2] : "";
                string mDate = m.Length > 3 ? m[3] : "";
                string mHash = m.Length > 4 ? m[4] : "";
                string mHash2 = m.Length > 5 ? m[5] : "";
                string hit = null;
                string byWhat = null;
                if (byName.TryGetValue(m[0], out hit)) { /* 一级：同名 */ }
                else
                {
                    // 二级：差分指纹（新，最硬）；三级：均值指纹（老清单）
                    foreach (var spec in new[] { (hash: mHash2, isNew: true), (hash: mHash, isNew: false) })
                    {
                        if (spec.hash.Length < 16) continue;
                        foreach (var cand in candidates)
                        {
                            if (claimed.Contains(cand)) continue;
                            var got = spec.isNew ? Fingerprint2(cand) : Fingerprint(cand);
                            if (got.Length != spec.hash.Length) continue;
                            int d = HashDistance(got, spec.hash);
                            if (d > Threshold(spec.hash.Length)) continue;
                            hit = cand;
                            byWhat = (spec.isNew ? "差分指纹差 " : "指纹差 ") + d + " 位";
                            break;
                        }
                        if (hit != null) break;
                    }
                    if (hit != null) fuzzyHits.Add(m[0] + " → " + Path.GetFileName(hit) + "（" + byWhat + "）");
                }
                if (hit == null && mSize.Length > 0 && mDate.Length > 0)
                {
                    // 文件名换了：找尺寸相同、修改时间差 2 分钟内、还没被别人认领的
                    DateTime parsed;
                    if (DateTime.TryParseExact(mDate, "yyyy-MM-dd HH:mm", null,
                                               System.Globalization.DateTimeStyles.None, out parsed))
                    {
                        foreach (var cand in candidates)
                        {
                            if (claimed.Contains(cand)) continue;
                            var sz2 = ReadSize(cand);
                            if (!sz2.HasValue || sz2.Value.Width + "x" + sz2.Value.Height != mSize) continue;
                            var t2 = stampOf(cand);
                            if (!t2.HasValue || Math.Abs((t2.Value - parsed).TotalSeconds) > 120) continue;
                            hit = cand;
                            fuzzyHits.Add(m[0] + " → " + Path.GetFileName(cand) + "（尺寸+时间）");
                            break;
                        }
                    }
                }
                if (hit == null) { missing.Add(m[0]); continue; }
                claimed.Add(hit);
                var want = string.Join(",", mTags.OrderBy(t => t, StringComparer.Ordinal));
                var have = string.Join(",", haveTags(hit).Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                                                .Select(t => t.Trim()).Where(t => t.Length > 0)
                                                .OrderBy(t => t, StringComparer.Ordinal));
                if (want == have) continue;
                if (inHistory.Contains(Path.GetFileName(hit)))
                    assignPlan.Add(new KeyValuePair<string, string>(hit, want));
                else
                    externalPlan.Add(new KeyValuePair<string, string>(hit, want));
            }

            if (colorPlan.Count == 0 && assignPlan.Count == 0 && externalPlan.Count == 0 && missing.Count == 0)
            {
                MessageBox.Show(this, "配色和标签都已经是清单里的样子了。", "没什么要改的",
                                MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            var summary = "改配色 " + colorPlan.Count + " 个标签\r\n改标签 " + assignPlan.Count + " 张历史里的图";
            if (extraFiles.Count > 0)
                summary += "\r\n图片文件夹里另有 " + externalPlan.Count + " 张对上（共扫了 " + extraFiles.Count + " 张）";
            if (newTags.Count > 0) summary += "\r\n其中新标签：" + string.Join("、", newTags);
            if (fuzzyHits.Count > 0)
                summary += "\r\n认出来 " + fuzzyHits.Count + " 张：" + fuzzyHits[0];
            if (missing.Count > 0)
                summary += "\r\n找不到 " + missing.Count + " 个文件（跳过）：" + string.Join("、", missing.Take(3))
                           + (missing.Count > 3 ? " 等" : "");
            if (dupNames.Count > 0)
                summary += "\r\n文件夹里同名多份、分不清的 " + dupNames.Count + " 个（跳过）：" + string.Join("、", dupNames.Take(2));
            if (MessageBox.Show(this, summary, "导入标签清单？", MessageBoxButtons.OKCancel,
                                MessageBoxIcon.Question) != DialogResult.OK) return;

            foreach (var c in colorPlan) TagColors.SetIndex(c.Key, c.Value);
            int changed = 0;
            foreach (var a in assignPlan)
            {
                var rec = Config.Recents.FirstOrDefault(r => string.Equals(r.Path, a.Key, StringComparison.OrdinalIgnoreCase));
                if (rec != null) { rec.Tags = a.Value; changed++; }
            }
            // 文件夹里对上的：标签存在历史条目上，所以补一条（Path 指真实文件，面板里能直接看/复制）
            foreach (var e in externalPlan)
            {
                var rec = Config.Recents.FirstOrDefault(r => string.Equals(r.Path, e.Key, StringComparison.OrdinalIgnoreCase));
                if (rec == null)
                {
                    rec = new RecentItem { Path = e.Key, X = 0, Y = 0, Zoom = 1f, Edited = false };
                    Config.Recents.Add(rec);
                }
                rec.Tags = e.Value;
                changed++;
            }
            Config.Save();
            CrashLog.Note("面板导入标签清单 · 配色 " + colorPlan.Count + " · 改标签 " + changed + " 张（文件夹 "
                          + externalPlan.Count + "）· 找不到 " + missing.Count);
            Reload();
            onChanged?.Invoke();
            MessageBox.Show(this, "配色 " + colorPlan.Count + " 个、标签 " + changed + " 张图"
                            + (externalPlan.Count > 0 ? "（其中 " + externalPlan.Count + " 张来自图片文件夹，已补进历史列表）" : ""),
                            "导入了", MessageBoxButtons.OK, MessageBoxIcon.Information);

            // 有对不上的，问一句要不要留个清单回头自己找
            if ((missing.Count > 0 || dupNames.Count > 0) &&
                MessageBox.Show(this, "还有 " + missing.Count + " 个文件没对上"
                                      + (dupNames.Count > 0 ? "、" + dupNames.Count + " 个同名多份" : "")
                                      + "，存成清单吗？",
                                "没对上的文件", MessageBoxButtons.YesNo,
                                MessageBoxIcon.Question) == DialogResult.Yes)
            {
                using (var save = new SaveFileDialog())
                {
                    save.Title = "存下没对上的文件";
                    save.Filter = "文本文件|*.txt";
                    save.FileName = "没对上的文件.txt";
                    if (save.ShowDialog(this) == DialogResult.OK)
                    {
                        var mb = new List<string> { "文件名\t原因" };
                        foreach (var g in missing) mb.Add(g + "\t本机没有同名文件，尺寸和修改时间也没对上");
                        foreach (var g in dupNames) mb.Add(g + "\t图片文件夹里同名多份，分不清是哪张");
                        try { File.WriteAllText(save.FileName, string.Join("\r\n", mb) + "\r\n", new System.Text.UTF8Encoding(false)); }
                        catch (Exception ex) { MessageBox.Show(this, "写不出来：" + ex.Message, "存下没对上的文件"); }
                    }
                }
            }
        }

        /// <summary>扫文件夹里的图（最多往下 4 层），导入标签清单时当额外候选</summary>
        List<string> ScanImages(string dir)
        {
            var exts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { ".png", ".jpg", ".jpeg", ".heic", ".tif", ".tiff", ".gif", ".bmp", ".webp" };
            var outList = new List<string>();
            var stack = new Stack<KeyValuePair<string, int>>();
            stack.Push(new KeyValuePair<string, int>(dir, 0));
            while (stack.Count > 0)
            {
                var cur = stack.Pop();
                string[] files, dirs;
                try { files = Directory.GetFiles(cur.Key); } catch (Exception) { continue; }
                try { dirs = Directory.GetDirectories(cur.Key); } catch (Exception) { dirs = new string[0]; }
                foreach (var f in files)
                {
                    var name = Path.GetFileName(f);
                    if (name.StartsWith(".")) continue;
                    if (exts.Contains(Path.GetExtension(f))) outList.Add(f);
                }
                if (cur.Value < 4)
                {
                    foreach (var d in dirs)
                    {
                        var dn = Path.GetFileName(d);
                        if (dn.StartsWith(".")) continue;
                        stack.Push(new KeyValuePair<string, int>(d, cur.Value + 1));
                    }
                }
            }
            outList.Sort(StringComparer.OrdinalIgnoreCase);
            return outList;
        }

        /// <summary>把标签体系导成 txt：汇总表，可选再带一份「文件名 → 标签」映射（与 mac 同一套列）</summary>
        void ExportTagList(bool withMapping)
        {
            var counts = Config.Recents
                .SelectMany(r => (r.Tags ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                                      .Select(t => t.Trim()).Where(t => t.Length > 0).Distinct())
                .GroupBy(t => t)
                .Select(g => new { Tag = g.Key, Count = g.Count() })
                .OrderByDescending(x => x.Count).ThenBy(x => x.Tag)
                .ToList();
            if (counts.Count == 0)
            {
                MessageBox.Show(this, "还没有标签。右键一条截屏 → 标签 → 打标签… 先建几个。", "导出标签清单",
                                MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            using (var dlg = new SaveFileDialog())
            {
                dlg.Title = withMapping ? "导出标签清单（含映射）" : "导出标签清单";
                dlg.Filter = "文本文件|*.txt";
                dlg.FileName = withMapping ? "标签清单-含映射.txt" : "标签清单.txt";
                dlg.AddExtension = true;
                var fallback = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                dlg.InitialDirectory = SaveDir.LastValid ?? fallback;
                if (dlg.ShowDialog(this) != DialogResult.OK) return;

                var lines = new List<string> { "标签\t张数\t颜色" };
                Func<string, string> fp = Fingerprint;
                Func<string, string> stamp = path2 =>
                {
                    try { return File.GetLastWriteTime(path2).ToString("yyyy-MM-dd HH:mm"); }
                    catch (Exception) { return ""; }
                };
                foreach (var c in counts)
                    lines.Add(c.Tag + "\t" + c.Count + "\t" + TagColors.Names[TagColors.IndexFor(c.Tag)]);
                int rows = 0;
                if (withMapping)
                {
                    lines.Add("");
                    lines.Add("文件名\t标签\t尺寸\t修改时间\t指纹\t指纹2");
                    foreach (var r in Config.Recents)
                    {
                        var tags = TagsOf(r.Path).OrderBy(t => t, StringComparer.Ordinal).ToArray();
                        if (tags.Length == 0) continue;
                        var sz = ReadSize(r.Path);
                        lines.Add(Path.GetFileName(r.Path) + "\t" + string.Join(",", tags)
                                  + "\t" + (sz.HasValue ? sz.Value.Width + "x" + sz.Value.Height : "")
                                  + "\t" + stamp(r.Path)
                                  + "\t" + fp(r.Path)
                                  + "\t" + Fingerprint2(r.Path));
                        rows++;
                    }
                }
                var text = string.Join("\r\n", lines) + "\r\n";
                try
                {
                    File.WriteAllText(dlg.FileName, text, new System.Text.UTF8Encoding(false));
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "写不出来：" + ex.Message, "导出标签清单",
                                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                SaveDir.Note(dlg.FileName);
                MessageBox.Show(this, withMapping
                        ? counts.Count + " 个标签、" + rows + " 张图的映射 → " + Path.GetFileName(dlg.FileName)
                        : counts.Count + " 个标签 → " + Path.GetFileName(dlg.FileName),
                    "导出好了", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }

        void ExportSelected()
        {
            var files = SelectedPaths();
            if (files.Count == 0) return;
            using (var dlg = new FolderBrowserDialog())
            {
                dlg.Description = "把这 " + files.Count + " 张截屏复制到所选文件夹";
                var fallback = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
                dlg.SelectedPath = SaveDir.LastValid ?? fallback;
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                var dir = dlg.SelectedPath;
                bool withManifest, withPrefix;
                using (var opt = new ExportOptionsDialog(files.Count))
                {
                    if (opt.ShowDialog(this) != DialogResult.OK) return;
                    withManifest = opt.WithManifest;
                    withPrefix = opt.WithTagPrefix;
                }
                int ok = 0;
                string first = null;
                var lines = new List<string> { "文件名\t标签\t标签颜色\t尺寸\t修改时间" };
                foreach (var src in files)
                {
                    try
                    {
                        var tags = TagsOf(src);
                        string name = Path.GetFileName(src);
                        if (withPrefix && tags.Length > 0)
                            name = string.Join("_", tags.Select(t => t.Replace("/", "-"))) + "_" + name;
                        var dst = UniquePath(dir, name);
                        File.Copy(src, dst, false);
                        first = first ?? dst;
                        ok++;
                        if (withManifest)
                        {
                            string size = "-";
                            DateTime when;
                            try
                            {
                                using (var fs = new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                                using (var img = Image.FromStream(fs, false, false))
                                    size = img.Width + " × " + img.Height;
                            }
                            catch (Exception) { }
                            try { when = File.GetLastWriteTime(src); } catch (Exception) { when = DateTime.Now; }
                            lines.Add(Path.GetFileName(dst) + "\t" + (tags.Length == 0 ? "-" : string.Join(",", tags))
                                      + "\t" + (tags.Length == 0 ? "-" : string.Join(",", tags.Select(ColorNameOf)))
                                      + "\t" + size + "\t" + when.ToString("yyyy-MM-dd HH:mm:ss"));
                        }
                    }
                    catch (Exception ex) { CrashLog.Report("导出截屏", ex, true); }
                }
                if (withManifest && ok > 0)
                {
                    try
                    {
                        File.WriteAllText(UniquePath(dir, "标签清单.txt"),
                                          string.Join("\r\n", lines) + "\r\n",
                                          new System.Text.UTF8Encoding(true));   // 带 BOM，Excel 直接认中文
                        CrashLog.Note("面板导出清单 " + ok + " 行");
                    }
                    catch (Exception ex) { CrashLog.Report("导出清单", ex, false); }
                }
                if (first != null) SaveDir.Note(first);
                CrashLog.Note("面板导出 " + ok + "/" + files.Count + " 张 → " + dir);
                MessageBox.Show(ok == files.Count
                        ? "导出 " + ok + " 张到 " + dir
                        : "导出 " + ok + " 张，有 " + (files.Count - ok) + " 张失败：" + dir,
                    "导出截屏", MessageBoxButtons.OK, MessageBoxIcon.Information);
                try
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", "\"" + dir + "\"")
                    { UseShellExecute = true });
                }
                catch (Exception) { }
            }
        }

        /// <summary>单张给图像，多张给文件列表（粘进微信/邮件就是文件）</summary>
        void CopySelected()
        {
            var files = SelectedPaths();
            if (files.Count == 0) return;
            try
            {
                if (files.Count == 1)
                {
                    using (var fs = new FileStream(files[0], FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    using (var src = new Bitmap(fs))
                        Clipboard.SetImage(new Bitmap(src));
                    CrashLog.Note("面板复制图片 · " + Path.GetFileName(files[0]));
                }
                else
                {
                    var col = new System.Collections.Specialized.StringCollection();
                    col.AddRange(files.ToArray());
                    Clipboard.SetFileDropList(col);
                    CrashLog.Note("面板复制 " + files.Count + " 个文件引用");
                }
            }
            catch (Exception ex) { CrashLog.Report("复制截屏", ex, true); }
        }

        /// <summary>删当前选中的（可能多条）：有原图备份时先确认一句</summary>
        void DeleteSelected()
        {
            var paths = SelectedPaths();
            if (paths.Count == 0) return;
            if (paths.Count > 1)
            {
                int withBackup = paths.Count(p => File.Exists(Path.Combine(Config.OriginalsDir, Path.GetFileName(p))));
                var msg = "删掉这 " + paths.Count + " 条截屏？"
                    + (withBackup > 0 ? "\n其中 " + withBackup + " 条有原图备份，会一起删掉，删了找不回来。" : "\n删了找不回来。");
                if (MessageBox.Show(msg, "删除截屏", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK)
                    return;
            }
            int landing = 0;
            for (int i = 0; i < list.Items.Count; i++)
            {
                if (!list.Items[i].Selected) continue;
                landing = i;
                break;
            }
            int n = 0;
            foreach (var p in paths) if (DeleteOneFile(p)) n++;
            CrashLog.Note("面板批量删除 " + n + " 条截屏");
            Reload();
            SelectAt(landing);
            onChanged?.Invoke();
        }

        /// <summary>删完把选中落到原来那条的位置，连着删不用重新找</summary>
        void SelectAt(int index)
        {
            if (list.Items.Count == 0) return;
            int i = Math.Max(0, Math.Min(index, list.Items.Count - 1));
            list.SelectedItems.Clear();
            list.Items[i].Selected = true;
            list.Items[i].Focused = true;
        }

        bool DeleteOneFile(string path)
        {
            try
            {
                if (File.Exists(path)) File.Delete(path);
                var backup = Path.Combine(Config.OriginalsDir, Path.GetFileName(path));
                if (File.Exists(backup)) File.Delete(backup);
                Config.Recents.RemoveAll(r => string.Equals(r.Path, path, StringComparison.OrdinalIgnoreCase));
                return true;
            }
            catch (Exception ex) { CrashLog.Report("删除历史", ex, true); return false; }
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
                Reload();
                onChanged?.Invoke();
                return;
            }
            catch (Exception ex) { CrashLog.Report("删除历史", ex, true); }
        }

        /// <summary>整批重命名：前缀 + 原名 + 后缀，时间戳主体不动</summary>
        void RenameSelected()
        {
            var paths = SelectedPaths();
            if (paths.Count == 0) return;
            string pre, suf;
            using (var dlg = new RenameDialog(paths.Count))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                pre = dlg.PrefixText;
                suf = dlg.SuffixText;
            }
            if (pre.Length == 0 && suf.Length == 0) return;
            int n = 0;
            foreach (var p in paths)
            {
                try
                {
                    string baseName = Path.GetFileNameWithoutExtension(p);
                    string ext = Path.GetExtension(p);
                    string clean = (pre + baseName + suf).Replace("/", "-").Replace("\\", "-");
                    string dst = Path.Combine(Config.HistoryDir, clean + ext);
                    int i = 1;
                    while (File.Exists(dst))
                    {
                        dst = Path.Combine(Config.HistoryDir, clean + "-" + i + ext);
                        i++;
                    }
                    File.Move(p, dst);
                    string bOld = Path.Combine(Config.OriginalsDir, Path.GetFileName(p));
                    if (File.Exists(bOld))
                    {
                        string bNew = Path.Combine(Config.OriginalsDir, Path.GetFileName(dst));
                        if (File.Exists(bNew)) File.Delete(bNew);
                        File.Move(bOld, bNew);
                    }
                    var rec = Config.Recents.FirstOrDefault(r => string.Equals(r.Path, p, StringComparison.OrdinalIgnoreCase));
                    if (rec != null) rec.Path = dst;
                    Config.Save();
                    CrashLog.Note("面板重命名 · " + Path.GetFileName(p) + " → " + Path.GetFileName(dst));
                    n++;
                }
                catch (Exception ex) { CrashLog.Report("重命名截屏", ex, false); }
            }
            if (n > 0) { Reload(); onChanged?.Invoke(); }
        }

        /// <summary>把某个标签从选中项上摘掉</summary>
        void StripTag(string tag)
        {
            var paths = SelectedPaths();
            if (paths.Count == 0) return;
            int n = 0;
            foreach (var p in paths)
            {
                var rec = Config.Recents.FirstOrDefault(r => string.Equals(r.Path, p, StringComparison.OrdinalIgnoreCase));
                if (rec == null) continue;
                var set = new HashSet<string>((rec.Tags ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                                              .Select(t => t.Trim()).Where(t => t.Length > 0));
                if (!set.Remove(tag)) continue;
                rec.Tags = string.Join(",", set.OrderBy(t => t));
                n++;
            }
            if (n == 0) return;
            Config.Save();
            if (tagFilters.Remove(tag))
            {
                Config.HistoryTags = tagFilters.OrderBy(x => x).ToList();
                Config.Save();
            }
            CrashLog.Note("面板摘标签 · " + tag + " · " + n + " 条");
            Reload();
            onChanged?.Invoke();
        }

        /// <summary>管理标签：看每个标签几条，改名即全局替换，重名就是合并</summary>
        void ManageTags()
        {
            var counts = Config.Recents
                .SelectMany(r => (r.Tags ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                                      .Select(t => t.Trim()).Where(t => t.Length > 0).Distinct())
                .GroupBy(t => t)
                .Select(g => new { Tag = g.Key, Count = g.Count() })
                .OrderByDescending(x => x.Count).ThenBy(x => x.Tag)
                .ToList();
            if (counts.Count == 0)
            {
                MessageBox.Show(this, "还没有标签。右键一条截屏 → 标签 → 打标签… 先建几个。", "管理标签",
                                MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            string from, to;
            int picked;
            using (var dlg = new TagAdminDialog(counts.Select(c => (c.Tag, c.Count)).ToList()))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                from = dlg.OldTag;
                to = dlg.NewTag;
                picked = dlg.PickedIndex;
            }
            if (string.IsNullOrEmpty(from)) return;
            string target = string.IsNullOrWhiteSpace(to) ? from : to.Trim();

            // 颜色：改名就跟着搬过去（目标已有自己的色则不覆盖），再套用户刚点的色
            TagColors.MoveIndex(from, target);
            if (picked == -1) TagColors.SetIndex(target, -1);
            else if (picked >= 0) TagColors.SetIndex(target, picked);

            if (target == from)
            {
                CrashLog.Note("面板管理标签 · 只改了颜色 " + TagColors.Describe(target));
                Reload();
                onChanged?.Invoke();
                return;
            }
            int n = 0;
            foreach (var rec in Config.Recents)
            {
                var set = new HashSet<string>((rec.Tags ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                                              .Select(t => t.Trim()).Where(t => t.Length > 0));
                if (!set.Contains(from)) continue;
                set.Remove(from);
                set.Add(target);
                rec.Tags = string.Join(",", set.OrderBy(t => t));
                n++;
            }
            if (n == 0) return;
            Config.Save();
            if (tagFilters.Contains(from))
            {
                tagFilters.Remove(from);
                tagFilters.Add(target);
                Config.HistoryTags = tagFilters.OrderBy(x => x).ToList();
                Config.Save();
            }
            CrashLog.Note("面板管理标签 · " + from + " → " + target + " · " + n + " 条");
            Reload();
            onChanged?.Invoke();
        }

        /// <summary>整批打标签（覆盖式，逗号分隔）</summary>
        void TagSelected()
        {
            var paths = SelectedPaths();
            if (paths.Count == 0) return;
            var allTags = Config.Recents.SelectMany(r => (r.Tags ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                                        .Select(t => t.Trim()).Where(t => t.Length > 0).Distinct().OrderBy(t => t).ToArray();
            HashSet<string> add, remove;
            string[] typed;
            using (var dlg = new TagChipsDialog(paths, allTags))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                add = dlg.AddTags;
                remove = dlg.RemoveTags;
                typed = dlg.TypedTags;
            }
            int n = 0;
            foreach (var p in paths)
            {
                var rec = Config.Recents.FirstOrDefault(r => string.Equals(r.Path, p, StringComparison.OrdinalIgnoreCase));
                if (rec == null) continue;
                var set = new HashSet<string>((rec.Tags ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                                              .Select(t => t.Trim()).Where(t => t.Length > 0));
                var before = new HashSet<string>(set);
                set.UnionWith(add); set.UnionWith(typed); set.ExceptWith(remove);
                rec.Tags = string.Join(",", set.OrderBy(t => t));
                if (!set.SetEquals(before)) n++;
            }
            Config.Save();
            CrashLog.Note("面板打标签 · " + paths.Count + " 条 · 加[" + string.Join("/", add.Union(typed)) + "] 删[" + string.Join("/", remove) + "] · 变 " + n);
            Reload();
            onChanged?.Invoke();
        }

        /// <summary>重新压缩成 JPEG（质量 80）：变小才替换，原图备份与贴图记录跟着改名</summary>
        void Recompress(string path)
        {
            try
            {
                long before = new FileInfo(path).Length;
                string baseName = Path.GetFileNameWithoutExtension(path);
                string dst = Path.Combine(Config.HistoryDir, baseName + ".jpg");
                int i = 1;
                while (File.Exists(dst) && !string.Equals(dst, path, StringComparison.OrdinalIgnoreCase))
                {
                    dst = Path.Combine(Config.HistoryDir, baseName + "-" + i + ".jpg");
                    i++;
                }
                var codec = ImageCodecInfo.GetImageEncoders().FirstOrDefault(c => c.FormatID == System.Drawing.Imaging.ImageFormat.Jpeg.Guid);
                var ps = new EncoderParameters(1);
                ps.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 80L);
                if (codec == null) { MessageBox.Show("这台机器上没有 JPEG 编码器。", "重新压缩"); return; }
                using (var img = Image.FromFile(path))
                    img.Save(dst, codec, ps);

                long after = new FileInfo(dst).Length;
                if (after >= before)
                {
                    File.Delete(dst);
                    MessageBox.Show("压完没变小（" + before + " → " + after + " 字节），保持原样。", "重新压缩");
                    return;
                }
                // 原图备份跟着改名，否则会变成孤立备份
                string bOld = Path.Combine(Config.OriginalsDir, Path.GetFileName(path));
                string bNew = Path.Combine(Config.OriginalsDir, Path.GetFileName(dst));
                if (File.Exists(bOld))
                {
                    if (File.Exists(bNew)) File.Delete(bNew);
                    File.Move(bOld, bNew);
                }
                // 「最近捕获」里的路径改到新文件上，贴图位置记忆不丢
                var rec = Config.Recents.FirstOrDefault(r => string.Equals(r.Path, path, StringComparison.OrdinalIgnoreCase));
                if (rec != null) rec.Path = dst;
                Config.Save();
                File.Delete(path);
                CrashLog.Note("重新压缩 " + Path.GetFileName(path) + " → " + Path.GetFileName(dst)
                              + "（" + before + " → " + after + " 字节）");
                MessageBox.Show("省了 " + ((before - after) / 1024.0).ToString("0") + " KB。", "重新压缩");
                Reload();
                onChanged?.Invoke();
            }
            catch (Exception ex) { CrashLog.Report("重新压缩", ex, true); }
        }

        /// <summary>反选：选中的取消、没选中的选中</summary>
        void InvertSelection()
        {
            if (list.Items.Count == 0) return;
            var was = new HashSet<int>();
            foreach (ListViewItem it in list.SelectedItems) was.Add(it.Index);
            list.BeginUpdate();
            list.SelectedItems.Clear();
            for (int i = 0; i < list.Items.Count; i++)
                if (!was.Contains(i)) list.Items[i].Selected = true;
            list.EndUpdate();
        }

        /// <summary>把拖着的条目变成文件拖放（选中多条就整批带出去）</summary>
        void List_ItemDrag(object sender, ItemDragEventArgs e)
        {
            var paths = SelectedPaths();
            if (paths.Count == 0) return;
            var files = new StringCollection();
            foreach (var p in paths) if (File.Exists(p)) files.Add(p);
            if (files.Count == 0) return;
            try
            {
                var data = new DataObject();
                data.SetFileDropList(files);
                list.DoDragDrop(data, DragDropEffects.Copy);
            }
            catch (Exception ex) { CrashLog.Report("拖出截屏", ex, false); }
        }

        static readonly string[] DropExts = { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff", ".webp" };

        string[] DropFiles(DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return new string[0];
            var all = (string[])e.Data.GetData(DataFormats.FileDrop);
            return all.Where(f => Array.IndexOf(DropExts, Path.GetExtension(f).ToLowerInvariant()) >= 0
                                  && File.Exists(f)).ToArray();
        }

        void List_DragEnter(object sender, DragEventArgs e)
        {
            e.Effect = DropFiles(e).Length > 0 ? DragDropEffects.Copy : DragDropEffects.None;
        }

        /// <summary>把外面的图片拖进来：PNG 直接拷，其它格式存成 PNG，然后刷新列表</summary>
        void List_DragDrop(object sender, DragEventArgs e)
        {
            var files = DropFiles(e);
            if (files.Length == 0) return;
            int n = 0;
            foreach (var f in files)
            {
                try
                {
                    string key = "SnipSpot-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + "-imp";
                    string dst = Path.Combine(Config.HistoryDir, key + ".png");
                    int i = 1;
                    while (File.Exists(dst))
                    {
                        dst = Path.Combine(Config.HistoryDir, key + i + ".png");
                        i++;
                    }
                    if (Path.GetExtension(f).ToLowerInvariant() == ".png")
                        File.Copy(f, dst, false);
                    else
                        using (var img = Image.FromFile(f)) img.Save(dst, System.Drawing.Imaging.ImageFormat.Png);
                    Config.RecordRecent(dst, 0, 0, 1f);   // 不登记的话列表里根本不会出现
                    n++;
                }
                catch (Exception ex) { CrashLog.Report("拖入截屏", ex, false); }
            }
            if (n > 0)
            {
                CrashLog.Note("面板拖入 " + n + " 张");
                Reload();
                onChanged?.Invoke();
            }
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
            menu.Items.Add("反选（Ctrl+I）", null, (s2, e2) => InvertSelection());
            menu.Items.Add("拷贝文件路径", null, (s2, e2) =>
            {
                try
                {
                    Clipboard.SetText(path);
                    CrashLog.Note("面板拷贝路径");
                }
                catch (Exception ex) { CrashLog.Report("拷贝路径", ex, false); }
            });
            if (Path.GetExtension(path).ToLowerInvariant() == ".png")
            {
                var pack = new ToolStripMenuItem("重新压缩");
                pack.DropDownItems.Add("转成 JPEG（质量 80）", null, (s2, e2) => Recompress(path));
                menu.Items.Add(pack);
            }
            else
            {
                menu.Items.Add(new ToolStripMenuItem("已是压缩格式，不再重新压缩") { Enabled = false });
            }
            menu.Items.Add("重命名…", null, (s2, e2) => RenameSelected());
            menu.Items.Add("打标签…", null, (s2, e2) => TagSelected());

            var mine = (Config.Recents.FirstOrDefault(r => string.Equals(r.Path, path, StringComparison.OrdinalIgnoreCase))?.Tags ?? "")
                       .Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Select(t => t.Trim()).Where(t => t.Length > 0).ToArray();
            var tagRoot = new ToolStripMenuItem("标签");
            if (mine.Length == 0)
            {
                tagRoot.DropDownItems.Add(new ToolStripMenuItem("这条还没有标签") { Enabled = false });
            }
            else
            {
                var fsub = new ToolStripMenuItem("按标签筛选");
                var ssub = new ToolStripMenuItem("从选中的摘掉标签");
                foreach (var t0 in mine)
                {
                    var tt = t0;
                    fsub.DropDownItems.Add(tt, null, (s3, e3) =>
                    {
                        tagFilters.Add(tt);
                        Config.HistoryTags = tagFilters.OrderBy(x => x).ToList();
                        Config.Save();
                        Reload();
                    });
                    ssub.DropDownItems.Add(tt, null, (s3, e3) => StripTag(tt));
                }
                tagRoot.DropDownItems.Add(fsub);
                tagRoot.DropDownItems.Add(ssub);
                tagRoot.DropDownItems.Add(new ToolStripSeparator());
            }
            tagRoot.DropDownItems.Add("管理标签…", null, (s3, e3) => ManageTags());
            tagRoot.DropDownItems.Add(new ToolStripSeparator());
            tagRoot.DropDownItems.Add("导出标签清单…", null, (s3, e3) => ExportTagList(false));
            tagRoot.DropDownItems.Add("导出标签清单（含每张图的映射）…", null, (s3, e3) => ExportTagList(true));
            tagRoot.DropDownItems.Add("导入标签清单…", null, (s3, e3) => ImportTagList());
            menu.Items.Add(tagRoot);
            menu.Items.Add(new ToolStripSeparator());
            // 选中的整批活儿放最上面
            int selCount = list.SelectedItems.Count;
            if (selCount > 1)
            {
                menu.Items.Add("导出选中的 " + selCount + " 张到文件夹…", null, (s2, e2) => ExportSelected());
                menu.Items.Add("复制选中的 " + selCount + " 张到剪贴板", null, (s2, e2) => CopySelected());
                menu.Items.Add("拼成一张长图（" + selCount + " 张）…", null, (s2, e2) => StitchSelected());
                menu.Items.Add(new ToolStripSeparator());
            }
            else
            {
                menu.Items.Add("导出到文件夹…", null, (s2, e2) => ExportSelected());
                menu.Items.Add("复制图片到剪贴板", null, (s2, e2) => CopySelected());
                menu.Items.Add(new ToolStripSeparator());
            }
            int dayCount = DayExport.Days(SelectedPaths()).Count;
            menu.Items.Add(dayCount > 1 ? "按天导出 PDF（" + dayCount + " 天）…" : "把这一天导出成 PDF…",
                           null, (s2, e2) => ExportDayPdf());
            menu.Items.Add(dayCount > 1 ? "按天打包 zip（" + dayCount + " 天）…" : "把这一整天打包成 zip…",
                           null, (s2, e2) => ZipDay());
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("贴回屏幕", null, (s2, e2) => onPin?.Invoke(path));
            if (File.Exists(backup))
            {
                menu.Items.Add("贴回原图（未标注）", null, (s2, e2) => onPinOriginal?.Invoke(path));
                menu.Items.Add("用原图替换这条历史（去掉标注）", null, (s2, e2) =>
                {
                    onReplaceOriginal?.Invoke(path);
                    Reload();
                    onChanged?.Invoke();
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