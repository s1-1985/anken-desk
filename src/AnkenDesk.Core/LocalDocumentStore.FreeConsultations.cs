using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace AnkenDesk.Core
{
    /// <summary>自由相談（案件を決めずに行った手動AI相談）の保存と、後からの案件への紐付け（DECISIONS 22）。</summary>
    public sealed partial class LocalDocumentStore
    {
        public const int FreeConsultationMax = 2000;
        private const string FreeConsultationDirectory = "自由相談記録";

        public FreeConsultationRecord SaveFreeConsultation(ManualAiExchange exchange, string response, bool userConfirmed, DateTimeOffset now)
        {
            if (!userConfirmed) throw new InvalidOperationException("自由相談の保存を確認してください。");
            if (exchange == null) throw new ArgumentNullException(nameof(exchange));
            var input = new FreeConsultationRecord { RequestId = exchange.RequestId.ToString("N"),
                CreatedAt = exchange.CreatedAt.ToString("O", CultureInfo.InvariantCulture),
                RecordedAt = now.ToString("O", CultureInfo.InvariantCulture), Question = exchange.Question, Context = exchange.Context,
                CopyPreview = exchange.Preview, Response = response };
            ValidateFreeConsultation(input);
            using (_files.Lock())
            {
                var records = ReadFreeConsultationRecords();
                var record = records.SingleOrDefault(r => r.RequestId == input.RequestId);
                if (record != null)
                {
                    if (record.Question != input.Question || record.Context != input.Context || record.Response != input.Response || record.CreatedAt != input.CreatedAt)
                        throw new InvalidOperationException("同じ相談IDは保存済みです。変更した回答で上書きできません。新しい相談として作成してください。");
                    return record;
                }
                if (ReadConsultationRecords().Any(r => r.RequestId == input.RequestId))
                    throw new InvalidOperationException("この相談は既に案件に保存しています。");
                if (records.Count >= FreeConsultationMax) throw new InvalidDataException("自由相談の保存上限です（" + FreeConsultationMax + "件）。");
                _files.MakeDirectory(FreeConsultationDirectory);
                _files.WriteNew(FreeConsultationDirectory + "/" + input.RequestId + ".json", input);
                return input;
            }
        }

        /// <summary>新しい順。紐付け済みのものは紐付け先の案件名を付ける。</summary>
        public IReadOnlyList<FreeConsultationItem> ListFreeConsultations()
        {
            using (_files.Lock())
            {
                var linked = ReadConsultationRecords().ToDictionary(r => r.RequestId, StringComparer.Ordinal);
                return ReadFreeConsultationRecords()
                    .OrderByDescending(r => ParseTime(r.RecordedAt)).ThenBy(r => r.RequestId, StringComparer.Ordinal)
                    .Select(r => linked.TryGetValue(r.RequestId, out var p)
                        ? new FreeConsultationItem { Record = r, LinkedProjectId = p.ProjectId, LinkedProjectName = p.ProjectName }
                        : new FreeConsultationItem { Record = r })
                    .ToList();
            }
        }

        public FreeConsultationRecord ReadFreeConsultation(string requestId)
        {
            RequireGuid(requestId);
            using (_files.Lock()) return ReadFreeConsultationRecords().SingleOrDefault(r => r.RequestId == requestId)
                ?? throw new InvalidOperationException("指定の自由相談はありません。");
        }

        /// <summary>
        /// 自由相談を案件に紐付ける。同じ相談ID・同じ内容で案件の相談記録を作る（回答を記録した日時は元のまま）。
        /// 自由相談の記録は消さない。1つの相談を紐付けられる案件は1つだけ。
        /// </summary>
        public ConsultationWriteResult LinkFreeConsultation(string requestId, SalesProject project, bool userConfirmed)
        {
            if (!userConfirmed) throw new InvalidOperationException("案件への紐付けを確認してください。");
            RequireGuid(requestId);
            if (project == null || project.Id == Guid.Empty || string.IsNullOrWhiteSpace(project.Name)) throw new ArgumentException("保存済みの案件を指定してください。");
            using (_files.Lock())
            {
                var free = ReadFreeConsultationRecords().SingleOrDefault(r => r.RequestId == requestId)
                    ?? throw new InvalidOperationException("指定の自由相談はありません。");
                var existing = ReadConsultationRecords().SingleOrDefault(r => r.RequestId == requestId);
                if (existing != null)
                    throw new InvalidOperationException(existing.ProjectId == project.Id.ToString("N")
                        ? "この相談は既にこの案件に紐付けています。"
                        : "この相談は既に別の案件（" + existing.ProjectName + "）に紐付けています。紐付け先は変えられません。");
                var input = new ProjectConsultationRecord { RequestId = free.RequestId, ProjectId = project.Id.ToString("N"), ProjectName = project.Name,
                    CreatedAt = free.CreatedAt, RecordedAt = free.RecordedAt, Question = free.Question, Context = free.Context,
                    CopyPreview = free.CopyPreview, Response = free.Response };
                return WriteProjectConsultation(project, input);
            }
        }

        private List<FreeConsultationRecord> ReadFreeConsultationRecords()
        {
            var result = new List<FreeConsultationRecord>(); var directory = _files.PathOf(FreeConsultationDirectory);
            if (!Directory.Exists(directory)) return result;
            var paths = Directory.GetFileSystemEntries(directory);
            if (paths.Length > FreeConsultationMax) throw new InvalidDataException("自由相談記録の保存上限を超えています。");
            foreach (var path in paths)
            {
                if (!File.Exists(path) || Path.GetExtension(path) != ".json") throw new InvalidDataException("自由相談記録に未知のファイル/フォルダがあります。");
                var entry = _files.Read<FreeConsultationRecord>(FreeConsultationDirectory + "/" + Path.GetFileName(path));
                ValidateFreeConsultation(entry);
                if (Path.GetFileNameWithoutExtension(path) != entry.RequestId) throw new InvalidDataException("自由相談の相談IDがファイル名と一致しません。");
                result.Add(entry);
            }
            return result;
        }

        private static void ValidateFreeConsultation(FreeConsultationRecord record)
        {
            RequireGuid(record.RequestId);
            if (record.Version != 1) throw new InvalidDataException("自由相談記録の形式が不正です。");
            var created = ParseTime(record.CreatedAt); var saved = ParseTime(record.RecordedAt);
            if (saved < created) throw new InvalidDataException("回答記録日時が相談作成日時より前です。");
            // 案件の相談と同じ文字数・必須・MD隔離の検証を使う。保存した回答は実行しない。
            record.Transcript();
        }
    }
}
