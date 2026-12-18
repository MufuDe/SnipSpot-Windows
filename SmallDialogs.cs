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
}