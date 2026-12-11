using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using AnkenDesk.Core;

namespace AnkenDesk.App
{
    /// <summary>
    /// 得意先（会社）と、その下の「得意先・種別」・案件を管理する（PROJECT_HIERARCHY.md 第2段階）。
    /// 得意先・種別の名前は Work space 直下のフォルダ名になる。会社の名前を変えても、得意先・種別の名前・フォルダは変えない。
    /// </summary>
    internal sealed class ClientsForm : Form
    {
        private readonly AppServices _services;
        private readonly Label _notice;
        private readonly ListBox _companies;
        private readonly TextBox _companyName;
        private readonly Label _clientsHeading;
        private readonly ListBox _list;
        private readonly TextBox _name;
        private readonly Label _projectsHeading;
        private readonly ListBox _projects;
        private readonly Label _unassignedHeading;
        private readonly ListBox _unassigned;
        private bool _reloading;

        public ClientsForm(AppServices services)
        {
            _services = services;
            UiStyle.Apply(this);
            Text = "得意先の管理";
            ClientSize = new Size(1040, 660);
            MinimumSize = new Size(900, 600);

            var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 3, Padding = new Padding(12) };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 38F));
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 62F));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var help = new Label
            {
                Text = "得意先（会社）ごとに、「得意先・種別」（Work space直下のフォルダ名）と案件をまとめます。\r\n"
                    + "会社は、得意先・種別の名前の全角スペースより前から自動で作っています。違っていれば、ここで直してください。",
                AutoSize = true, Margin = new Padding(4, 0, 4, 6),
            };
            root.Controls.Add(help, 0, 0);
            root.SetColumnSpan(help, 2);

            _notice = new Label { AutoSize = true, ForeColor = UiStyle.Danger, Margin = new Padding(4, 0, 4, 8), Visible = false };

            // ---- 左：得意先（会社） ----
            var left = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Margin = new Padding(0, 0, 12, 0) };
            left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            left.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            left.Controls.Add(Heading("得意先（会社）"), 0, 0);
            _companies = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false, DisplayMember = nameof(CompanyItem.Display) };
            _companies.SelectedIndexChanged += (s, e) => { if (!_reloading) ShowCompany(); };
            left.Controls.Add(_companies, 0, 1);
            _companyName = new TextBox { Dock = DockStyle.Fill, Margin = new Padding(4, 8, 4, 4) };
            left.Controls.Add(_companyName, 0, 2);

            var addCompany = UiStyle.CreateButton("会社を追加", true, 130);
            addCompany.Click += (s, e) => Run(() => SelectCompanyAfter(_services.Db.AddCustomer(_companyName.Text).Id));
            var renameCompany = UiStyle.CreateButton("名前を変更", false, 130);
            renameCompany.Click += (s, e) => Run(() =>
            {
                var c = SelectedCompany();
                _services.Db.RenameCustomer(c.Id, _companyName.Text);
                SelectCompanyAfter(c.Id);
            });
            var deleteCompany = UiStyle.CreateButton("削除", false, 90);
            deleteCompany.Click += (s, e) => Run(() =>
            {
                var c = SelectedCompany();
                if (Confirm("得意先「" + c.Name + "」を削除します。\r\n（得意先・種別か案件が残っている会社は削除できません）", "削除の確認"))
                {
                    _services.Db.DeleteCustomer(c.Id);
                }
            });
            left.Controls.Add(Row(addCompany, renameCompany, deleteCompany), 0, 3);

            var merge = UiStyle.CreateButton("別の会社へまとめる…", false, 220);
            merge.Click += (s, e) => Run(MergeCompany);
            left.Controls.Add(Row(merge), 0, 4);

            // ---- 右：選んだ会社の得意先・種別と案件 ----
            var tabs = new TabControl { Dock = DockStyle.Fill, Padding = new Point(16, 6) };

            var clientsPage = new TabPage("得意先・種別（フォルダ名）") { BackColor = UiStyle.Background };
            var clients = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Padding = new Padding(8) };
            clients.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            clients.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            clients.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            clients.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            clients.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            _clientsHeading = Heading("");
            clients.Controls.Add(_clientsHeading, 0, 0);
            _name = new TextBox { Dock = DockStyle.Fill, Margin = new Padding(4, 8, 4, 4) };
            _list = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false, DisplayMember = nameof(Client.Name) };
            _list.SelectedIndexChanged += (s, e) =>
            {
                if (_list.SelectedItem is Client c)
                {
                    _name.Text = c.Name;
                }
            };
            clients.Controls.Add(_list, 0, 1);
            clients.Controls.Add(_name, 0, 2);

            // 追加・名前の変更・削除は、従来の「得意先・種別の管理」と同じ。追加すると、左で選んでいる会社に入る。
            var add = UiStyle.CreateButton("追加", true, 120);
            add.Click += (s, e) => Run(() => _services.Db.AddClient(_name.Text, (_companies.SelectedItem as CompanyItem)?.Customer?.Id));
            var rename = UiStyle.CreateButton("名前を変更", false, 140);
            rename.Click += (s, e) => Run(() =>
            {
                var c = Selected();
                _services.Db.RenameClient(c.Id, _name.Text);
            });
            var delete = UiStyle.CreateButton("削除", false, 120);
            delete.Click += (s, e) => Run(() =>
            {
                var c = Selected();
                if (Confirm("「" + c.Name + "」を一覧から削除します。\r\n（フォルダは削除しません）", "削除の確認"))
                {
                    _services.Db.DeleteClient(c.Id);
                }
            });
            var move = UiStyle.CreateButton("別の会社へ移す…", false, 190);
            move.Click += (s, e) => Run(MoveClient);
            clients.Controls.Add(Row(add, rename, delete, move), 0, 3);
            clientsPage.Controls.Add(clients);

            var projectsPage = new TabPage("案件") { BackColor = UiStyle.Background };
            var projects = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 6, Padding = new Padding(8) };
            projects.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            projects.RowStyles.Add(new RowStyle(SizeType.Percent, 55F));
            projects.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            projects.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            projects.RowStyles.Add(new RowStyle(SizeType.Percent, 45F));
            projects.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            _projectsHeading = Heading("");
            projects.Controls.Add(_projectsHeading, 0, 0);
            _projects = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false, DisplayMember = nameof(ProjectItem.Display) };
            projects.Controls.Add(_projects, 0, 1);
            var release = UiStyle.CreateButton("選んだ案件の得意先を未設定に戻す", false, 330);
            release.Click += (s, e) => Run(ReleaseProject);
            projects.Controls.Add(Row(release), 0, 2);
            _unassignedHeading = Heading("");
            _unassignedHeading.Margin = new Padding(4, 14, 4, 4);
            projects.Controls.Add(_unassignedHeading, 0, 3);
            _unassigned = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false, DisplayMember = nameof(ProjectItem.Display) };
            projects.Controls.Add(_unassigned, 0, 4);
            var assign = UiStyle.CreateButton("選んだ案件を、この会社の案件にする", true, 340);
            assign.Click += (s, e) => Run(AssignProject);
            projects.Controls.Add(Row(assign), 0, 5);
            projectsPage.Controls.Add(projects);

            tabs.TabPages.Add(clientsPage);
            tabs.TabPages.Add(projectsPage);

            var right = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = new Padding(0) };
            right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            right.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            right.Controls.Add(_notice, 0, 0);
            right.Controls.Add(tabs, 0, 1);

            root.Controls.Add(left, 0, 1);
            root.Controls.Add(right, 1, 1);

            var close = UiStyle.CreateButton("閉じる", false, 120);
            close.Anchor = AnchorStyles.Right;
            close.Click += (s, e) => Close();
            root.Controls.Add(close, 1, 2);

            Controls.Add(root);

            // 一覧は、画面の大きさが決まってから読む（作った直後に読むと、先頭の行が隠れることがある）。
            Load += (s, e) => Reload(null);
        }

        // ---- 操作 ----

        private void MergeCompany()
        {
            var from = SelectedCompany();
            var into = PickCompany("まとめ先の会社", "「" + from.Name + "」の得意先・種別と案件を、まとめ先の会社へ移します。", from.Id);
            if (into == null)
            {
                return;
            }

            var message = "「" + from.Name + "」を「" + into.Name + "」へまとめます。\r\n\r\n"
                + "・得意先・種別 " + from.ClientCount + "件と、案件 " + from.ProjectCount + "件（子の案件を含む）を「" + into.Name + "」へ移します。\r\n"
                + "・「" + from.Name + "」は一覧から消えます。\r\n"
                + "・得意先・種別の名前とフォルダ、見積の関連付けは変えません。\r\n\r\n"
                + "まとめたあと、元に戻す操作はありません（分けるときは、得意先・種別と案件を1つずつ移し直します）。";
            if (!Confirm(message, "会社をまとめる確認"))
            {
                return;
            }

            _services.Db.MergeCustomer(from.Id, into.Id, DateTimeOffset.Now);
            SelectCompanyAfter(into.Id);
        }

        private void MoveClient()
        {
            var client = Selected();
            var into = PickCompany("移す先の会社", "「" + client.Name + "」を、別の会社の得意先・種別にします。名前とフォルダは変えません。", client.CustomerId);
            if (into == null)
            {
                return;
            }

            _services.Db.AssignClientToCustomer(client.Id, into.Id);
        }

        private void AssignProject()
        {
            var company = SelectedCompany();
            if (!(_unassigned.SelectedItem is ProjectItem item))
            {
                throw new InvalidOperationException("下の「得意先が未設定の案件」から選んでください。");
            }

            // 子の案件にも同じ得意先が付く。関連付けた見積が別の会社のものなら、Coreが拒否する。
            _services.Db.SetSalesProjectCustomer(item.Project.Id, item.Project.Revision, company.Id, DateTimeOffset.Now);
        }

        private void ReleaseProject()
        {
            if (!(_projects.SelectedItem is ProjectItem item))
            {
                throw new InvalidOperationException("上の一覧から案件を選んでください。");
            }

            if (item.Project.ParentId.HasValue)
            {
                throw new InvalidOperationException("子の案件の得意先は、親の案件に合わせます。一番上の案件を選んでください。");
            }

            if (Confirm("「" + item.Project.Name + "」と、その中の子の案件の得意先を、未設定に戻します。", "得意先を外す確認"))
            {
                _services.Db.SetSalesProjectCustomer(item.Project.Id, item.Project.Revision, null, DateTimeOffset.Now);
            }
        }

        // ---- 表示 ----

        private void Reload(long? selectCompany)
        {
            var keep = selectCompany ?? (_companies.SelectedItem as CompanyItem)?.Customer?.Id;
            var customers = _services.Db.ListCustomers();
            var clients = _services.Db.ListClients();
            var items = customers.Select(c => new CompanyItem(c)).ToList();
            var orphans = clients.Count(c => !c.CustomerId.HasValue);
            if (orphans > 0)
            {
                // 通常は起こらない（登録・移行で必ず会社が付く）が、付いていない得意先・種別を見えなくしないため。
                items.Add(new CompanyItem(null, "（会社が未設定の得意先・種別：" + orphans + "件）"));
            }

            _reloading = true;
            try
            {
                _companies.DataSource = null;
                _companies.DataSource = items;
                _companies.DisplayMember = nameof(CompanyItem.Display);
                var index = items.FindIndex(i => i.Customer != null && i.Customer.Id == keep);
                _companies.SelectedIndex = index >= 0 ? index : (items.Count > 0 ? 0 : -1);
            }
            finally
            {
                _reloading = false;
            }

            ShowCompany();
        }

        private void ShowCompany()
        {
            var item = _companies.SelectedItem as CompanyItem;
            var company = item?.Customer;
            _companyName.Text = company?.Name ?? "";
            var all = _services.Db.ListClients();
            var clients = all.Where(c => company == null ? !c.CustomerId.HasValue : c.CustomerId == company.Id).ToList();
            _clientsHeading.Text = company == null
                ? (item == null ? "得意先（会社）がまだありません。追加すると、名前の全角スペースより前の会社に入ります" : "会社が未設定の得意先・種別")
                : "「" + company.Name + "」の得意先・種別：" + clients.Count + "件";
            _list.DataSource = null;
            _list.DataSource = clients;
            _list.DisplayMember = nameof(Client.Name);
            _name.Text = (_list.SelectedItem as Client)?.Name ?? "";

            var projects = _services.Db.ListSalesProjects();
            var mine = company == null ? new List<ProjectItem>() : Tree(projects.Where(p => p.CustomerId == company.Id).ToList());
            _projectsHeading.Text = company == null
                ? "左で会社を選ぶと、その会社の案件を表示します"
                : "「" + company.Name + "」の案件：" + mine.Count + "件（子の案件を含む）";
            _projects.DataSource = null;
            _projects.DataSource = mine;
            _projects.DisplayMember = nameof(ProjectItem.Display);

            // 子の案件は親に合わせるので、一番上の案件だけを並べる。
            var unassigned = projects.Where(p => !p.CustomerId.HasValue && !p.ParentId.HasValue)
                .OrderBy(p => p.IsClosed).ThenBy(p => p.Name, StringComparer.CurrentCulture)
                .Select(p => new ProjectItem(p, 0)).ToList();
            _unassignedHeading.Text = "得意先が未設定の案件：" + unassigned.Count + "件";
            _unassigned.DataSource = null;
            _unassigned.DataSource = unassigned;
            _unassigned.DisplayMember = nameof(ProjectItem.Display);

            _notice.Visible = unassigned.Count > 0;
            _notice.Text = "▲ 得意先が未設定の案件が " + unassigned.Count + "件あります。会社を選び、「案件」タブで設定してください。";
        }

        // 親子の順に並べ、子は字下げする。
        private static List<ProjectItem> Tree(List<SalesProject> projects)
        {
            var result = new List<ProjectItem>();
            var ids = new HashSet<Guid>(projects.Select(p => p.Id));
            var byParent = projects.ToLookup(p => p.ParentId.HasValue && ids.Contains(p.ParentId.Value) ? p.ParentId : null);

            void Add(Guid? parent, int depth)
            {
                foreach (var p in byParent[parent].OrderBy(x => x.IsClosed).ThenBy(x => x.Name, StringComparer.CurrentCulture))
                {
                    result.Add(new ProjectItem(p, depth));
                    Add(p.Id, depth + 1);
                }
            }

            Add(null, 0);
            return result;
        }

        private void SelectCompanyAfter(long id) => Reload(id);

        private Customer SelectedCompany()
        {
            var c = (_companies.SelectedItem as CompanyItem)?.Customer;
            if (c == null)
            {
                throw new InvalidOperationException("左の一覧から得意先（会社）を選んでください。");
            }

            return c;
        }

        private Client Selected()
        {
            var c = _list.SelectedItem as Client;
            if (c == null)
            {
                throw new InvalidOperationException("一覧から選んでください。");
            }

            return c;
        }

        private Customer? PickCompany(string title, string message, long? exclude)
        {
            var choices = _services.Db.ListCustomers().Where(c => c.Id != exclude).ToList();
            if (choices.Count == 0)
            {
                throw new InvalidOperationException("ほかの得意先（会社）がありません。先に会社を追加してください。");
            }

            using (var dialog = new Form())
            {
                UiStyle.Apply(dialog);
                dialog.Text = title;
                dialog.ClientSize = new Size(520, 210);
                dialog.FormBorderStyle = FormBorderStyle.FixedDialog;
                dialog.MinimizeBox = false;
                dialog.MaximizeBox = false;
                var label = new Label { Text = message, Left = 16, Top = 14, Width = 488, Height = 56 };
                var combo = new ComboBox { Left = 16, Top = 78, Width = 488, DropDownStyle = ComboBoxStyle.DropDownList, DisplayMember = nameof(Customer.Name) };
                combo.Items.AddRange(choices.Cast<object>().ToArray());
                combo.SelectedIndex = 0;
                var ok = UiStyle.CreateButton("決定", true, 120);
                ok.Left = 248; ok.Top = 150; ok.DialogResult = DialogResult.OK;
                var cancel = UiStyle.CreateButton("やめる", false, 120);
                cancel.Left = 384; cancel.Top = 150; cancel.DialogResult = DialogResult.Cancel;
                dialog.Controls.AddRange(new Control[] { label, combo, ok, cancel });
                dialog.AcceptButton = ok;
                dialog.CancelButton = cancel;
                return dialog.ShowDialog(this) == DialogResult.OK ? combo.SelectedItem as Customer : null;
            }
        }

        private bool Confirm(string message, string title)
            => MessageBox.Show(this, message, title, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;

        private void Run(Action action)
        {
            try
            {
                action();
                Reload(null);
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException)
            {
                MessageBox.Show(this, ex.Message, "得意先の管理", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                Reload(null);
            }
        }

        private static Label Heading(string text)
            => new Label { Text = text, AutoSize = true, Font = new Font("BIZ UDPGothic", 11F, FontStyle.Bold), Margin = new Padding(4, 0, 4, 6) };

        private static FlowLayoutPanel Row(params Control[] controls)
        {
            var row = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = true, Margin = new Padding(0, 2, 0, 0) };
            row.Controls.AddRange(controls);
            return row;
        }

        private sealed class CompanyItem
        {
            public CompanyItem(Customer customer)
            {
                Customer = customer;
                Display = customer.Name + "（得意先・種別 " + customer.ClientCount + "／案件 " + customer.ProjectCount + "）";
            }

            public CompanyItem(Customer? customer, string display)
            {
                Customer = customer;
                Display = display;
            }

            public Customer? Customer { get; }

            public string Display { get; }
        }

        private sealed class ProjectItem
        {
            public ProjectItem(SalesProject project, int depth)
            {
                Project = project;
                var indent = depth == 0 ? "" : new string('　', depth - 1) + "└ ";
                var kind = string.IsNullOrEmpty(project.Kind) ? "" : "［" + project.Kind + "］";
                var state = project.IsClosed ? "（完了）" : "";
                var children = depth == 0 && project.ChildCount > 0 ? "　子の案件 " + project.ChildCount + "件" : "";
                Display = indent + kind + project.Name + state + children;
            }

            public SalesProject Project { get; }

            public string Display { get; }
        }
    }
}
