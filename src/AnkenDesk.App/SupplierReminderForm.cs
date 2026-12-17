using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using AnkenDesk.Core;
using AnkenDesk.OutlookAccess;

namespace AnkenDesk.App
{
    internal sealed class SupplierReminderForm : Form
    {
        private readonly AppServices _services;
        private readonly Guid _projectId;
        private readonly ComboBox _supplier = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly TextBox _preview = new TextBox
        {
            Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical
        };
        private readonly Label _status = new Label { Dock = DockStyle.Fill };
        private readonly Button _open;

        public SupplierReminderForm(AppServices services, ProjectProgress progress)
        {
            _services = services;
            _projectId = progress.Project.Id;
            UiStyle.Apply(this);
            Text = "調達先別の見積催促";
            ClientSize = new Size(760, 560);
            MinimumSize = new Size(540, 440);
            ShowInTaskbar = false;

            var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16), ColumnCount = 1, RowCount = 5 };
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 56));
            root.Controls.Add(new Label { Dock = DockStyle.Fill, Text = progress.Project.Name
                + "\r\n選んだ調達先の催促対象を1通にまとめる。文面を確認し、送信はOutlookで行う。" }, 0, 0);
            _supplier.AccessibleName = "調達先";
            root.Controls.Add(_supplier, 0, 1);
            root.Controls.Add(_preview, 0, 2);
            root.Controls.Add(_status, 0, 3);

            var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
            var close = UiStyle.CreateButton("閉じる", false, 96);
            close.DialogResult = DialogResult.Cancel;
            CancelButton = close;
            _open = UiStyle.CreateButton("Outlookで下書きを開く", true, 220);
            _open.Click += (s, e) => Run(OpenDraft);
            var refresh = UiStyle.CreateButton("読み直す", false, 105);
            refresh.Click += (s, e) => Run(() => LoadDrafts(CurrentProgress()));
            actions.Controls.Add(close);
            actions.Controls.Add(_open);
            actions.Controls.Add(refresh);
            root.Controls.Add(actions, 0, 4);
            Controls.Add(root);
            _supplier.SelectedIndexChanged += (s, e) => ShowPreview();
            LoadDrafts(progress);
        }

        private ProjectProgress CurrentProgress() =>
            _services.Db.ListProjectProgress(DateTime.Today).SingleOrDefault(p => p.Project.Id == _projectId)
            ?? throw new InvalidOperationException("営業案件が見つかりません。");

        private void LoadDrafts(ProjectProgress progress)
        {
            var selectedId = (_supplier.SelectedItem as Choice)?.Draft.SupplierId;
            _supplier.DataSource = null;
            var drafts = SupplierReminderDraft.ForProject(progress, _services.Db.ListSuppliers())
                .Select(draft => new Choice(draft)).ToList();
            _supplier.DataSource = drafts;
            _supplier.SelectedItem = drafts.FirstOrDefault(choice => choice.Draft.SupplierId == selectedId) ?? drafts.FirstOrDefault();
            ShowPreview();
        }

        private void ShowPreview()
        {
            var draft = (_supplier.SelectedItem as Choice)?.Draft;
            _open.Enabled = draft?.HasValidAddress == true;
            _preview.Text = draft == null ? "" : ("宛先  " + draft.ToAddress + "\n件名  " + draft.Subject + "\n\n" + draft.Body)
                .Replace("\r\n", "\n").Replace("\n", "\r\n");
            _status.Text = draft == null ? "この案件に催促候補はありません。" : draft.HasValidAddress
                ? "対象 " + draft.Count + "件。Outlookで必要に応じて文面を修正できます。"
                : "調達先マスターで有効なメールアドレスを登録してください。";
        }

        private void OpenDraft()
        {
            var draft = (_supplier.SelectedItem as Choice)?.Draft;
            if (draft == null) return;
            Background.Run(this, "Outlookで下書きを開いています。", () =>
            {
                var request = draft.Confirm(CurrentProgress(), _services.Db.ListSuppliers());
                using (var gateway = new OutlookMailGateway()) gateway.OpenDraft(request);
                return true;
            });
        }

        private void Run(Action action)
        {
            try { action(); }
            catch (Exception ex) when (ex is InvalidOperationException || ex is Microsoft.Data.Sqlite.SqliteException)
            { MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }

        private sealed class Choice
        {
            public SupplierReminderDraft Draft { get; }
            public Choice(SupplierReminderDraft draft) { Draft = draft; }
            public override string ToString() => Draft.SupplierName + "（" + Draft.Count + "件）";
        }
    }
}
