using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using AnkenDesk.Core;

namespace AnkenDesk.App
{
    /// <summary>
    /// 既存の案件フォルダを、そのままWindows上の実体として扱う「二重エクスプローラー」画面。
    /// 左で案件、中央で用途別にまとめた実フォルダ、右で実ファイルを見る。D&Dは元を動かさず選択中の実フォルダへコピーする。
    /// </summary>
    internal sealed class WorkspaceExplorerForm : Form
    {
        private readonly AppServices _services;
        private readonly TextBox _search = new TextBox { Width = 260 };
        private readonly ListBox _ankens = new ListBox { Dock = DockStyle.Fill, DisplayMember = "Label", IntegralHeight = false };
        private static readonly (string Name, int[] FolderNumbers)[] FolderGroups =
        {
            ("客先からの依頼", new[] { 1 }),
            ("調達先への依頼・回答", new[] { 4, 5 }),
            ("客先への提出", new[] { 6, 7, 9 }),
            ("図面・技術資料", new[] { 2, 3, 8, 12 }),
            ("手配・実績・その他", new[] { 10, 11, 13, 14, 15 }),
        };
        private readonly TreeView _folders = new TreeView { Dock = DockStyle.Fill, HideSelection = false };
        private readonly Dictionary<int, TreeNode> _folderNodes = new Dictionary<int, TreeNode>();
        private readonly ListView _files = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            FullRowSelect = true,
            MultiSelect = false,
            HideSelection = false,
        };
        private readonly Label _path = new Label { Dock = DockStyle.Fill, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
        private readonly Label _status = new Label { Dock = DockStyle.Fill, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
        private readonly System.Windows.Forms.Timer _refreshTimer = new System.Windows.Forms.Timer { Interval = 450 };
        private IReadOnlyList<AnkenRecord> _all = new List<AnkenRecord>();
        private FileSystemWatcher? _watcher;
        private bool _loading;

        public WorkspaceExplorerForm(AppServices services)
        {
            _services = services;
            UiStyle.Apply(this);
            Text = "ファイル管理（二重エクスプローラー）";
            ClientSize = new Size(1180, 760);

            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(16),
                ColumnCount = 1,
                RowCount = 4,
            };
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // 狭い画面ではボタンが2行になる
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));

            // 狭い画面では、入りきらないボタンを次の行へ折り返す（右端の「選択ファイルを開く」が切れないように）
            var actions = new FlowLayoutPanel
            {
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                WrapContents = true,
                Margin = new Padding(0, 0, 0, 6),
            };
            actions.Controls.Add(new Label { Text = "案件検索", AutoSize = true, Margin = new Padding(4, 12, 4, 0) });
            actions.Controls.Add(_search);
            actions.Controls.Add(Button("読み直す", ReloadAll, 110));
            actions.Controls.Add(Button("案件フォルダをExplorerで開く", OpenAnkenFolder, 230));
            actions.Controls.Add(Button("選択フォルダをExplorerで開く", OpenSelectedFolder, 230));
            actions.Controls.Add(Button("選択ファイルを開く", OpenSelectedFile, 170));
            root.Controls.Add(actions, 0, 0);

            _path.Text = "実体フォルダ: 案件を選んでください。";
            root.Controls.Add(_path, 0, 1);

            _files.Columns.Add("名前", 360);
            _files.Columns.Add("更新日時", 145);
            _files.Columns.Add("サイズ", 100, HorizontalAlignment.Right);
            _files.Columns.Add("実体フォルダ内の場所", 330);

            var outer = new SplitContainer
            {
                Dock = DockStyle.Fill,
                Orientation = Orientation.Vertical,
                FixedPanel = FixedPanel.Panel1,
            };
            SetSplitterWhenSized(outer, 340);
            outer.Panel1.Controls.Add(Pane("案件", _ankens));

            var inner = new SplitContainer
            {
                Dock = DockStyle.Fill,
                Orientation = Orientation.Vertical,
                FixedPanel = FixedPanel.Panel1,
            };
            SetSplitterWhenSized(inner, 310);
            inner.Panel1.Controls.Add(Pane("フォルダ（実フォルダへD&D）", _folders));
            inner.Panel2.Controls.Add(Pane("中のファイル", _files));
            outer.Panel2.Controls.Add(inner);
            root.Controls.Add(outer, 0, 2);

            _status.Text = "Windows Explorerからファイルをドロップすると、元を残したまま選択中の実フォルダへコピーする。";
            root.Controls.Add(_status, 0, 3);
            Controls.Add(root);

            _search.TextChanged += (s, e) => ReloadCases(SelectedAnkenId());
            _ankens.SelectedIndexChanged += (s, e) =>
            {
                if (_loading) return;
                ReloadFolders(null);
                ResetWatcher();
            };
            _folders.AfterSelect += (s, e) =>
            {
                if (_loading) return;
                ReloadFiles();
            };
            _folders.NodeMouseDoubleClick += (s, e) =>
            {
                if (e.Node.Tag is FolderChoice) OpenSelectedFolder();
            };
            _files.DoubleClick += (s, e) => OpenSelectedFile();

            _folders.AllowDrop = true;
            _files.AllowDrop = true;
            _folders.DragEnter += DropEnter;
            _folders.DragOver += FolderDragOver;
            _folders.DragDrop += DropIntoSelectedFolder;
            _files.DragEnter += DropEnter;
            _files.DragDrop += DropIntoSelectedFolder;

            _refreshTimer.Tick += (s, e) =>
            {
                _refreshTimer.Stop();
                if (!IsDisposed) ReloadFolders(SelectedFolderIndexOrNull(), preserveGroupSelection: true);
            };
            Disposed += (s, e) =>
            {
                _refreshTimer.Stop();
                _refreshTimer.Dispose();
                DisposeWatcher();
            };

            ReloadAll();
        }

        private static Control Pane(string title, Control body)
        {
            var panel = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                BackColor = Color.White,
                Padding = new Padding(8),
                ColumnCount = 1,
                RowCount = 2,
            };
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
            panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            var caption = new Label
            {
                Text = title,
                Dock = DockStyle.Fill,
                Font = new Font("BIZ UDPGothic", 11F, FontStyle.Bold),
                TextAlign = ContentAlignment.MiddleLeft,
            };
            panel.Controls.Add(caption, 0, 0);
            panel.Controls.Add(body, 0, 1);
            return panel;
        }

        private Button Button(string text, Action action, int width)
        {
            var b = UiStyle.CreateButton(text, false, width);
            b.Click += (s, e) => Run(action);
            return b;
        }

        private void ReloadAll()
        {
            var selected = SelectedAnkenId();
            _all = _services.Db.ListAnkens()
                .OrderByDescending(a => a.RequestDate)
                .ThenBy(a => a.ClientName, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(a => a.PartNumber, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
            ReloadCases(selected);
        }

        private void ReloadCases(long? selectedId)
        {
            var words = _search.Text.Split(new[] { ' ', '　' }, StringSplitOptions.RemoveEmptyEntries);
            var rows = _all.Where(a => words.All(word =>
                    (a.ClientName + " " + a.PartNumber + " " + a.PartName + " " + a.Note)
                    .IndexOf(word, StringComparison.CurrentCultureIgnoreCase) >= 0))
                .Select(a => new AnkenChoice(a))
                .ToList();

            _loading = true;
            try
            {
                _ankens.DataSource = rows;
                if (selectedId.HasValue)
                    _ankens.SelectedItem = rows.FirstOrDefault(r => r.Record.Id == selectedId.Value);
                if (_ankens.SelectedIndex < 0 && rows.Count > 0) _ankens.SelectedIndex = 0;
            }
            finally
            {
                _loading = false;
            }

            ReloadFolders(null);
            ResetWatcher();
        }

        private void ReloadFolders(int? selectedIndex, bool preserveGroupSelection = false)
        {
            var anken = SelectedAnkenOrNull();
            _loading = true;
            _folders.BeginUpdate();
            try
            {
                if (anken == null)
                {
                    _folders.Nodes.Clear();
                    _folderNodes.Clear();
                }
                else
                {
                    string? full = null;
                    try { full = AnkenFullPath(anken); }
                    catch (Exception ex) when (ex is IOException || ex is ArgumentException || ex is InvalidDataException)
                    {
                        _status.Text = ex.Message;
                    }

                    if (_folderNodes.Count == 0)
                    {
                        foreach (var group in FolderGroups)
                        {
                            var heading = _folders.Nodes.Add(group.Name);
                            foreach (var number in group.FolderNumbers)
                            {
                                var index = number - 1;
                                var name = FolderNames.Subfolders[index];
                                var node = heading.Nodes.Add(name);
                                node.Tag = new FolderChoice(index, name);
                                _folderNodes.Add(index, node);
                            }
                            heading.Expand();
                        }
                    }

                    foreach (var node in _folderNodes.Values)
                    {
                        var folder = (FolderChoice)node.Tag;
                        var count = full == null ? 0 : SafeFileCount(Path.Combine(full, folder.Name));
                        var note = folder.Index == 5 ? "［社内用］" : "";
                        node.Text = note + folder.Name + "　(" + count + ")";
                    }

                    if (!preserveGroupSelection || _folders.SelectedNode?.Tag is FolderChoice)
                    {
                        var index = selectedIndex.GetValueOrDefault(0);
                        var selected = _folderNodes.TryGetValue(index, out var node) ? node : _folderNodes[0];
                        if (_folders.SelectedNode != selected)
                        {
                            _folders.SelectedNode = selected;
                            selected.EnsureVisible();
                        }
                    }
                }
            }
            finally
            {
                _folders.EndUpdate();
                _loading = false;
            }

            ReloadFiles();
        }

        private void ReloadFiles()
        {
            _files.BeginUpdate();
            try
            {
                _files.Items.Clear();
                var anken = SelectedAnkenOrNull();
                var folder = SelectedFolderOrNull();
                if (anken == null || folder == null)
                {
                    _path.Text = "実体フォルダ: 案件を選んでください。";
                    _status.Text = anken == null ? "表示できる案件がありません。" : "グループ内の実フォルダを選んでください。";
                    if (anken != null) _path.Text = "実体フォルダ: フォルダを選んでください。";
                    return;
                }

                var ankenFull = AnkenFullPath(anken);
                var selected = Path.Combine(ankenFull, folder.Name);
                _path.Text = "実体フォルダ: " + selected;

                if (!Directory.Exists(ankenFull))
                {
                    _status.Text = "案件の実フォルダが見つかりません。Explorer側で移動・改名した場合は、既存フォルダ取込・整合性確認を行ってください。";
                    return;
                }

                if (!Directory.Exists(selected))
                {
                    _status.Text = "この分類フォルダはまだ存在しません。D&D保存時に既存案件配下へ作成します。";
                    return;
                }

                var files = SafeFiles(selected).OrderBy(p => p, StringComparer.CurrentCultureIgnoreCase).ToList();
                foreach (var file in files)
                {
                    var info = new FileInfo(file);
                    var relative = RelativeInside(selected, file);
                    var item = new ListViewItem(Path.GetFileName(file)) { Tag = file, ToolTipText = file };
                    item.SubItems.Add(info.LastWriteTime.ToString("yyyy/MM/dd HH:mm", CultureInfo.InvariantCulture));
                    item.SubItems.Add(FormatSize(info.Length));
                    item.SubItems.Add(relative);
                    _files.Items.Add(item);
                }

                _status.Text = files.Count + "個のファイル。Explorer側で追加・削除・改名した変更も自動で読み直す。D&Dはコピーのみ。";
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException || ex is ArgumentException)
            {
                _status.Text = ex.Message;
            }
            finally
            {
                _files.EndUpdate();
            }
        }

        private void DropEnter(object? sender, DragEventArgs e)
        {
            if (ReferenceEquals(sender, _folders))
            {
                FolderDragOver(sender, e);
                return;
            }

            var folder = SelectedFolderOrNull();
            e.Effect = CanDropInto(folder, e.Data) ? DragDropEffects.Copy : DragDropEffects.None;
        }

        private TreeNode? FolderNodeAt(DragEventArgs e)
        {
            return _folders.GetNodeAt(_folders.PointToClient(new Point(e.X, e.Y)));
        }

        private static bool CanDropInto(FolderChoice? folder, IDataObject? data)
        {
            return folder != null && (MailDrop.IsOutlookMail(data) ? folder.Index == 4 : DropFiles(data).Count > 0);
        }

        private void FolderDragOver(object? sender, DragEventArgs e)
        {
            var node = FolderNodeAt(e);
            if (!CanDropInto(node?.Tag as FolderChoice, e.Data))
            {
                e.Effect = DragDropEffects.None;
                return;
            }

            _folders.SelectedNode = node;
            e.Effect = DragDropEffects.Copy;
        }

        private void DropIntoSelectedFolder(object? sender, DragEventArgs e)
        {
            if (ReferenceEquals(sender, _folders))
            {
                var node = FolderNodeAt(e);
                if (!CanDropInto(node?.Tag as FolderChoice, e.Data)) return;
                _folders.SelectedNode = node;
            }
            else if (SelectedFolderOrNull() == null)
            {
                return;
            }

            if (MailDrop.IsOutlookMail(e.Data))
            {
                if (SelectedFolderIndexOrNull() != 4)
                {
                    MessageBox.Show(this, "Outlookのメールは「5.調達先見積もり」へドロップしてください。添付とメール本文の保存内容を確認してから取り込みます。",
                        Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }

                // Outlookのドラッグ処理が終わった後に、選択中メールをCOMで読み取る。
                BeginInvoke((Action)ImportDroppedSupplierMail);
                return;
            }

            CopyDroppedFiles(DropFiles(e.Data));
        }

        private void ImportDroppedSupplierMail()
        {
            Run(() =>
            {
                var anken = SelectedAnken();
                using (var dialog = new ImportMailForm(_services, anken.Id, true))
                {
                    dialog.ShowDialog(this);
                }

                ReloadFolders(4);
                ResetWatcher();
            });
        }

        private void CopyDroppedFiles(IReadOnlyList<string> paths)
        {
            Run(() =>
            {
                var files = paths.Where(File.Exists).ToList();
                if (files.Count == 0)
                {
                    MessageBox.Show(this, "Windows上のファイルをドロップしてください。フォルダ自体はこの画面では取り込みません。",
                        Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }

                var anken = SelectedAnken();
                var folder = SelectedFolder();
                var full = AnkenFullPath(anken);
                if (!Directory.Exists(full))
                    throw new DirectoryNotFoundException("案件の実フォルダが見つからないため保存しませんでした: " + full);

                var results = RequestFiles.CopyToSubfolder(full, folder.Index, files);
                var ok = results.Where(r => r.Destination != null).ToList();
                var failed = results.Where(r => r.Destination == null).ToList();
                if (ok.Count > 0) ThumbnailService.WarmAsync(ok.Select(r => r.Destination!));

                ReloadFolders(folder.Index);
                _status.Text = ok.Count + "個を「" + folder.Name + "」へコピーしました。元ファイルは残しています。";

                if (failed.Count > 0)
                {
                    MessageBox.Show(this,
                        "保存できなかったファイルがあります。\r\n\r\n" +
                        string.Join("\r\n", failed.Select(f => Path.GetFileName(f.Source) + "（" + f.Error + "）")),
                        Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            });
        }

        private void OpenAnkenFolder()
        {
            var path = AnkenFullPath(SelectedAnken());
            if (!Directory.Exists(path)) throw new DirectoryNotFoundException("案件の実フォルダが見つかりません: " + path);
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }

        private void OpenSelectedFolder()
        {
            var anken = SelectedAnken();
            var folder = SelectedFolder();
            var path = Path.Combine(AnkenFullPath(anken), folder.Name);
            if (!Directory.Exists(path)) throw new DirectoryNotFoundException("実フォルダがまだありません: " + path);
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }

        private void OpenSelectedFile()
        {
            var path = _files.SelectedItems.Count == 0 ? null : _files.SelectedItems[0].Tag as string;
            if (string.IsNullOrEmpty(path)) return;
            if (!File.Exists(path)) throw new FileNotFoundException("ファイルが見つかりません。Explorer側の変更を読み直してください。", path);
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }

        private void ResetWatcher()
        {
            DisposeWatcher();
            var anken = SelectedAnkenOrNull();
            if (anken == null) return;

            string full;
            try { full = AnkenFullPath(anken); }
            catch (Exception) { return; }
            if (!Directory.Exists(full)) return;

            try
            {
                _watcher = new FileSystemWatcher(full)
                {
                    IncludeSubdirectories = true,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
                    EnableRaisingEvents = true,
                };
                _watcher.Created += WatcherChanged;
                _watcher.Deleted += WatcherChanged;
                _watcher.Changed += WatcherChanged;
                _watcher.Renamed += (s, e) => WatcherChanged(s, e);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException)
            {
                _status.Text = "Explorer側の自動監視を開始できませんでした。F5または「読み直す」で更新できます。 " + ex.Message;
                DisposeWatcher();
            }
        }

        private void WatcherChanged(object sender, FileSystemEventArgs e)
        {
            if (IsDisposed || Disposing || !IsHandleCreated) return;
            try
            {
                BeginInvoke((Action)(() =>
                {
                    _refreshTimer.Stop();
                    _refreshTimer.Start();
                }));
            }
            catch (InvalidOperationException)
            {
            }
        }

        private void DisposeWatcher()
        {
            if (_watcher == null) return;
            _watcher.EnableRaisingEvents = false;
            _watcher.Dispose();
            _watcher = null;
        }

        private string AnkenFullPath(AnkenRecord anken)
        {
            var root = Path.GetFullPath(_services.WorkspaceRoot)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var full = Path.GetFullPath(Path.Combine(root, anken.FolderPath ?? ""));
            if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("案件フォルダの保存先がWork spaceの外を指しています。");
            return full;
        }

        private AnkenRecord SelectedAnken()
        {
            return SelectedAnkenOrNull() ?? throw new InvalidOperationException("案件を選んでください。");
        }

        private AnkenRecord? SelectedAnkenOrNull()
        {
            return (_ankens.SelectedItem as AnkenChoice)?.Record;
        }

        private long? SelectedAnkenId()
        {
            return SelectedAnkenOrNull()?.Id;
        }

        private FolderChoice SelectedFolder()
        {
            return SelectedFolderOrNull() ?? throw new InvalidOperationException("保存先の実フォルダを選んでください。");
        }

        private FolderChoice? SelectedFolderOrNull()
        {
            return _folders.SelectedNode?.Tag as FolderChoice;
        }

        private int? SelectedFolderIndexOrNull()
        {
            return SelectedFolderOrNull()?.Index;
        }

        private static IReadOnlyList<string> DropFiles(IDataObject? data)
        {
            if (data == null || !data.GetDataPresent(DataFormats.FileDrop)) return new string[0];
            return (data.GetData(DataFormats.FileDrop) as string[] ?? new string[0]).Where(File.Exists).ToArray();
        }

        private static IEnumerable<string> SafeFiles(string directory)
        {
            try { return Directory.GetFiles(directory, "*", SearchOption.AllDirectories); }
            catch (IOException) { return new string[0]; }
            catch (UnauthorizedAccessException) { return new string[0]; }
        }

        private static int SafeFileCount(string directory)
        {
            return SafeFiles(directory).Count();
        }

        private static string RelativeInside(string directory, string path)
        {
            var prefix = directory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            return path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? path.Substring(prefix.Length) : Path.GetFileName(path);
        }

        private static string FormatSize(long bytes)
        {
            if (bytes < 1024) return bytes + " B";
            if (bytes < 1024 * 1024) return (bytes / 1024d).ToString("0.0", CultureInfo.InvariantCulture) + " KB";
            if (bytes < 1024L * 1024L * 1024L) return (bytes / (1024d * 1024d)).ToString("0.0", CultureInfo.InvariantCulture) + " MB";
            return (bytes / (1024d * 1024d * 1024d)).ToString("0.0", CultureInfo.InvariantCulture) + " GB";
        }

        private void Run(Action action)
        {
            try { action(); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidOperationException
                || ex is ArgumentException || ex is InvalidDataException || ex is System.ComponentModel.Win32Exception)
            {
                MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.F5)
            {
                ReloadAll();
                return true;
            }

            if (keyData == (Keys.Control | Keys.F))
            {
                _search.Focus();
                _search.SelectAll();
                return true;
            }

            return base.ProcessCmdKey(ref msg, keyData);
        }

        private sealed class AnkenChoice
        {
            public AnkenRecord Record { get; }
            public string Label => Record.ClientName + " / " + Record.RequestDate.ToString("yyyyMMdd", CultureInfo.InvariantCulture)
                + " / " + Record.PartNumber + (string.IsNullOrWhiteSpace(Record.PartName) ? "" : " / " + Record.PartName);

            public AnkenChoice(AnkenRecord record)
            {
                Record = record;
            }
        }

        private sealed class FolderChoice
        {
            public int Index { get; }
            public string Name { get; }
            public FolderChoice(int index, string name)
            {
                Index = index;
                Name = name;
            }
        }

        // 作った直後のSplitContainerは幅が小さく、そこでSplitterDistanceを決めると狭い値に切り詰められ、
        // FixedPanel.Panel1のため広げても左の欄が狭いまま残る（Windowsの自動確認の写真で約110ピクセル）。
        // 十分な幅になってから一度だけ決める。あとは利用者が仕切りを動かせる。
        private static void SetSplitterWhenSized(SplitContainer split, int distance)
        {
            EventHandler? handler = null;
            handler = (s, e) =>
            {
                if (split.Width < distance + split.SplitterWidth + split.Panel2MinSize + 200) return;
                split.SizeChanged -= handler;
                split.SplitterDistance = distance;
            };
            split.SizeChanged += handler;
        }
    }
}
