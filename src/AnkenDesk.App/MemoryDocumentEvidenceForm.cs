using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Windows.Forms;
using AnkenDesk.Core;

namespace AnkenDesk.App
{
    internal sealed class MemoryDocumentEvidenceForm : Form
    {
        private readonly DataGridView _grid = new DataGridView { Dock = DockStyle.Fill, AutoGenerateColumns = false, ReadOnly = true,
            AllowUserToAddRows = false, AllowUserToDeleteRows = false, MultiSelect = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect, RowHeadersVisible = false };
        private readonly Func<MemoryDocumentSource, string> _resolve;
        public MemoryDocumentEvidenceForm(MemoryDocumentEvidence evidence, string projectName, AnkenDb db, Func<MemoryDocumentSource, string> resolve)
        {
            _resolve = resolve; UiStyle.Apply(this); Text = "記憶の根拠資料を確認"; ClientSize = new Size(1080, 700);
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16), ColumnCount = 1, RowCount = 5 };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 100)); layout.RowStyles.Add(new RowStyle(SizeType.Percent, 70));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 28)); layout.RowStyles.Add(new RowStyle(SizeType.Percent, 30)); layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 60));
            layout.Controls.Add(new Label { Dock = DockStyle.Fill, Text = "案件: " + projectName + "\r\n保存済み記憶: " + evidence.Memory.Title + " / 版 " + evidence.Memory.Revision
                + "\r\n根拠に指定した受領記録だけを表示する。本文の抽出・解析は行わず、原本の存在とハッシュを検証する。"
                + "\r\n現在の関連解除や分類変更と、記憶に残した過去の根拠を分ける。原本を実行せずExplorerで保存場所を表示する。" }, 0, 0);
            foreach (var p in new[] { new[] { "OriginalName", "元の資料名" }, new[] { "DocumentDate", "資料日" }, new[] { "DateBasis", "日付の由来" },
                new[] { "ReceivedAt", "受領日時" }, new[] { "Category", "現在の分類" }, new[] { "LinkStatus", "現在の関連" } })
                _grid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = p[0], HeaderText = p[1], AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill,
                    SortMode = DataGridViewColumnSortMode.NotSortable });
            _grid.DataSource = evidence.Documents.ToList(); layout.Controls.Add(_grid, 0, 1);
            layout.Controls.Add(new Label { Dock = DockStyle.Fill, Text = evidence.Documents.Count == 0 ? "保存済みの根拠ファイルなし。根拠メモや相談判断の出典を別途確認する。" : "根拠メモ（保存済み）" }, 0, 2);
            layout.Controls.Add(new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Text = evidence.Memory.EvidenceNote }, 0, 3);
            var actions = new FlowLayoutPanel { Dock = DockStyle.Fill }; var button = UiStyle.CreateButton("選択資料の保存場所を表示", true, 260);
            button.Click += (s, e) => OpenLocation(); actions.Controls.Add(button);
            var origin = UiStyle.CreateButton("元メールを確認", false, 180);
            origin.Enabled = evidence.Documents.Count > 0;
            origin.Click += (s, e) =>
            {
                if (!(_grid.CurrentRow?.DataBoundItem is MemoryDocumentSource row)) return;
                try
                {
                    var mail = Background.Run(this, "受領記録と追跡メールの索引を確認しています。", () =>
                    {
                        _resolve(row);
                        return db.FindTrackedMailOrigin(row.ReceiptId);
                    });
                    var details = mail == null ? "この受領記録には追跡メールの索引がありません。" :
                        "件名: " + mail.Subject + "\r\n資料の種類: " + mail.PartKind
                        + "\r\n資料日: " + row.DocumentDate + "（" + row.DateBasis + "）"
                        + "\r\nメール一式の保存: " + (mail.ArchiveComplete ? "完了" : "途中")
                        + "\r\nメール識別キー: " + mail.MailKey;
                    MessageBox.Show(this, details, "元メールの保存情報", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (InvalidOperationException ex)
                { MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            };
            actions.Controls.Add(origin); layout.Controls.Add(actions, 0, 4); Controls.Add(layout);
        }
        private void OpenLocation()
        {
            try
            {
                var row = _grid.CurrentRow?.DataBoundItem as MemoryDocumentSource ?? throw new InvalidOperationException("根拠資料を選んでください。");
                var path = Background.Run(this, "保存済み記憶と根拠原本を再確認しています。", () => _resolve(row));
                Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + path + "\"") { UseShellExecute = true });
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException || ex is IOException || ex is InvalidDataException
                || ex is UnauthorizedAccessException || ex is SerializationException || ex is FormatException || ex is Microsoft.Data.Sqlite.SqliteException || ex is System.ComponentModel.Win32Exception)
            { MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }
    }
}
