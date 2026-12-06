using System;
using System.Drawing;
using System.Windows.Forms;
using AnkenDesk.Core;

namespace AnkenDesk.App
{
    internal sealed class MemoryDecisionEvidenceForm : Form
    {
        public MemoryDecisionEvidenceForm(MemoryDecisionEvidence evidence, string projectName)
        {
            UiStyle.Apply(this); Text = "記憶の出典を確認"; ClientSize = new Size(1040, 760);
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16), ColumnCount = 1, RowCount = 2 };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 105)); layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            var at = DateTimeOffset.Now;
            layout.Controls.Add(new Label { Dock = DockStyle.Fill, Text = "案件: " + projectName + "\r\n記憶: " + evidence.Memory.Title
                + "\r\n" + (evidence.HasLaterDecision ? "元判断以降に更新あり。作成当時の判断と最新判断の対象範囲を確認する。" : "元判断以降の更新なし。")
                + "\r\n表示時点の保存済み記録。編集途中の内容は含めず、記憶・採否の変更やAI通信は行わない。" }, 0, 0);
            var tabs = new TabControl { Dock = DockStyle.Fill };
            Add("1 保存済み記憶", evidence.MemoryText(at));
            Add("2 元の相談全文", evidence.Consultation.Transcript());
            Add("3 当時の判断と最新判断", evidence.DecisionText());
            if (evidence.HasLaterDecision) tabs.SelectedIndex = 2;
            layout.Controls.Add(tabs, 0, 1); Controls.Add(layout);
            void Add(string title, string text)
            {
                var page = new TabPage(title) { Padding = new Padding(8) };
                page.Controls.Add(new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, Text = text,
                    ScrollBars = ScrollBars.Both, WordWrap = false }); tabs.TabPages.Add(page);
            }
        }
    }
}
