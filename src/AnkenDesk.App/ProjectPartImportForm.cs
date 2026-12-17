using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using AnkenDesk.Core;

namespace AnkenDesk.App
{
    internal sealed class ProjectPartImportForm : Form
    {
        private readonly AnkenDb _db;
        private readonly SalesProject _project;
        private readonly TextBox _input = new TextBox
        {
            Dock = DockStyle.Fill, Multiline = true, AcceptsReturn = true, ScrollBars = ScrollBars.Both, WordWrap = false,
            MaxLength = AnkenDb.MaxProjectPartImportTextLength + 1
        };
        private readonly DataGridView _preview = new DataGridView
        {
            Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
            RowHeadersVisible = false, AutoGenerateColumns = false
        };
        private readonly Label _status = new Label { Dock = DockStyle.Fill };
        private readonly Button _save = UiStyle.CreateButton("確認した品番を登録", true, 205);
        private ProjectPartImportPlan? _plan;
        public int AddedCount { get; private set; }

        public ProjectPartImportForm(AnkenDb db, SalesProject project)
        {
            _db = db;
            _project = project;
            UiStyle.Apply(this);
            Text = "複数品番の貼り付け";
            ClientSize = new Size(780, 570);
            MinimumSize = new Size(560, 445);
            ShowInTaskbar = false;

            var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Padding = new Padding(14) };
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 78));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 40));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 60));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 56));
            root.Controls.Add(new Label
            {
                Dock = DockStyle.Fill,
                Text = "登録先  " + ProjectTree.CustomerLabel(project) + " / " + project.Name
                    + "\r\nExcelから「品番」「品名」の順に最大" + AnkenDb.MaxProjectPartImportRows + "行を貼り付けてください。"
                    + "\r\n品番1列でも登録できます。登録済みの品番は一覧に表示して飛ばします。"
            }, 0, 0);
            _input.AccessibleName = "貼り付ける品番と品名";
            root.Controls.Add(_input, 0, 1);
            _preview.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = nameof(ProjectPartImportRow.Line), HeaderText = "行", Width = 48 });
            _preview.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = nameof(ProjectPartImportRow.PartNumber), HeaderText = "品番", Width = 180 });
            _preview.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = nameof(ProjectPartImportRow.PartName), HeaderText = "品名", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
            _preview.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = nameof(ProjectPartImportRow.Status), HeaderText = "処理", Width = 95 });
            root.Controls.Add(_preview, 0, 2);
            root.Controls.Add(_status, 0, 3);

            var actions = new FlowLayoutPanel { Dock = DockStyle.Fill };
            var check = UiStyle.CreateButton("登録内容を確認", false, 150);
            var cancel = UiStyle.CreateButton("キャンセル", false, 108);
            cancel.DialogResult = DialogResult.Cancel;
            CancelButton = cancel;
            check.Click += (s, e) => Check();
            _save.Click += (s, e) => Save();
            actions.Controls.AddRange(new Control[] { check, _save, cancel });
            root.Controls.Add(actions, 0, 4);
            Controls.Add(root);
            _input.TextChanged += (s, e) => ClearPreview();
            ClearPreview();
        }

        private void ClearPreview()
        {
            _plan = null;
            _preview.DataSource = null;
            _save.Enabled = false;
            _status.Text = "貼り付けたら「登録内容を確認」を押してください。";
        }

        private void Check()
        {
            ClearPreview();
            Run(() =>
            {
                _plan = _db.PrepareProjectPartImport(_project, _input.Text);
                _preview.DataSource = _plan.Rows.ToList();
                var count = _plan.Rows.Count(row => !row.AlreadyRegistered);
                _status.Text = "追加 " + count + "件 / 登録済み " + (_plan.Rows.Count - count) + "件";
                _save.Enabled = count > 0;
            });
        }

        private void Save()
        {
            var plan = _plan;
            if (plan == null) return;
            Run(() =>
            {
                AddedCount = _db.ApplyProjectPartImport(plan, DateTimeOffset.Now);
                DialogResult = DialogResult.OK;
            });
        }

        private void Run(Action action)
        {
            try { action(); }
            catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException || ex is Microsoft.Data.Sqlite.SqliteException)
            {
                ClearPreview();
                _status.Text = ex.Message;
            }
        }
    }
}
