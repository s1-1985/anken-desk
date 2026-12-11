using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using AnkenDesk.Core;

namespace AnkenDesk.App
{
    /// <summary>案件の中に、子の案件を追加する（PROJECT_HIERARCHY.md）。得意先は親の案件と同じになる。</summary>
    internal sealed class ChildProjectDialog : Form
    {
        private readonly AppServices _services;
        private readonly SalesProject _parent;
        private readonly TextBox _name = new TextBox { Left = 120, Top = 70, Width = 420, MaxLength = 200 };
        private readonly ComboBox _kind = new ComboBox { Left = 120, Top = 112, Width = 420, MaxLength = 100 };
        private readonly DateTimePicker _due = new DateTimePicker { Left = 120, Top = 154, Width = 200, MinimumSize = new Size(200, 0), Format = DateTimePickerFormat.Custom, CustomFormat = "yyyy/MM/dd", ShowCheckBox = true, Checked = false };

        public ChildProjectDialog(AppServices services, SalesProject parent)
        {
            _services = services;
            _parent = parent;
            UiStyle.Apply(this);
            Text = "この案件の中に案件を追加";
            ClientSize = new Size(560, 270);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MinimizeBox = false;
            MaximizeBox = false;

            var info = new Label
            {
                Text = "親の案件：" + parent.Name + "\r\n得意先：" + ProjectTree.CustomerLabel(parent) + "（親の案件と同じになります）",
                Left = 16, Top = 12, Width = 528, Height = 48,
            };
            _kind.Items.AddRange(_services.Db.ListProjectKinds().Cast<object>().ToArray());
            var ok = UiStyle.CreateButton("追加", true, 120);
            ok.Left = 284; ok.Top = 210;
            ok.Click += (s, e) => Add();
            var cancel = UiStyle.CreateButton("やめる", false, 120);
            cancel.Left = 420; cancel.Top = 210; cancel.DialogResult = DialogResult.Cancel;
            CancelButton = cancel;
            Controls.AddRange(new Control[]
            {
                info,
                new Label { Text = "案件名", Left = 16, Top = 73, Width = 100 }, _name,
                new Label { Text = "種別", Left = 16, Top = 115, Width = 100 }, _kind,
                new Label { Text = "期限", Left = 16, Top = 157, Width = 100 }, _due,
                ok, cancel,
            });
        }

        private void Add()
        {
            try
            {
                DateTime? due = _due.Checked ? _due.Value.Date : (DateTime?)null;
                _services.Db.AddSalesProject(_name.Text, _kind.Text, "", null, _parent.Id, due, DateTimeOffset.Now);
                DialogResult = DialogResult.OK;
                Close();
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException)
            {
                MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
    }
}
