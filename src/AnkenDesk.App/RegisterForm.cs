using System;
using System.Linq;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using AnkenDesk.Core;

namespace AnkenDesk.App
{
    /// <summary>案件を登録する（HANDOFF.md §5.4）。フォルダ名と15個のサブフォルダを確認してから、フォルダを作ってDBに保存する。</summary>
    internal sealed class RegisterForm : Form
    {
        private static readonly string[] BasicItemNames = QuoteRequestItems.BasicNames;
        private static readonly string[] ExtraItemNames = QuoteRequestItems.ExtraNames;
        private static readonly string[] MultilineItems = { "検査内容", "備考" };
        private static readonly string[] QuantityKinds = { "試作", "量産", "年間見込数" };
        private static readonly string[] QuantityUnits = { "個/Lot", "個", "個/年" };

        private sealed class QtyRow
        {
            public Panel Panel = null!;
            public ComboBox Kind = null!;
            public NumericUpDown Qty = null!;
            public ComboBox Unit = null!;
        }

        private readonly AppServices _services;
        private readonly AnkenRegistrar _registrar;

        private readonly ComboBox _client = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly DateTimePicker _requestDate = new DateTimePicker { Format = DateTimePickerFormat.Short };
        private readonly TextBox _part = new TextBox();
        private readonly TextBox _partName = new TextBox();
        private readonly TextBox _note = new TextBox();
        private readonly DateTimePicker _dueDate = new DateTimePicker { Format = DateTimePickerFormat.Short };
        private readonly FlowLayoutPanel _qtyRows = new FlowLayoutPanel();
        private readonly List<QtyRow> _qtyList = new List<QtyRow>();
        private readonly Dictionary<string, TextBox> _items = new Dictionary<string, TextBox>();
        private readonly Panel _extraPanel = new Panel();

        private readonly Label _pathLabel = new Label();
        private readonly Label _warn = new Label();
        private readonly Button _register;
        private readonly ListBox _dropList = new ListBox();
        private readonly List<string> _dropFiles = new List<string>();

        private readonly long? _templateAnkenId;
        private readonly StagedClientMail? _staged;
        private readonly SalesProject? _parentProject;
        private readonly ProjectPart? _sourcePart;
        private readonly Label _autoNote = new Label();
        private bool _itemsTouched;
        private bool _autoFill;

        /// <param name="templateAnkenId">元にする案件（数量・項目・調達先を引き継ぐ。品番と備考は空にする）。</param>
        /// <param name="staged">客先の依頼メール（取り出し済み）から登録する。依頼日・品番の候補・添付が入った状態で開く。</param>
        /// <param name="parentProject">新しい品番別見積を登録時に関連付ける営業案件。</param>
        /// <param name="sourcePart">見積の登録完了時に置き換える、同じ営業案件の登録済み品番。</param>
        public RegisterForm(AppServices services, long? templateAnkenId = null, StagedClientMail? staged = null,
            SalesProject? parentProject = null, ProjectPart? sourcePart = null)
        {
            _services = services;
            _templateAnkenId = templateAnkenId;
            _staged = staged;
            _parentProject = parentProject;
            _sourcePart = sourcePart;
            _registrar = services.CreateRegistrar();
            UiStyle.Apply(this);
            Text = parentProject == null ? "案件を登録" : (sourcePart == null ? "品番を登録　｜　" : "登録済みの品番で見積を作る　｜　") + parentProject.Name;
            ClientSize = new Size(1180, 780);

            var title = new Label
            {
                Text = templateAnkenId.HasValue ? "案件を登録（既存の案件を元に）" : "案件を登録",
                Font = new Font("BIZ UDPGothic", 18F, FontStyle.Bold),
                Left = 16, Top = 12, Width = 400, Height = 40,
            };
            if (parentProject != null)
            {
                title.Text = sourcePart == null ? "親案件に品番を登録　｜　" + parentProject.Name : Text;
                title.Width = 1120;
                title.AutoEllipsis = true;
            }

            var left = new FlowLayoutPanel
            {
                Left = 16, Top = 60, Width = 720, Height = 640,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                AutoScroll = true,
                BackColor = Color.White,
                Padding = new Padding(12),
            };
            left.Controls.Add(BuildBasicBlock());
            left.Controls.Add(BuildQuantityBlock());
            left.Controls.Add(BuildItemsBlock());

            var right = BuildPreviewBlock();

            var cancel = UiStyle.CreateButton("キャンセル", false, 140);
            cancel.Left = 760; cancel.Top = 724;
            cancel.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            cancel.Click += (s, e) => DialogResult = DialogResult.Cancel;

            _register = UiStyle.CreateButton("登録してフォルダを作成", true, 260);
            _register.Left = 908; _register.Top = 724;
            _register.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            _register.Click += (s, e) => DoRegister();

            _autoNote.SetBounds(440, 6, 724, 50);
            _autoNote.ForeColor = Color.FromArgb(90, 96, 100);
            Controls.AddRange(new Control[] { title, _autoNote, left, right, cancel, _register });
            AcceptButton = _register;
            CancelButton = cancel;

            _requestDate.Value = DateTime.Today;
            _dueDate.Value = DateTime.Today.AddDays(7);
            LoadClients();
            AddQuantityRow("試作", 1, "個/Lot");
            foreach (var box in _items.Values)
            {
                box.TextChanged += (s, e) =>
                {
                    if (!_autoFill)
                    {
                        _itemsTouched = true;
                    }
                };
            }

            if (_templateAnkenId.HasValue)
            {
                ApplyTemplate(_templateAnkenId.Value);
            }
            else
            {
                ApplyItemsForClient();
            }

            if (_staged != null)
            {
                ApplyStagedMail(_staged);
                FormClosed += (s, e) => _staged.Dispose();
            }

            if (_sourcePart != null)
            {
                _part.Text = _sourcePart.PartNumber;
                _partName.Text = _sourcePart.PartName;
                _part.ReadOnly = true;
                _register.Text = "この品番で見積を登録";
            }

            _client.SelectedIndexChanged += (s, e) =>
            {
                if (!_templateAnkenId.HasValue)
                {
                    ApplyItemsForClient();
                }
            };
            _client.SelectedIndexChanged += (s, e) => UpdatePreview();
            _requestDate.ValueChanged += (s, e) => UpdatePreview();
            _part.TextChanged += (s, e) => UpdatePreview();
            _note.TextChanged += (s, e) => UpdatePreview();
            UpdatePreview();
        }

        // ---- 画面の組み立て ----

        private Panel BuildBasicBlock()
        {
            var p = new Panel { Width = 680, Height = 250 };
            p.Controls.Add(Header("基本情報", 0, 0));

            p.Controls.Add(Caption("得意先・種別", 0, 34));
            _client.SetBounds(0, 58, 280, 32);
            p.Controls.Add(_client);
            var manage = UiStyle.CreateButton("管理...", false, 90);
            manage.Left = 286; manage.Top = 54;
            manage.Click += (s, e) =>
            {
                new ClientsForm(_services).ShowDialog(this);
                LoadClients();
            };
            p.Controls.Add(manage);

            p.Controls.Add(Caption("依頼日", 400, 34));
            _requestDate.SetBounds(400, 58, 200, 32);
            p.Controls.Add(_requestDate);

            p.Controls.Add(Caption("品番", 0, 104));
            _part.SetBounds(0, 128, 380, 32);
            p.Controls.Add(_part);

            p.Controls.Add(Caption("品名", 400, 104));
            _partName.SetBounds(400, 128, 270, 32);
            p.Controls.Add(_partName);

            p.Controls.Add(Caption("備考（フォルダ名の末尾に付きます。例: 増面型、可動、Lot5）", 0, 174));
            _note.SetBounds(0, 198, 380, 32);
            p.Controls.Add(_note);

            p.Controls.Add(Caption("回答希望期日", 400, 174));
            _dueDate.SetBounds(400, 198, 200, 32);
            p.Controls.Add(_dueDate);
            return p;
        }

        private Panel BuildQuantityBlock()
        {
            var p = new Panel { Width = 680, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
            var stack = new FlowLayoutPanel
            {
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Dock = DockStyle.Top,
            };
            stack.Controls.Add(Header("見積依頼数量", 0, 0, true));

            _qtyRows.FlowDirection = FlowDirection.TopDown;
            _qtyRows.WrapContents = false;
            _qtyRows.AutoSize = true;
            _qtyRows.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            stack.Controls.Add(_qtyRows);

            var add = UiStyle.CreateButton("数量パターンを追加", false, 240);
            add.Click += (s, e) => AddQuantityRow("試作", 1, "個/Lot");
            stack.Controls.Add(add);

            p.Controls.Add(stack);
            return p;
        }

        private Panel BuildItemsBlock()
        {
            var p = new Panel { Width = 680, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
            var stack = new FlowLayoutPanel
            {
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Dock = DockStyle.Top,
            };
            stack.Controls.Add(Header("見積依頼書に載せる項目", 0, 0, true));
            stack.Controls.Add(FieldTable(BasicItemNames));

            var toggle = UiStyle.CreateButton("ほか" + ExtraItemNames.Length + "項目を入力（" + string.Join("・", ExtraItemNames) + "）", false, 640);
            toggle.Click += (s, e) => _extraPanel.Visible = !_extraPanel.Visible;
            stack.Controls.Add(toggle);

            _extraPanel.AutoSize = true;
            _extraPanel.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            _extraPanel.Visible = false;
            _extraPanel.Controls.Add(FieldTable(ExtraItemNames));
            stack.Controls.Add(_extraPanel);

            p.Controls.Add(stack);
            return p;
        }

        private TableLayoutPanel FieldTable(string[] names)
        {
            var t = new TableLayoutPanel
            {
                ColumnCount = 2,
                RowCount = names.Length,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Width = 650,
            };
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 150));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 490));
            foreach (var name in names)
            {
                var tb = new TextBox { Width = 480, Margin = new Padding(0, 4, 0, 4) };
                if (Array.IndexOf(MultilineItems, name) >= 0)
                {
                    tb.Multiline = true;
                    tb.AcceptsReturn = true;
                    tb.Height = 64;
                    tb.ScrollBars = ScrollBars.Vertical;
                }

                _items[name] = tb;
                t.Controls.Add(new Label { Text = name, AutoSize = false, Width = 146, Height = 32, TextAlign = ContentAlignment.MiddleLeft });
                t.Controls.Add(tb);
            }

            return t;
        }

        private Panel BuildPreviewBlock()
        {
            var p = new Panel
            {
                Left = 752, Top = 60, Width = 412, Height = 640,
                BackColor = Color.White,
                Padding = new Padding(12),
            };
            p.Controls.Add(Header("作成されるフォルダ", 0, 0));

            _pathLabel.SetBounds(0, 36, 388, 92);
            _pathLabel.Font = new Font("BIZ UDPGothic", 12F, FontStyle.Bold);
            _pathLabel.ForeColor = UiStyle.Primary;
            p.Controls.Add(_pathLabel);

            _warn.SetBounds(0, 132, 388, 66);
            _warn.ForeColor = UiStyle.Danger;
            _warn.Font = new Font("BIZ UDPGothic", 11F, FontStyle.Bold);
            p.Controls.Add(_warn);

            var list = new ListBox { Left = 0, Top = 204, Width = 388, Height = 150, IntegralHeight = false, SelectionMode = SelectionMode.None, TabStop = false };
            list.Items.AddRange(FolderNames.Subfolders);
            p.Controls.Add(list);

            p.Controls.Add(new Label { Text = "客先の依頼ファイル（ここへドロップ）", Left = 0, Top = 360, Width = 388, Height = 24 });
            _dropList.SetBounds(0, 386, 388, 108);
            _dropList.IntegralHeight = false;
            _dropList.AllowDrop = true;
            _dropList.DragEnter += (s, e) => e.Effect = e.Data != null && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            _dropList.DragDrop += (s, e) =>
            {
                var dropped = e.Data == null ? null : e.Data.GetData(DataFormats.FileDrop) as string[];
                if (dropped != null)
                {
                    AddDropped(dropped);
                }
            };
            p.Controls.Add(_dropList);

            var addFile = UiStyle.CreateButton("ファイルを追加...", false, 190);
            addFile.Left = 0; addFile.Top = 498;
            addFile.Click += (s, e) =>
            {
                using (var dlg = new OpenFileDialog { Multiselect = true, Title = "客先の依頼ファイルを選ぶ" })
                {
                    if (dlg.ShowDialog(this) == DialogResult.OK)
                    {
                        AddDropped(dlg.FileNames);
                    }
                }
            };
            var removeFile = UiStyle.CreateButton("選んだものを外す", false, 190);
            removeFile.Left = 198; removeFile.Top = 498;
            removeFile.Click += (s, e) =>
            {
                if (_dropList.SelectedIndex >= 0)
                {
                    _dropFiles.RemoveAt(_dropList.SelectedIndex);
                    ShowDropped();
                }
            };
            p.Controls.AddRange(new Control[] { addFile, removeFile });

            var root = new Label
            {
                Left = 0, Top = 546, Width = 388, Height = 80,
                Text = "作成する場所:\r\n" + _services.WorkspaceRoot + (_services.IsDefaultWorkspace ? "（検証用のフォルダ）" : ""),
            };
            p.Controls.Add(root);
            return p;
        }

        private static Label Header(string text, int x, int y, bool withTopMargin = false)
        {
            return new Label
            {
                Text = text,
                Left = x, Top = y, Width = 640, Height = 30,
                Font = new Font("BIZ UDPGothic", 13F, FontStyle.Bold),
                Margin = new Padding(0, withTopMargin ? 12 : 0, 0, 4),
            };
        }

        private static Label Caption(string text, int x, int y)
        {
            return new Label { Text = text, Left = x, Top = y, Width = 380, Height = 22 };
        }

        // ---- 数量の行 ----

        private void AddQuantityRow(string kind, decimal qty, string unit)
        {
            var row = new QtyRow();
            row.Panel = new Panel { Width = 650, Height = 48 };
            row.Kind = new ComboBox { Left = 0, Top = 6, Width = 170, DropDownStyle = ComboBoxStyle.DropDown, Text = kind };
            row.Kind.Items.AddRange(QuantityKinds);
            row.Qty = new NumericUpDown
            {
                Left = 184, Top = 6, Width = 160,
                Minimum = 0, Maximum = 99999999, DecimalPlaces = 0, ThousandsSeparator = true, Value = qty,
            };
            row.Unit = new ComboBox { Left = 358, Top = 6, Width = 130, DropDownStyle = ComboBoxStyle.DropDown, Text = unit };
            row.Unit.Items.AddRange(QuantityUnits);
            var del = UiStyle.CreateButton("削除", false, 100);
            del.Left = 502; del.Top = 2;
            del.Click += (s, e) =>
            {
                _qtyList.Remove(row);
                _qtyRows.Controls.Remove(row.Panel);
                row.Panel.Dispose();
            };
            row.Panel.Controls.AddRange(new Control[] { row.Kind, row.Qty, row.Unit, del });
            _qtyList.Add(row);
            _qtyRows.Controls.Add(row.Panel);
        }

        // ---- 状態の更新 ----

        private void LoadClients()
        {
            var selected = _client.SelectedItem as Client;
            _client.DisplayMember = "Name";
            var clients = _services.Db.ListClients();
            _client.DataSource = _sourcePart != null && _parentProject?.CustomerId is long customerId
                ? clients.Where(c => c.CustomerId == customerId).ToList() : clients.ToList();
            if (selected != null)
            {
                foreach (Client c in _client.Items)
                {
                    if (c.Id == selected.Id)
                    {
                        _client.SelectedItem = c;
                    }
                }
            }
        }

        // 登録できない理由があれば文字で返す（登録ボタンも使えなくする）。
        private string UpdatePreview()
        {
            var client = _client.SelectedItem as Client;
            var part = _part.Text.Trim();
            string problem = "";

            if (client == null)
            {
                _pathLabel.Text = "（得意先・種別が未登録です）";
                problem = "得意先・種別がありません。「管理...」から登録してください。";
            }
            else if (part.Length == 0)
            {
                _pathLabel.Text = client.Name + "\r\n（品番を入力してください）";
                problem = "品番を入力してください。";
            }
            else
            {
                var rel = AnkenRegistrar.RelativePath(client, _requestDate.Value, part, _note.Text);
                _pathLabel.Text = rel.Replace(Path.DirectorySeparatorChar.ToString(), "\r\n  └ ");
                if (!Directory.Exists(_services.WorkspaceRoot))
                {
                    problem = "Work spaceのフォルダが見つかりません。設定で場所を確認してください。";
                }
                else if (_registrar.FolderExists(rel))
                {
                    problem = "同じ名前のフォルダが既にあります。備考などを変えてください。";
                }
                else if (_registrar.FullPath(rel).Length > 190)
                {
                    // この下に「5.調達先見積もり\メール\…」などが続くので、案件フォルダの時点で長いと、中のファイルが保存できなくなる。
                    problem = "フォルダのパスが長すぎます（" + _registrar.FullPath(rel).Length + "文字。Windowsの制限のため、190文字以内に）。備考を短くしてください。";
                }
            }

            _warn.Text = problem.Length == 0 ? "" : "警告: " + problem;
            _register.Enabled = problem.Length == 0;
            return problem;
        }

        // 見積依頼書の項目を、同じ得意先・種別の直近の案件のものにする（無ければ既定値）。手で直した後は、上書きしない。
        private void ApplyItemsForClient()
        {
            if (_itemsTouched)
            {
                return;
            }

            var client = _client.SelectedItem as Client;
            var latest = client == null ? null : _services.Db.LatestAnkenOfClient(client.Id, 0);
            var values = latest != null ? _services.Db.GetItems(latest.Id) : _services.Db.GetItemDefaults();
            FillItems(values);
            _autoNote.Text = latest != null
                ? "見積依頼書の項目は、同じ得意先・種別の直近の案件（" + latest.PartNumber + "）のものを入れました。直してから登録できます。"
                : "見積依頼書の項目は、既定値を入れました。";
        }

        private void FillItems(IReadOnlyDictionary<string, string> values)
        {
            _autoFill = true;
            try
            {
                foreach (var kv in _items)
                {
                    string v;
                    kv.Value.Text = values.TryGetValue(kv.Key, out v) ? v.Replace("\r\n", "\n").Replace("\n", "\r\n") : "";
                }
            }
            finally
            {
                _autoFill = false;
            }
        }

        // 客先の依頼メールから: 依頼日はメールの日付、品番は件名から拾った候補の先頭、添付は依頼ファイルの欄に入れる。
        private void ApplyStagedMail(StagedClientMail staged)
        {
            _requestDate.Value = staged.Mail.ReceivedAt.Date;
            _dueDate.Value = _requestDate.Value.AddDays(7);
            var guesses = PartNumberGuess.FromSubject(staged.Mail.Subject);
            if (guesses.Count > 0)
            {
                _part.Text = guesses[0];
            }

            AddDropped(staged.AttachmentPaths);
            _autoNote.Text = "客先メール「" + staged.Mail.Subject + "」から登録します。"
                + (guesses.Count > 0 ? "品番の候補: " + string.Join(" / ", guesses) + "（先頭を入れました。違えば直してください）。" : "件名から品番を拾えませんでした。品番を入力してください。")
                + (staged.Errors.Count > 0 ? "　※一部取り出せませんでした: " + staged.Errors.Count + " 件" : "");
            _part.Select();
        }

        // 元にする案件の、得意先・品名・数量・項目を入れる。品番と備考は新しく入力する。
        private void ApplyTemplate(long ankenId)
        {
            var src = _services.Db.LoadAnkenInput(ankenId);
            foreach (Client c in _client.Items)
            {
                if (c.Id == src.ClientId)
                {
                    _client.SelectedItem = c;
                }
            }

            _partName.Text = src.PartName;
            foreach (var r in _qtyList.ToList())
            {
                _qtyRows.Controls.Remove(r.Panel);
                r.Panel.Dispose();
            }

            _qtyList.Clear();
            foreach (var q in src.Quantities)
            {
                AddQuantityRow(q.Kind, q.Quantity, q.Unit);
            }

            FillItems(src.Items);
            _itemsTouched = true;
            _autoNote.Text = "「" + Home.Title(_services.Db.GetAnken(ankenId)!) + "」の数量・項目・調達先を引き継ぎました。品番と備考を入力してください。";
            _part.Select();
        }

        // ---- 客先の依頼ファイル ----

        private void AddDropped(IEnumerable<string> paths)
        {
            foreach (var path in paths)
            {
                if (File.Exists(path) && !_dropFiles.Contains(path, StringComparer.OrdinalIgnoreCase))
                {
                    _dropFiles.Add(path);
                }
            }

            ShowDropped();
        }

        private void ShowDropped()
        {
            _dropList.Items.Clear();
            foreach (var f in _dropFiles)
            {
                var name = Path.GetFileName(f);
                _dropList.Items.Add(name + "　→　" + RequestFiles.TargetSubfolder(name));
            }
        }

        // ---- 登録 ----

        private void DoRegister()
        {
            if (UpdatePreview().Length != 0)
            {
                return;
            }

            if (_dueDate.Value.Date < _requestDate.Value.Date)
            {
                MessageBox.Show(this, "回答希望期日が、依頼日より前になっています。", "案件を登録", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            var client = (Client)_client.SelectedItem;
            var input = new AnkenInput
            {
                ClientId = client.Id,
                RequestDate = _requestDate.Value.Date,
                PartNumber = _part.Text,
                PartName = _partName.Text,
                Note = _note.Text,
                ReplyDueDate = _dueDate.Value.Date,
            };
            foreach (var q in _qtyList)
            {
                input.Quantities.Add(new QuantityPattern { Kind = q.Kind.Text.Trim(), Quantity = q.Qty.Value, Unit = q.Unit.Text.Trim() });
            }

            foreach (var kv in _items)
            {
                input.Items[kv.Key] = kv.Value.Text;
            }

            try
            {
                var rec = _sourcePart == null ? _registrar.Register(input, _parentProject?.Id) : _registrar.RegisterProjectPart(input, _sourcePart);
                if (_templateAnkenId.HasValue)
                {
                    // 元の案件の調達先を、依頼前の状態（日付・単価なし）で加える。
                    foreach (var sup in _services.Db.ListAnkenSuppliers(_templateAnkenId.Value))
                    {
                        _services.Db.AddSupplierToAnken(rec.Id, sup.SupplierId);
                    }
                }

                var msg = "登録しました。\r\n\r\n" + _registrar.FullPath(rec.FolderPath);
                if (_parentProject != null)
                    msg += "\r\n\r\n親案件「" + _parentProject.Name + "」に追加しました。";
                if (_sourcePart != null)
                    msg += "\r\nこの品番は「見積のある品番」に移りました。";
                var icon = MessageBoxIcon.Information;
                if (_dropFiles.Count > 0)
                {
                    var copied = RequestFiles.CopyInto(_registrar.FullPath(rec.FolderPath), _dropFiles);
                    var failed = copied.Where(c => c.Destination == null).ToList();
                    ThumbnailService.WarmAsync(copied.Where(c => c.Destination != null).Select(c => c.Destination!)); // 画像を先に作っておく
                    msg += "\r\n\r\n依頼ファイルを " + (copied.Count - failed.Count) + " 件コピーしました。";
                    if (failed.Count > 0)
                    {
                        icon = MessageBoxIcon.Warning;
                        msg += "\r\nコピーできなかったもの:\r\n" + string.Join("\r\n", failed.Select(f => Path.GetFileName(f.Source) + "（" + f.Error + "）"));
                    }
                }

                if (_staged != null)
                {
                    // 客先メールの .msg を 1. へ、本文をメモへ、記録（種別「客先」）へ。添付は、上で振り分けてコピー済み。
                    var recorded = ClientMailImporter.RecordStaged(_services.Db, rec, _registrar.FullPath(rec.FolderPath), _staged.Mail, _staged.MsgPath, _staged.Body, DateTime.Now);
                    msg += "\r\n客先メールを記録しました" + (recorded.MsgPath != null ? "（.msg・" : "（") + (recorded.NoteRecorded ? "内容のメモ）。" : "）。");
                    if (recorded.Errors.Count > 0)
                    {
                        icon = MessageBoxIcon.Warning;
                        msg += "\r\n" + string.Join("\r\n", recorded.Errors);
                    }
                }

                MessageBox.Show(this, msg, "案件を登録", MessageBoxButtons.OK, icon);
                DialogResult = DialogResult.OK;
            }
            catch (DuplicateFolderException)
            {
                UpdatePreview();
                MessageBox.Show(this, "同じ名前のフォルダが既にあります。備考などを変えてください。", "案件を登録", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidOperationException ||
                ex is ArgumentException || ex is Microsoft.Data.Sqlite.SqliteException)
            {
                MessageBox.Show(this, "登録できませんでした。\r\n\r\n" + ex.Message, "案件を登録", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }
}
