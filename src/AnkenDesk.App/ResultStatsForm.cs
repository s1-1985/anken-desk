using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using AnkenDesk.Core;

namespace AnkenDesk.App
{
    /// <summary>
    /// 勝敗・粗利の集計（得意先別・調達先別・月別・失注理由）。依頼日が期間内の案件を数える。
    /// 営業案件の結果（得意先別・種類別）と理由・教訓の一覧も出す。こちらは完了日が期間内の営業案件を数える。
    /// </summary>
    internal sealed class ResultStatsForm : Form
    {
        private readonly AppServices _services;
        private readonly ComboBox _period = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly Label _overall = new Label();
        private readonly TabControl _tabs = new TabControl();
        private readonly ListView _client = NewRows("得意先");
        private readonly ListView _supplier = NewRows("調達先（受注で選んだ先）");
        private readonly ListView _month = NewRows("依頼月");
        private readonly ListView _reasons = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, GridLines = true };
        private readonly ListView _projectCustomer = NewOutcomeRows("得意先（会社）");
        private readonly ListView _projectKind = NewOutcomeRows("種類");
        private readonly ListView _lessons = new ListView { View = View.Details, FullRowSelect = true, GridLines = true, ShowItemToolTips = true };
        private readonly Label _projectOverall = new Label { Dock = DockStyle.Top, Height = 52 };
        private int _firstProjectTab = int.MaxValue;

        public ResultStatsForm(AppServices services)
        {
            _services = services;
            UiStyle.Apply(this);
            Text = "勝敗・粗利の集計";
            ClientSize = new Size(1040, 640);

            Controls.Add(new Label { Text = "勝敗・粗利の集計", Font = new Font("BIZ UDPGothic", 18F, FontStyle.Bold), Left = 16, Top = 10, Width = 500, Height = 40 });
            // 品番の見積のタブは依頼日、営業案件のタブは完了日で期間を絞る。見出しを、選んでいるタブに合わせる。
            var periodCaption = new Label { Text = "期間（依頼日）", Left = 16, Top = 62, Width = 120, Height = 28 };
            Controls.Add(periodCaption);
            _tabs.SelectedIndexChanged += (s, e) => periodCaption.Text = _tabs.SelectedIndex >= _firstProjectTab ? "期間（完了日）" : "期間（依頼日）";
            _period.SetBounds(140, 58, 220, 32);
            _period.Items.AddRange(new object[] { "すべて", "今年", "昨年", "直近12か月" });
            _period.SelectedIndex = 0;
            _period.SelectedIndexChanged += (s, e) => Reload();
            Controls.Add(_period);

            _overall.SetBounds(16, 100, 1008, 56);
            _overall.Font = new Font("BIZ UDPGothic", 12F, FontStyle.Bold);
            Controls.Add(_overall);
            Controls.Add(new Label
            {
                Text = "受注率 = 受注 ÷（受注＋失注）。保留・進行中は含めません。粗利率は、提出単価と仕入単価（選んだ調達先）がそろった数量の平均です。",
                Left = 16, Top = 158, Width = 1008, Height = 26, ForeColor = Color.FromArgb(90, 96, 100),
            });

            _reasons.Columns.Add("失注・保留の理由", 420);
            _reasons.Columns.Add("件数", 100);
            AddTab("得意先別", _client);
            AddTab("調達先別", _supplier);
            AddTab("月別", _month);
            AddTab("失注・保留の理由", _reasons);
            _lessons.Columns.Add("完了日", 100);
            _lessons.Columns.Add("得意先", 130);
            _lessons.Columns.Add("案件", 230);
            _lessons.Columns.Add("種類", 90);
            _lessons.Columns.Add("結果", 110);
            _lessons.Columns.Add("理由", 250);
            _lessons.Columns.Add("教訓", 250);
            _firstProjectTab = _tabs.TabPages.Count;
            AddProjectTab("営業案件の結果（得意先別）", _projectCustomer, true);
            AddProjectTab("営業案件の結果（種類別）", _projectKind, false);
            AddProjectTab("営業案件の理由・教訓", _lessons, false);
            var openLesson = UiStyle.CreateButton("選んだ案件を開く", false, 180);
            openLesson.Click += (s, e) => OpenLessonProject();
            var lessonActions = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 46 };
            lessonActions.Controls.Add(openLesson);
            _lessons.Parent!.Controls.Add(lessonActions);
            _lessons.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.Handled = true; OpenLessonProject(); } };
            _lessons.DoubleClick += (s, e) =>
            {
                if (_lessons.SelectedItems.Count == 1 && _lessons.SelectedItems[0].Tag is ClosedProject c)
                {
                    MessageBox.Show(this, c.Path + "（" + c.CustomerLabel + "）\r\n結果：" + c.Outcome + "\r\n\r\n理由：\r\n" + c.Reason + "\r\n\r\n教訓：\r\n" + c.Lesson,
                        "営業案件の理由・教訓", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            };
            _tabs.SetBounds(16, 190, 1008, 380);
            _tabs.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
            Controls.Add(_tabs);

            var close = UiStyle.CreateButton("閉じる", false, 140);
            close.Left = 884; close.Top = 580;
            close.Anchor = AnchorStyles.Right | AnchorStyles.Bottom;
            close.Click += (s, e) => Close();
            Controls.Add(close);
            CancelButton = close;
            Reload();
        }

        private void AddTab(string title, Control c)
        {
            var page = new TabPage(title);
            c.Dock = DockStyle.Fill;
            page.Controls.Add(c);
            _tabs.TabPages.Add(page);
        }

        // 営業案件のタブ。上に注記（期間は完了日で絞ること）を付ける。
        // 理由・教訓の一覧で選んだ営業案件の、案件画面を開く（PROJECT_CLOSURE.md）。
        private void OpenLessonProject()
        {
            if (_lessons.SelectedItems.Count != 1 || !(_lessons.SelectedItems[0].Tag is ClosedProject c))
            {
                MessageBox.Show(this, "開く案件を1つ選んでください。", "営業案件の理由・教訓", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            var id = c.Project.Id;
            if (_services.Db.GetSalesProject(id) == null)
            {
                MessageBox.Show(this, "その案件は見つかりません。一覧を読み直してください。", "営業案件の理由・教訓", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            var navigate = _services.NavigateToSalesProject;
            if (navigate == null) return;
            BeginInvoke(new Action(() => navigate(id))); // 押したボタンの画面を、その処理中に片づけない
        }

        private void AddProjectTab(string title, ListView list, bool withOverall)
        {
            var page = new TabPage(title);
            list.Dock = DockStyle.Fill;
            page.Controls.Add(list);
            page.Controls.Add(new Label
            {
                Dock = DockStyle.Top,
                Height = list == _lessons ? 44 : 26, // 理由・教訓は説明が長いので、狭い画面では2行に折り返す
                ForeColor = Color.FromArgb(90, 96, 100),
                Text = "完了している営業案件を、完了日（最後に完了にした日）で期間を絞って数えます。成立率 = 成立 ÷（成立＋不成立）。" + (list == _lessons ? "ダブルクリックで全文。Enterか下のボタンで、その案件の画面を開く。" : ""),
            });
            if (withOverall)
            {
                _projectOverall.Font = new Font("BIZ UDPGothic", 11F, FontStyle.Bold);
                page.Controls.Add(_projectOverall);
            }

            _tabs.TabPages.Add(page);
        }

        private static ListView NewOutcomeRows(string first)
        {
            var l = new ListView { View = View.Details, FullRowSelect = true, GridLines = true };
            l.Columns.Add(first, 260);
            l.Columns.Add(ProjectOutcomes.Achieved, 80);
            l.Columns.Add(ProjectOutcomes.NotAchieved, 80);
            l.Columns.Add(ProjectOutcomes.Dropped, 110);
            l.Columns.Add(ProjectOutcomes.Other, 80);
            l.Columns.Add(ProjectOutcomeStats.NoRecord, 130);
            l.Columns.Add("成立率", 100);
            return l;
        }

        private static void FillOutcomes(ListView l, IReadOnlyList<ProjectOutcomeRow> rows)
        {
            l.Items.Clear();
            foreach (var r in rows)
            {
                var item = new ListViewItem(r.Label);
                foreach (var n in new[] { r.Achieved, r.NotAchieved, r.Dropped, r.Other, r.NoRecord })
                {
                    item.SubItems.Add(n.ToString(CultureInfo.InvariantCulture));
                }

                item.SubItems.Add(Pct(r.AchievedRate));
                l.Items.Add(item);
            }
        }

        private void ReloadProjects(DateTime? from, DateTime? to)
        {
            var report = ProjectOutcomeStats.Compute(_services.Db.ListSalesProjects(), _services.Db.ListAllProjectEvents(), from, to);
            var o = report.Overall;
            _projectOverall.Text = "完了した営業案件 " + o.Total + "件：成立 " + o.Achieved + "　不成立 " + o.NotAchieved + "　見送り・中止 " + o.Dropped
                + "　その他 " + o.Other + "　記録なし " + o.NoRecord + "\r\n成立率 " + Pct(o.AchievedRate);
            FillOutcomes(_projectCustomer, report.ByCustomer);
            FillOutcomes(_projectKind, report.ByKind);
            _lessons.Items.Clear();
            foreach (var c in report.Closed)
            {
                var item = new ListViewItem(c.ClosedAt.HasValue ? c.ClosedAt.Value.LocalDateTime.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture) : "（不明）");
                item.SubItems.Add(c.CustomerLabel);
                item.SubItems.Add(c.Path);
                item.SubItems.Add(c.Project.Kind);
                item.SubItems.Add(c.Outcome);
                item.SubItems.Add(OneLine(c.Reason));
                item.SubItems.Add(OneLine(c.Lesson));
                item.ToolTipText = "理由：" + c.Reason + "\r\n教訓：" + c.Lesson;
                item.Tag = c;
                _lessons.Items.Add(item);
            }
        }

        // 一覧の1行に収めるため、改行を空白にする（全文はツールチップで見る）。
        private static string OneLine(string text) => text.Replace("\r\n", " ").Replace('\n', ' ').Replace('\r', ' ');

        private static ListView NewRows(string first)
        {
            var l = new ListView { View = View.Details, FullRowSelect = true, GridLines = true };
            l.Columns.Add(first, 300);
            l.Columns.Add("受注", 80);
            l.Columns.Add("失注", 80);
            l.Columns.Add("保留", 80);
            l.Columns.Add("進行中", 80);
            l.Columns.Add("受注率", 100);
            l.Columns.Add("平均粗利率", 120);
            return l;
        }

        private static string Pct(decimal? v)
        {
            return v.HasValue ? v.Value.ToString("0.0", CultureInfo.InvariantCulture) + "%" : "－";
        }

        private static void Fill(ListView l, IReadOnlyList<ResultStatRow> rows)
        {
            l.Items.Clear();
            foreach (var r in rows)
            {
                var item = new ListViewItem(r.Label);
                item.SubItems.Add(r.Won.ToString(CultureInfo.InvariantCulture));
                item.SubItems.Add(r.Lost.ToString(CultureInfo.InvariantCulture));
                item.SubItems.Add(r.OnHold.ToString(CultureInfo.InvariantCulture));
                item.SubItems.Add(r.Open.ToString(CultureInfo.InvariantCulture));
                item.SubItems.Add(Pct(r.WinRate));
                item.SubItems.Add(Pct(r.AverageMargin));
                l.Items.Add(item);
            }
        }

        private void Reload()
        {
            DateTime? from = null, to = null;
            var today = DateTime.Today;
            switch (_period.SelectedIndex)
            {
                case 1: from = new DateTime(today.Year, 1, 1); to = new DateTime(today.Year, 12, 31); break;
                case 2: from = new DateTime(today.Year - 1, 1, 1); to = new DateTime(today.Year - 1, 12, 31); break;
                case 3: from = today.AddMonths(-12); to = today; break;
            }

            var report = ResultStats.Compute(_services.Db, from, to);
            var o = report.Overall;
            _overall.Text = "受注 " + o.Won + "件　失注 " + o.Lost + "件　保留 " + o.OnHold + "件　進行中 " + o.Open + "件\r\n受注率 " + Pct(o.WinRate) + "　平均粗利率 " + Pct(o.AverageMargin);
            Fill(_client, report.ByClient);
            Fill(_supplier, report.BySupplier);
            Fill(_month, report.ByMonth);
            _reasons.Items.Clear();
            foreach (var kv in report.LossReasons)
            {
                var item = new ListViewItem(kv.Key);
                item.SubItems.Add(kv.Value.ToString(CultureInfo.InvariantCulture) + "件");
                _reasons.Items.Add(item);
            }

            ReloadProjects(from, to);
        }
    }
}
