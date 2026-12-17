using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using AnkenDesk.Core;

namespace AnkenDesk.App
{
    internal sealed class ProjectSupplierAssignmentForm : Form
    {
        public int AddedCount { get; private set; }
        public int SelectedCount { get; private set; }

        public ProjectSupplierAssignmentForm(AnkenDb db, ProjectProgress progress, IReadOnlyList<Supplier> suppliers)
        {
            UiStyle.Apply(this);
            Text = "調達先の一括登録";
            ClientSize = new Size(680, 480);
            MinimumSize = new Size(510, 360);
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;

            var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16), ColumnCount = 1, RowCount = 4 };
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 56));
            root.Controls.Add(new Label { Dock = DockStyle.Fill, Text = progress.Project.Name
                + "\r\n調達先を1社選び、割り当てる見積にチェックを入れる。" }, 0, 0);
            var supplier = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList,
                DisplayMember = nameof(Supplier.Name), AccessibleName = "調達先" };
            supplier.DataSource = suppliers.ToList();
            supplier.SelectedIndex = -1;
            var supplierRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2 };
            supplierRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 75));
            supplierRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            supplierRow.Controls.Add(new Label { Dock = DockStyle.Fill, Text = "調達先" }, 0, 0);
            supplierRow.Controls.Add(supplier, 1, 0);
            root.Controls.Add(supplierRow, 0, 1);

            var quotes = new CheckedListBox { Dock = DockStyle.Fill, CheckOnClick = true, HorizontalScrollbar = true,
                IntegralHeight = false, AccessibleName = "割り当てる見積" };
            var ordered = progress.Quotes.Select(row => row.Anken).OrderBy(quote => quote.PartNumber).ThenBy(quote => quote.Id).ToArray();
            foreach (var quote in ordered)
                quotes.Items.Add(quote.PartNumber + "　" + quote.PartName + "　（" + quote.ClientName + "）");
            root.Controls.Add(quotes, 0, 2);

            var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
            var cancel = UiStyle.CreateButton("キャンセル", false, 110);
            cancel.DialogResult = DialogResult.Cancel;
            CancelButton = cancel;
            var add = UiStyle.CreateButton("選んだ見積に登録", true, 170);
            add.Enabled = false;
            supplier.SelectedIndexChanged += (s, e) => add.Enabled = supplier.SelectedIndex >= 0 && quotes.CheckedIndices.Count > 0;
            quotes.ItemCheck += (s, e) =>
            {
                var checkedCount = quotes.CheckedIndices.Count;
                if (e.CurrentValue == CheckState.Checked) checkedCount--;
                if (e.NewValue == CheckState.Checked) checkedCount++;
                add.Enabled = supplier.SelectedIndex >= 0 && checkedCount > 0;
            };
            add.Click += (s, e) =>
            {
                if (!(supplier.SelectedItem is Supplier selected)) return;
                var ids = quotes.CheckedIndices.Cast<int>().Select(index => ordered[index].Id).ToArray();
                try
                {
                    AddedCount = db.AddSupplierToProjectQuotes(progress.Project.Id, selected.Id, ids);
                    SelectedCount = ids.Length;
                    DialogResult = DialogResult.OK;
                }
                catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException || ex is Microsoft.Data.Sqlite.SqliteException)
                {
                    MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            };
            actions.Controls.Add(cancel);
            actions.Controls.Add(add);
            root.Controls.Add(actions, 0, 3);
            Controls.Add(root);
        }
    }
}
