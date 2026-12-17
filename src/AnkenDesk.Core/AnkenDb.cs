using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Microsoft.Data.Sqlite;

namespace AnkenDesk.Core
{
    /// <summary>SQLiteの業務データ。接続は操作ごとに開閉する（接続プールは破棄時に空にする）。</summary>
    public sealed partial class AnkenDb : IDisposable
    {
        private const int SchemaVersion = 19;
        private const string DateFormat = "yyyy-MM-dd";

        private readonly string _connectionString;

        public string Path { get; }

        /// <summary>今回の移行直前の控え。移行しなかった場合はnull。</summary>
        public string? LastMigrationBackupPath { get; private set; }

        public AnkenDb(string path)
        {
            Path = path;
            var dir = System.IO.Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            _connectionString = new SqliteConnectionStringBuilder { DataSource = path }.ToString();
            Migrate(File.Exists(path) && new FileInfo(path).Length > 0);
        }

        public void Dispose()
        {
            // 接続プールがファイルを掴んだままにしないようにする。
            SqliteConnection.ClearAllPools();
        }

        // ---- 設定 ----

        public string? GetSetting(string key)
        {
            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT value FROM settings WHERE key = $key";
                cmd.Parameters.AddWithValue("$key", key);
                var v = cmd.ExecuteScalar();
                return v == null ? null : Convert.ToString(v, CultureInfo.InvariantCulture);
            }
        }

        public void SetSetting(string key, string value)
        {
            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "INSERT INTO settings (key, value) VALUES ($key, $value) "
                    + "ON CONFLICT(key) DO UPDATE SET value = excluded.value";
                cmd.Parameters.AddWithValue("$key", key);
                cmd.Parameters.AddWithValue("$value", value);
                cmd.ExecuteNonQuery();
            }
        }

        // ---- 得意先・種別 ----

        public IReadOnlyList<Client> ListClients()
        {
            var list = new List<Client>();
            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT id, name, customer_id FROM client ORDER BY name";
                using (var r = cmd.ExecuteReader())
                {
                    while (r.Read())
                    {
                        list.Add(new Client { Id = r.GetInt64(0), Name = r.GetString(1), CustomerId = r.IsDBNull(2) ? (long?)null : r.GetInt64(2) });
                    }
                }
            }

            return list;
        }

        public Client? GetClient(long id)
        {
            foreach (var c in ListClients())
            {
                if (c.Id == id)
                {
                    return c;
                }
            }

            return null;
        }

        public Client AddClient(string name) => AddClient(name, null);

        /// <summary>
        /// 得意先・種別を登録する。customerIdを指定すると、その得意先（会社）に属させる。
        /// 省略すると、名前の全角空白より前から得意先を決める（無ければ作る）。
        /// </summary>
        public Client AddClient(string name, long? customerId)
        {
            var n = CheckClientName(name);
            using (var conn = Open())
            using (var tx = conn.BeginTransaction(deferred: false))
            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = "INSERT INTO client (name, customer_id) VALUES ($name, $customer); SELECT last_insert_rowid()";
                cmd.Parameters.AddWithValue("$name", n);
                try
                {
                    // 属する得意先（会社）は、指定が無ければ名前の全角空白より前から決める（無ければ作る）。画面で付け替えられる。
                    long customer;
                    if (customerId.HasValue)
                    {
                        using (var check = conn.CreateCommand())
                        {
                            check.Transaction = tx;
                            check.CommandText = "SELECT COUNT(*) FROM customer WHERE id=$u";
                            check.Parameters.AddWithValue("$u", customerId.Value);
                            if (Count(check) != 1) throw new InvalidOperationException("得意先が見つかりません。");
                        }
                        customer = customerId.Value;
                    }
                    else
                    {
                        customer = EnsureCustomerFor(conn, tx, n);
                    }
                    cmd.Parameters.AddWithValue("$customer", customer);
                    var id = Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
                    tx.Commit();
                    return new Client { Id = id, Name = n, CustomerId = customer };
                }
                catch (SqliteException ex) when (IsUniqueViolation(ex))
                {
                    throw new InvalidOperationException("同じ名前の得意先・種別が既にあります。");
                }
            }
        }

        /// <summary>名前を変える。登録済みの案件のフォルダ（フォルダの相対パスは案件ごとに保存済み）は動かさない。</summary>
        public void RenameClient(long id, string newName)
        {
            var n = CheckClientName(newName);
            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "UPDATE client SET name = $name WHERE id = $id";
                cmd.Parameters.AddWithValue("$name", n);
                cmd.Parameters.AddWithValue("$id", id);
                try
                {
                    cmd.ExecuteNonQuery();
                }
                catch (SqliteException ex) when (IsUniqueViolation(ex))
                {
                    throw new InvalidOperationException("同じ名前の得意先・種別が既にあります。");
                }
            }
        }

        /// <summary>案件が1件も無い得意先・種別だけ削除できる。</summary>
        public void DeleteClient(long id)
        {
            using (var conn = Open())
            {
                using (var count = conn.CreateCommand())
                {
                    count.CommandText = "SELECT COUNT(*) FROM anken WHERE client_id = $id";
                    count.Parameters.AddWithValue("$id", id);
                    if (Convert.ToInt64(count.ExecuteScalar(), CultureInfo.InvariantCulture) > 0)
                    {
                        throw new InvalidOperationException("案件が登録されているため、削除できません。");
                    }
                }

                using (var del = conn.CreateCommand())
                {
                    del.CommandText = "DELETE FROM client WHERE id = $id";
                    del.Parameters.AddWithValue("$id", id);
                    del.ExecuteNonQuery();
                }
            }
        }

        // ---- 案件 ----

        /// <summary>案件を保存する（数量・依頼書の項目・親への関連も同じトランザクション）。</summary>
        public AnkenRecord InsertAnken(AnkenInput input, string folderPath, Guid? projectId = null)
            => InsertAnken(input, folderPath, projectId, null);

        internal AnkenRecord InsertAnkenForProjectPart(AnkenInput input, string folderPath, ProjectPart source)
            => InsertAnken(input, folderPath, source.ProjectId, source);

        private AnkenRecord InsertAnken(AnkenInput input, string folderPath, Guid? projectId, ProjectPart? source)
        {
            var client = GetClient(input.ClientId);
            if (client == null)
            {
                throw new InvalidOperationException("得意先・種別が見つかりません。");
            }

            using (var conn = Open())
            using (var tx = conn.BeginTransaction())
            {
                if (source != null) ReplaceProjectPart(conn, tx, source, input);
                long id;
                using (var cmd = conn.CreateCommand())
                {
                    cmd.Transaction = tx;
                    cmd.CommandText = "INSERT INTO anken (client_id, request_date, part_number, part_name, note, reply_due_date, folder_path, created_at) "
                        + "VALUES ($client, $req, $part, $name, $note, $due, $folder, $created); SELECT last_insert_rowid()";
                    cmd.Parameters.AddWithValue("$client", input.ClientId);
                    cmd.Parameters.AddWithValue("$req", input.RequestDate.ToString(DateFormat, CultureInfo.InvariantCulture));
                    cmd.Parameters.AddWithValue("$part", input.PartNumber.Trim());
                    cmd.Parameters.AddWithValue("$name", input.PartName.Trim());
                    cmd.Parameters.AddWithValue("$note", input.Note.Trim());
                    cmd.Parameters.AddWithValue("$due", input.ReplyDueDate.ToString(DateFormat, CultureInfo.InvariantCulture));
                    cmd.Parameters.AddWithValue("$folder", folderPath);
                    cmd.Parameters.AddWithValue("$created", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
                    try
                    {
                        id = Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
                    }
                    catch (SqliteException ex) when (IsUniqueViolation(ex))
                    {
                        throw new InvalidOperationException("同じフォルダの案件が既に登録されています。");
                    }
                }

                var seq = 0;
                foreach (var q in input.Quantities)
                {
                    using (var cmd = conn.CreateCommand())
                    {
                        cmd.Transaction = tx;
                        cmd.CommandText = "INSERT INTO quantity_pattern (anken_id, seq, kind, quantity, unit) VALUES ($a, $seq, $kind, $qty, $unit)";
                        cmd.Parameters.AddWithValue("$a", id);
                        cmd.Parameters.AddWithValue("$seq", seq++);
                        cmd.Parameters.AddWithValue("$kind", q.Kind);
                        cmd.Parameters.AddWithValue("$qty", q.Quantity.ToString(CultureInfo.InvariantCulture));
                        cmd.Parameters.AddWithValue("$unit", q.Unit);
                        cmd.ExecuteNonQuery();
                    }
                }

                foreach (var kv in input.Items)
                {
                    if (string.IsNullOrWhiteSpace(kv.Value))
                    {
                        continue;
                    }

                    using (var cmd = conn.CreateCommand())
                    {
                        cmd.Transaction = tx;
                        cmd.CommandText = "INSERT INTO anken_item (anken_id, name, value) VALUES ($a, $name, $value)";
                        cmd.Parameters.AddWithValue("$a", id);
                        cmd.Parameters.AddWithValue("$name", kv.Key);
                        cmd.Parameters.AddWithValue("$value", kv.Value.Trim());
                        cmd.ExecuteNonQuery();
                    }
                }

                if (projectId.HasValue)
                {
                    using (var cmd = conn.CreateCommand())
                    {
                        cmd.Transaction = tx;
                        cmd.CommandText = "INSERT INTO sales_project_anken (anken_id,project_id,linked_at) "
                            + "SELECT $a,id,$at FROM sales_project WHERE id=$p AND is_closed=0";
                        cmd.Parameters.AddWithValue("$a", id);
                        cmd.Parameters.AddWithValue("$p", projectId.Value.ToString("N"));
                        cmd.Parameters.AddWithValue("$at", DateTimeOffset.Now.ToString("O", CultureInfo.InvariantCulture));
                        if (cmd.ExecuteNonQuery() != 1)
                            throw new InvalidOperationException("指定の営業案件が見つからないか、完了済みです。営業案件を確認してください。");
                    }
                }

                tx.Commit();

                return new AnkenRecord
                {
                    Id = id,
                    ClientId = client.Id,
                    ClientName = client.Name,
                    RequestDate = input.RequestDate.Date,
                    PartNumber = input.PartNumber.Trim(),
                    PartName = input.PartName.Trim(),
                    Note = input.Note.Trim(),
                    ReplyDueDate = input.ReplyDueDate.Date,
                    FolderPath = folderPath,
                };
            }
        }

        /// <summary>依頼日の新しい順。</summary>
        public IReadOnlyList<AnkenRecord> ListAnkens()
        {
            var list = new List<AnkenRecord>();
            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT a.id, a.client_id, c.name, a.request_date, a.part_number, a.part_name, a.note, a.reply_due_date, a.folder_path, a.status, a.result_date, a.result_note, a.adopted_supplier_id, a.calendar_entry_id, a.result_reason "
                    + "FROM anken a JOIN client c ON c.id = a.client_id ORDER BY a.request_date DESC, a.id DESC";
                using (var r = cmd.ExecuteReader())
                {
                    while (r.Read())
                    {
                        list.Add(new AnkenRecord
                        {
                            Id = r.GetInt64(0),
                            ClientId = r.GetInt64(1),
                            ClientName = r.GetString(2),
                            RequestDate = ParseDate(r.GetString(3)),
                            PartNumber = r.GetString(4),
                            PartName = r.GetString(5),
                            Note = r.GetString(6),
                            ReplyDueDate = ParseDate(r.GetString(7)),
                            FolderPath = r.GetString(8),
                            Status = r.GetString(9),
                            ResultDate = r.IsDBNull(10) ? (DateTime?)null : ParseDate(r.GetString(10)),
                            ResultNote = r.GetString(11),
                            AdoptedSupplierId = r.IsDBNull(12) ? (long?)null : r.GetInt64(12),
                            CalendarEntryId = r.IsDBNull(13) ? null : r.GetString(13),
                            ResultReason = r.GetString(14),
                        });
                    }
                }
            }

            return list;
        }

        public IReadOnlyList<QuantityPattern> ListQuantities(long ankenId)
        {
            var list = new List<QuantityPattern>();
            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT kind, quantity, unit, id FROM quantity_pattern WHERE anken_id = $a ORDER BY seq";
                cmd.Parameters.AddWithValue("$a", ankenId);
                using (var r = cmd.ExecuteReader())
                {
                    while (r.Read())
                    {
                        list.Add(new QuantityPattern
                        {
                            Kind = r.GetString(0),
                            Quantity = decimal.Parse(r.GetString(1), CultureInfo.InvariantCulture),
                            Unit = r.GetString(2),
                            Id = r.GetInt64(3),
                        });
                    }
                }
            }

            return list;
        }

        public IReadOnlyDictionary<string, string> GetItems(long ankenId)
        {
            var dict = new Dictionary<string, string>();
            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT name, value FROM anken_item WHERE anken_id = $a";
                cmd.Parameters.AddWithValue("$a", ankenId);
                using (var r = cmd.ExecuteReader())
                {
                    while (r.Read())
                    {
                        dict[r.GetString(0)] = r.GetString(1);
                    }
                }
            }

            return dict;
        }

        // ---- 内部 ----

        private SqliteConnection Open()
        {
            var conn = new SqliteConnection(_connectionString);
            conn.Open();
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "PRAGMA foreign_keys = ON";
                cmd.ExecuteNonQuery();
            }

            return conn;
        }

        private void Migrate(bool existingDatabase)
        {
            using (var conn = Open())
            using (var tx = conn.BeginTransaction(deferred: false))
            {
                long version;
                using (var cmd = conn.CreateCommand())
                {
                    cmd.Transaction = tx;
                    cmd.CommandText = "PRAGMA user_version";
                    version = Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
                }

                if (version > SchemaVersion)
                {
                    throw new InvalidOperationException("DBが新しい版のアプリで作られています。アプリを新しくしてください。");
                }

                if (version == SchemaVersion) return;

                if (existingDatabase || version > 0)
                {
                    try
                    {
                        LastMigrationBackupPath = MigrationBackup.CreateRequired(Path, version, SchemaVersion);
                    }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is SqliteException)
                    {
                        throw new InvalidOperationException("移行直前のDBの控えを保存できなかったため、DBは更新しません。保存先の空き容量・権限を確認してください。", ex);
                    }
                }

                if (version < 1)
                {
                    Exec(conn, tx, "CREATE TABLE settings (key TEXT PRIMARY KEY, value TEXT NOT NULL)");
                    Exec(conn, tx, "CREATE TABLE client (id INTEGER PRIMARY KEY AUTOINCREMENT, name TEXT NOT NULL UNIQUE)");
                    Exec(conn, tx, "CREATE TABLE anken ("
                        + "id INTEGER PRIMARY KEY AUTOINCREMENT, "
                        + "client_id INTEGER NOT NULL REFERENCES client(id), "
                        + "request_date TEXT NOT NULL, part_number TEXT NOT NULL, part_name TEXT NOT NULL, note TEXT NOT NULL, "
                        + "reply_due_date TEXT NOT NULL, folder_path TEXT NOT NULL UNIQUE, created_at TEXT NOT NULL)");
                    Exec(conn, tx, "CREATE TABLE quantity_pattern ("
                        + "id INTEGER PRIMARY KEY AUTOINCREMENT, "
                        + "anken_id INTEGER NOT NULL REFERENCES anken(id), seq INTEGER NOT NULL, "
                        + "kind TEXT NOT NULL, quantity TEXT NOT NULL, unit TEXT NOT NULL)");
                    Exec(conn, tx, "CREATE TABLE anken_item ("
                        + "anken_id INTEGER NOT NULL REFERENCES anken(id), name TEXT NOT NULL, value TEXT NOT NULL, "
                        + "PRIMARY KEY (anken_id, name))");
                    Exec(conn, tx, "PRAGMA user_version = 1");
                }

                if (version < 2)
                {
                    Exec(conn, tx, "CREATE TABLE supplier ("
                        + "id INTEGER PRIMARY KEY AUTOINCREMENT, name TEXT NOT NULL UNIQUE, short_name TEXT NOT NULL, "
                        + "email TEXT NOT NULL, address TEXT NOT NULL)");
                    Exec(conn, tx, "CREATE TABLE anken_supplier ("
                        + "anken_id INTEGER NOT NULL REFERENCES anken(id), supplier_id INTEGER NOT NULL REFERENCES supplier(id), "
                        + "sent_at TEXT, received_at TEXT, "
                        + "extra_cost TEXT NOT NULL DEFAULT '', relaxation TEXT NOT NULL DEFAULT '', note TEXT NOT NULL DEFAULT '', "
                        + "PRIMARY KEY (anken_id, supplier_id))");
                    Exec(conn, tx, "CREATE TABLE quote ("
                        + "anken_id INTEGER NOT NULL, supplier_id INTEGER NOT NULL, "
                        + "pattern_id INTEGER NOT NULL REFERENCES quantity_pattern(id), "
                        + "unit_price TEXT, lead_time_days INTEGER, "
                        + "PRIMARY KEY (anken_id, supplier_id, pattern_id), "
                        + "FOREIGN KEY (anken_id, supplier_id) REFERENCES anken_supplier(anken_id, supplier_id) ON DELETE CASCADE)");
                    Exec(conn, tx, "PRAGMA user_version = 2");
                }

                if (version < 3)
                {
                    Exec(conn, tx, "CREATE TABLE answer_history ("
                        + "id INTEGER PRIMARY KEY AUTOINCREMENT, anken_id INTEGER NOT NULL, supplier_id INTEGER NOT NULL, "
                        + "version INTEGER NOT NULL, archived_at TEXT NOT NULL, sent_at TEXT, received_at TEXT, "
                        + "extra_cost TEXT NOT NULL, relaxation TEXT NOT NULL, note TEXT NOT NULL, files TEXT NOT NULL, "
                        + "UNIQUE (anken_id, supplier_id, version), "
                        + "FOREIGN KEY (anken_id, supplier_id) REFERENCES anken_supplier(anken_id, supplier_id) ON DELETE CASCADE)");
                    Exec(conn, tx, "CREATE TABLE quote_history ("
                        + "history_id INTEGER NOT NULL REFERENCES answer_history(id) ON DELETE CASCADE, "
                        + "pattern_id INTEGER NOT NULL REFERENCES quantity_pattern(id), "
                        + "unit_price TEXT, lead_time_days INTEGER, "
                        + "PRIMARY KEY (history_id, pattern_id))");
                    Exec(conn, tx, "PRAGMA user_version = 3");
                }

                if (version < 4)
                {
                    // メールの記録。本文はコピーしない（HANDOFF.md §4）。調達先を案件から外しても記録は残す。
                    Exec(conn, tx, "CREATE TABLE mail_log ("
                        + "id INTEGER PRIMARY KEY AUTOINCREMENT, anken_id INTEGER NOT NULL REFERENCES anken(id), supplier_id INTEGER, "
                        + "kind TEXT NOT NULL, to_address TEXT NOT NULL, subject TEXT NOT NULL, status TEXT NOT NULL, "
                        + "entry_id TEXT, sent_at TEXT, msg_path TEXT, created_at TEXT NOT NULL)");
                    Exec(conn, tx, "PRAGMA user_version = 4");
                }

                if (version < 5)
                {
                    // 案件の進み具合。外した調達先の控え（戻せるように、その時点の回答と単価を文字で残す）。
                    Exec(conn, tx, "ALTER TABLE anken ADD COLUMN status TEXT NOT NULL DEFAULT '見積中'");
                    Exec(conn, tx, "CREATE TABLE removed_supplier ("
                        + "id INTEGER PRIMARY KEY AUTOINCREMENT, anken_id INTEGER NOT NULL, supplier_id INTEGER NOT NULL, "
                        + "sent_at TEXT, received_at TEXT, extra_cost TEXT NOT NULL, relaxation TEXT NOT NULL, note TEXT NOT NULL, "
                        + "quotes TEXT NOT NULL, removed_at TEXT NOT NULL)");
                    Exec(conn, tx, "PRAGMA user_version = 5");
                }

                if (version < 6)
                {
                    // 結果入力、調達先の得意分野、メモ、見積の内訳、客先への提出単価。
                    Exec(conn, tx, "ALTER TABLE anken ADD COLUMN result_date TEXT");
                    Exec(conn, tx, "ALTER TABLE anken ADD COLUMN result_note TEXT NOT NULL DEFAULT ''");
                    Exec(conn, tx, "ALTER TABLE anken ADD COLUMN adopted_supplier_id INTEGER");
                    Exec(conn, tx, "ALTER TABLE supplier ADD COLUMN specialty TEXT NOT NULL DEFAULT ''");
                    Exec(conn, tx, "ALTER TABLE removed_supplier ADD COLUMN breakdowns TEXT NOT NULL DEFAULT ''");
                    Exec(conn, tx, "CREATE TABLE anken_note ("
                        + "id INTEGER PRIMARY KEY AUTOINCREMENT, anken_id INTEGER NOT NULL REFERENCES anken(id), supplier_id INTEGER, "
                        + "created_at TEXT NOT NULL, text TEXT NOT NULL, source TEXT NOT NULL DEFAULT '')");
                    Exec(conn, tx, "CREATE TABLE quote_breakdown ("
                        + "anken_id INTEGER NOT NULL, supplier_id INTEGER NOT NULL, pattern_id INTEGER NOT NULL REFERENCES quantity_pattern(id), "
                        + "seq INTEGER NOT NULL, item TEXT NOT NULL, amount TEXT NOT NULL, "
                        + "PRIMARY KEY (anken_id, supplier_id, pattern_id, seq), "
                        + "FOREIGN KEY (anken_id, supplier_id) REFERENCES anken_supplier(anken_id, supplier_id) ON DELETE CASCADE)");
                    Exec(conn, tx, "CREATE TABLE client_price ("
                        + "anken_id INTEGER NOT NULL REFERENCES anken(id), pattern_id INTEGER NOT NULL REFERENCES quantity_pattern(id), "
                        + "selling_price TEXT, adopted_supplier_id INTEGER, PRIMARY KEY (anken_id, pattern_id))");
                    Exec(conn, tx, "PRAGMA user_version = 6");
                }

                if (version < 7)
                {
                    // Outlookの予定表に入れた回答期限の予定（あとで更新・削除できるように、EntryIDを持つ）。
                    Exec(conn, tx, "ALTER TABLE anken ADD COLUMN calendar_entry_id TEXT");
                    Exec(conn, tx, "PRAGMA user_version = 7");
                }

                if (version < 8)
                {
                    // 送ったメールのOutlook会話ID。返信を、送った依頼メールの案件・調達先に結びつける鍵。
                    Exec(conn, tx, "ALTER TABLE mail_log ADD COLUMN conversation_id TEXT");
                    Exec(conn, tx, "CREATE INDEX idx_mail_log_conversation ON mail_log (conversation_id)");
                    Exec(conn, tx, "PRAGMA user_version = 8");
                }

                if (version < 9)
                {
                    // 調達先の回答の状態（辞退・検討中）、見積の有効期限、失注の理由。
                    Exec(conn, tx, "ALTER TABLE anken_supplier ADD COLUMN response_status TEXT NOT NULL DEFAULT ''");
                    Exec(conn, tx, "ALTER TABLE anken_supplier ADD COLUMN promised_date TEXT");
                    Exec(conn, tx, "ALTER TABLE anken_supplier ADD COLUMN decline_reason TEXT NOT NULL DEFAULT ''");
                    Exec(conn, tx, "ALTER TABLE anken_supplier ADD COLUMN valid_until TEXT");
                    Exec(conn, tx, "ALTER TABLE anken ADD COLUMN result_reason TEXT NOT NULL DEFAULT ''");
                    Exec(conn, tx, "ALTER TABLE removed_supplier ADD COLUMN response_status TEXT NOT NULL DEFAULT ''");
                    Exec(conn, tx, "ALTER TABLE removed_supplier ADD COLUMN promised_date TEXT");
                    Exec(conn, tx, "ALTER TABLE removed_supplier ADD COLUMN decline_reason TEXT NOT NULL DEFAULT ''");
                    Exec(conn, tx, "ALTER TABLE removed_supplier ADD COLUMN valid_until TEXT");
                    Exec(conn, tx, "PRAGMA user_version = 9");
                }

                if (version < 10)
                {
                    Exec(conn, tx, "CREATE TABLE sales_project ("
                        + "id TEXT PRIMARY KEY NOT NULL, name TEXT NOT NULL, kind TEXT NOT NULL, purpose TEXT NOT NULL, "
                        + "is_closed INTEGER NOT NULL DEFAULT 0 CHECK (is_closed IN (0,1)), "
                        + "revision INTEGER NOT NULL DEFAULT 1, created_at TEXT NOT NULL, updated_at TEXT NOT NULL)");
                    Exec(conn, tx, "CREATE TABLE sales_project_anken ("
                        + "anken_id INTEGER PRIMARY KEY REFERENCES anken(id), "
                        + "project_id TEXT NOT NULL REFERENCES sales_project(id), linked_at TEXT NOT NULL)");
                    Exec(conn, tx, "CREATE INDEX idx_sales_project_anken_project ON sales_project_anken(project_id)");
                    Exec(conn, tx, "PRAGMA user_version = 10");
                }
                if (version < 11)
                {
                    Exec(conn, tx, "CREATE TABLE mail_watch (id TEXT PRIMARY KEY, project_id TEXT NOT NULL REFERENCES sales_project(id), store_id TEXT NOT NULL, conversation_id TEXT NOT NULL, anchor_subject TEXT NOT NULL, since_utc TEXT NOT NULL, enabled INTEGER NOT NULL DEFAULT 1, revision INTEGER NOT NULL DEFAULT 1, UNIQUE(project_id,store_id,conversation_id))");
                    Exec(conn, tx, "CREATE TABLE tracked_mail (mail_key TEXT PRIMARY KEY, fingerprint TEXT NOT NULL, subject TEXT NOT NULL, complete INTEGER NOT NULL DEFAULT 0)");
                    Exec(conn, tx, "CREATE TABLE tracked_mail_part (mail_key TEXT NOT NULL REFERENCES tracked_mail(mail_key), part_key TEXT NOT NULL, receipt_id TEXT NOT NULL, original_name TEXT NOT NULL, PRIMARY KEY(mail_key,part_key))");
                    Exec(conn, tx, "CREATE TABLE mail_scan_cursor (watch_id TEXT NOT NULL REFERENCES mail_watch(id), folder_id TEXT NOT NULL, completed_until TEXT NOT NULL, PRIMARY KEY(watch_id,folder_id))");
                    Exec(conn, tx, "PRAGMA user_version = 11");
                }
                if (version < 12)
                {
                    // 得意先（会社）を一番上に置き、案件は子の案件を持てるようにする（PROJECT_HIERARCHY.md）。
                    // client.customer_id は、移行前の版を再現する検証で列を外せるよう、外部キーではなくアプリ側で整合を保つ。
                    Exec(conn, tx, "CREATE TABLE customer (id INTEGER PRIMARY KEY AUTOINCREMENT, name TEXT NOT NULL UNIQUE)");
                    Exec(conn, tx, "ALTER TABLE client ADD COLUMN customer_id INTEGER");
                    Exec(conn, tx, "ALTER TABLE sales_project ADD COLUMN parent_id TEXT REFERENCES sales_project(id)");
                    Exec(conn, tx, "ALTER TABLE sales_project ADD COLUMN customer_id INTEGER REFERENCES customer(id)");
                    Exec(conn, tx, "ALTER TABLE sales_project ADD COLUMN due_date TEXT");
                    Exec(conn, tx, "CREATE INDEX idx_sales_project_parent ON sales_project(parent_id)");
                    Exec(conn, tx, "CREATE TABLE project_kind (name TEXT PRIMARY KEY NOT NULL, sort INTEGER NOT NULL)");
                    Exec(conn, tx, "CREATE TABLE project_part (id TEXT PRIMARY KEY NOT NULL, project_id TEXT NOT NULL REFERENCES sales_project(id), "
                        + "part_number TEXT NOT NULL, part_name TEXT NOT NULL, created_at TEXT NOT NULL)");
                    Exec(conn, tx, "CREATE INDEX idx_project_part_project ON project_part(project_id)");
                    MigrateCustomersAndKinds(conn, tx);
                    Exec(conn, tx, "PRAGMA user_version = 12");
                }

                if (version < 13)
                {
                    // 営業案件の完了・再開と、その結果・理由・教訓（DECISIONS.md 14）。移行前の完了は、いつ・なぜが分からないので記録を作らない。
                    // 古い版を再現する検証でこの表を残したままでも移行できるよう、IF NOT EXISTSにする。
                    Exec(conn, tx, "CREATE TABLE IF NOT EXISTS sales_project_event (id INTEGER PRIMARY KEY AUTOINCREMENT, "
                        + "project_id TEXT NOT NULL REFERENCES sales_project(id), action TEXT NOT NULL CHECK (action IN ('close','reopen')), "
                        + "outcome TEXT NOT NULL DEFAULT '', reason TEXT NOT NULL DEFAULT '', lesson TEXT NOT NULL DEFAULT '', at TEXT NOT NULL)");
                    Exec(conn, tx, "CREATE INDEX IF NOT EXISTS idx_sales_project_event_project ON sales_project_event(project_id)");
                    Exec(conn, tx, "PRAGMA user_version = 13");
                }

                if (version < 14)
                {
                    // EstiCompareから移植した原価内訳の保存（COST_ESTIMATE.md）。中身はEstiCompareと同じ項目名のJSON。
                    // 古い版を再現する検証でこの表を残したままでも移行できるよう、IF NOT EXISTSにする。
                    Exec(conn, tx, "CREATE TABLE IF NOT EXISTS cost_scenario (id TEXT PRIMARY KEY, "
                        + "kind TEXT NOT NULL CHECK (kind IN ('compare','multilot','batch')), name TEXT NOT NULL, notes TEXT NOT NULL DEFAULT '', "
                        + "part_number TEXT NOT NULL DEFAULT '', project_id TEXT REFERENCES sales_project(id), anken_id INTEGER REFERENCES anken(id), "
                        + "data TEXT NOT NULL, revision INTEGER NOT NULL DEFAULT 1, created_at TEXT NOT NULL, updated_at TEXT NOT NULL)");
                    Exec(conn, tx, "CREATE INDEX IF NOT EXISTS idx_cost_scenario_kind ON cost_scenario(kind, updated_at)");
                    Exec(conn, tx, "CREATE INDEX IF NOT EXISTS idx_cost_scenario_project ON cost_scenario(project_id)");
                    Exec(conn, tx, "CREATE INDEX IF NOT EXISTS idx_cost_scenario_anken ON cost_scenario(anken_id)");
                    Exec(conn, tx, "PRAGMA user_version = 14");
                }

                if (version < 15)
                {
                    // 案件の目的・戦略・制約を段階的に形成し、変えた理由を残す（DECISIONS.md 21、PROJECT_POLICY.md）。
                    // 古い版を再現する検証で列・表を残したままでも移行できるよう、列は有無を確かめてから足す。
                    if (!HasColumn(conn, tx, "sales_project", "strategy"))
                        Exec(conn, tx, "ALTER TABLE sales_project ADD COLUMN strategy TEXT NOT NULL DEFAULT ''");
                    if (!HasColumn(conn, tx, "sales_project", "constraint_text"))
                        Exec(conn, tx, "ALTER TABLE sales_project ADD COLUMN constraint_text TEXT NOT NULL DEFAULT ''");
                    Exec(conn, tx, "CREATE TABLE IF NOT EXISTS sales_project_policy_change (id INTEGER PRIMARY KEY AUTOINCREMENT, "
                        + "project_id TEXT NOT NULL REFERENCES sales_project(id), "
                        + "field TEXT NOT NULL CHECK (field IN ('purpose','strategy','constraints')), "
                        + "old_text TEXT NOT NULL, new_text TEXT NOT NULL, reason TEXT NOT NULL DEFAULT '', at TEXT NOT NULL)");
                    Exec(conn, tx, "CREATE INDEX IF NOT EXISTS idx_sales_project_policy_change_project ON sales_project_policy_change(project_id)");
                    Exec(conn, tx, "PRAGMA user_version = 15");
                }

                if (version < 16)
                {
                    // 営業案件のフォルダ（DECISIONS.md 05、PROJECT_FOLDERS.md）。種類ごとのフォルダの雛形と、作ったフォルダの場所。
                    // フォルダは本人が「フォルダを作る」を押したときだけ作る。移行ではフォルダを作らない。
                    if (!HasColumn(conn, tx, "project_kind", "folder_template"))
                        Exec(conn, tx, "ALTER TABLE project_kind ADD COLUMN folder_template TEXT NOT NULL DEFAULT ''");
                    if (!HasColumn(conn, tx, "sales_project", "folder_path"))
                        Exec(conn, tx, "ALTER TABLE sales_project ADD COLUMN folder_path TEXT NOT NULL DEFAULT ''");
                    Exec(conn, tx, "PRAGMA user_version = 16");
                }

                if (version < 17)
                {
                    // 別の会話の候補（DECISIONS.md 04、MAIL_THREAD_CANDIDATES.md）。承認したものだけ追跡（mail_watch）に加える。
                    // 外した会話は、同じ案件では二度と候補にしない。
                    Exec(conn, tx, "CREATE TABLE IF NOT EXISTS mail_thread_candidate (project_id TEXT NOT NULL REFERENCES sales_project(id), store_id TEXT NOT NULL, conversation_id TEXT NOT NULL, "
                        + "subject TEXT NOT NULL, sender TEXT NOT NULL, last_received_utc TEXT NOT NULL, since_utc TEXT NOT NULL, reasons TEXT NOT NULL, "
                        + "state TEXT NOT NULL CHECK(state IN ('pending','accepted','rejected')), first_seen_utc TEXT NOT NULL, decided_utc TEXT NOT NULL DEFAULT '', "
                        + "PRIMARY KEY(project_id,store_id,conversation_id))");
                    Exec(conn, tx, "PRAGMA user_version = 17");
                }

                if (version < 18)
                {
                    // 共通知識ライブラリ（DECISIONS.md 27、KNOWLEDGE_LIBRARY.md）。直すと版を足し、前の版は消さない。
                    Exec(conn, tx, "CREATE TABLE IF NOT EXISTS knowledge_entry (id TEXT PRIMARY KEY, created_utc TEXT NOT NULL, archived INTEGER NOT NULL DEFAULT 0)");
                    Exec(conn, tx, "CREATE TABLE IF NOT EXISTS knowledge_revision (entry_id TEXT NOT NULL REFERENCES knowledge_entry(id), revision INTEGER NOT NULL, "
                        + "category TEXT NOT NULL, title TEXT NOT NULL, body TEXT NOT NULL, source TEXT NOT NULL, source_receipt_id TEXT NOT NULL DEFAULT '', "
                        + "valid_until TEXT NOT NULL DEFAULT '', reason TEXT NOT NULL DEFAULT '', recorded_utc TEXT NOT NULL, PRIMARY KEY(entry_id,revision))");
                    Exec(conn, tx, "PRAGMA user_version = 18");
                }

                if (version < 19)
                {
                    // 営業案件の確認事項（DECISIONS.md 12の非AI部分、PROJECT_QUESTIONS.md）。相手に確かめることと、その回答。
                    Exec(conn, tx, "CREATE TABLE IF NOT EXISTS sales_project_question (id INTEGER PRIMARY KEY AUTOINCREMENT, "
                        + "project_id TEXT NOT NULL REFERENCES sales_project(id), question TEXT NOT NULL, ask_to TEXT NOT NULL DEFAULT '', "
                        + "due_date TEXT NOT NULL DEFAULT '', answer TEXT NOT NULL DEFAULT '', answered_on TEXT NOT NULL DEFAULT '', "
                        + "state TEXT NOT NULL CHECK(state IN ('open','answered','dropped')), revision INTEGER NOT NULL DEFAULT 1, "
                        + "created_at TEXT NOT NULL, updated_at TEXT NOT NULL)");
                    Exec(conn, tx, "CREATE INDEX IF NOT EXISTS idx_sales_project_question_project ON sales_project_question(project_id)");
                    Exec(conn, tx, "CREATE INDEX IF NOT EXISTS idx_sales_project_question_open ON sales_project_question(state, due_date)");
                    Exec(conn, tx, "PRAGMA user_version = 19");
                }
                tx.Commit();
            }
        }

        private static bool HasColumn(SqliteConnection conn, SqliteTransaction tx, string table, string column)
        {
            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = "SELECT COUNT(*) FROM pragma_table_info($t) WHERE name=$c";
                cmd.Parameters.AddWithValue("$t", table);
                cmd.Parameters.AddWithValue("$c", column);
                return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture) > 0;
            }
        }

        private static void Exec(SqliteConnection conn, SqliteTransaction tx, string sql)
        {
            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = sql;
                cmd.ExecuteNonQuery();
            }
        }

        private static string CheckClientName(string name)
        {
            var n = (name ?? "").Trim();
            if (n.Length == 0)
            {
                throw new ArgumentException("名前が空です。");
            }

            if (!Sanitizer.IsValidName(n))
            {
                throw new ArgumentException("フォルダ名に使えない文字（\\ / : * ? \" < > |）は使えません。");
            }

            return n;
        }

        private static bool IsUniqueViolation(SqliteException ex)
        {
            // SQLITE_CONSTRAINT = 19
            return ex.SqliteErrorCode == 19;
        }

        private static DateTime ParseDate(string s)
        {
            return DateTime.ParseExact(s, DateFormat, CultureInfo.InvariantCulture);
        }
    }
}
