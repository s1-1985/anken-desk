using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace AnkenDesk.Core
{
    public sealed partial class LocalDocumentStore
    {
        public ConsultationWriteResult SaveProjectConsultation(SalesProject project, ManualAiExchange exchange,
            string response, bool userConfirmed, DateTimeOffset now)
        {
            if (!userConfirmed) throw new InvalidOperationException("案件への相談保存を確認してください。");
            if (project == null || project.Id == Guid.Empty || string.IsNullOrWhiteSpace(project.Name)) throw new ArgumentException("保存済みの案件を指定してください。");
            if (exchange == null) throw new ArgumentNullException(nameof(exchange));
            var input = new ProjectConsultationRecord { RequestId = exchange.RequestId.ToString("N"), ProjectId = project.Id.ToString("N"),
                ProjectName = project.Name, CreatedAt = exchange.CreatedAt.ToString("O", CultureInfo.InvariantCulture),
                RecordedAt = now.ToString("O", CultureInfo.InvariantCulture), Question = exchange.Question, Context = exchange.Context,
                CopyPreview = exchange.Preview, Response = response };
            ValidateConsultation(input);
            using (_files.Lock()) return WriteProjectConsultation(project, input);
        }

        /// <summary>鍵を持った状態で呼ぶ。案件の相談記録を1件書く（同じ内容の再保存は何もしない）。</summary>
        private ConsultationWriteResult WriteProjectConsultation(SalesProject project, ProjectConsultationRecord input)
        {
            ValidateConsultation(input);
            var records = ReadConsultationRecords();
            var record = records.SingleOrDefault(r => r.RequestId == input.RequestId);
            if (record != null && (record.ProjectId != input.ProjectId || record.Question != input.Question || record.Context != input.Context
                || record.Response != input.Response || record.CreatedAt != input.CreatedAt))
                throw new InvalidOperationException("同じ相談IDは保存済みです。別の案件や変更した回答で上書きできません。新しい相談として作成してください。");
            if (record == null && (records.Count >= 2000 || records.Count(r => r.ProjectId == input.ProjectId) >= 500))
                throw new InvalidDataException("相談の保存上限です（全体2000件・案件500件）。");
            var manifest = EnsureProject(project);
            if (record == null)
            {
                _files.MakeDirectory("相談記録");
                _files.WriteNew("相談記録/" + input.RequestId + ".json", input);
                record = input; records.Add(record);
            }
            var result = new ConsultationWriteResult { Record = record };
            try { RebuildConsultationViews(manifest, records); }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException)
            { result.ViewError = "相談の正本JSONは保存済み。MDの更新を保留しました。" + ex.Message; }
            return result;
        }

        public IReadOnlyList<ProjectConsultationRecord> ListProjectConsultations(Guid projectId)
        {
            if (projectId == Guid.Empty) throw new ArgumentException("案件IDが空です。");
            using (_files.Lock()) return ReadConsultationRecords().Where(r => r.ProjectId == projectId.ToString("N"))
                .OrderByDescending(r => ParseTime(r.RecordedAt)).ThenBy(r => r.RequestId, StringComparer.Ordinal).ToList();
        }
        public ProjectConsultationRecord ReadProjectConsultation(Guid projectId, string requestId)
        {
            RequireGuid(requestId);
            using (_files.Lock()) return ReadConsultationRecords().SingleOrDefault(r => r.ProjectId == projectId.ToString("N") && r.RequestId == requestId)
                ?? throw new InvalidOperationException("この案件に指定の相談はありません。");
        }
        public void RefreshProjectConsultations(Guid projectId)
        {
            using (_files.Lock()) RebuildConsultationViews(ReadProject("案件索引/" + projectId.ToString("N") + ".json"), ReadConsultationRecords());
        }
        private List<ProjectConsultationRecord> ReadConsultationRecords()
        {
            var result = new List<ProjectConsultationRecord>(); var directory = _files.PathOf("相談記録");
            if (!Directory.Exists(directory)) return result;
            var paths = Directory.GetFileSystemEntries(directory);
            if (paths.Length > 2000) throw new InvalidDataException("相談記録の保存上限を超えています。");
            foreach (var path in paths)
            {
                if (!File.Exists(path) || Path.GetExtension(path) != ".json") throw new InvalidDataException("相談記録に未知のファイル/フォルダがあります。");
                var entry = _files.Read<ProjectConsultationRecord>("相談記録/" + Path.GetFileName(path));
                ValidateConsultation(entry);
                if (Path.GetFileNameWithoutExtension(path) != entry.RequestId) throw new InvalidDataException("相談IDがファイル名と一致しません。");
                ReadProject("案件索引/" + entry.ProjectId + ".json"); result.Add(entry);
            }
            if (result.GroupBy(r => r.ProjectId).Any(g => g.Count() > 500)) throw new InvalidDataException("案件の相談上限を超えています。");
            return result;
        }
        private static void ValidateConsultation(ProjectConsultationRecord record)
        {
            RequireGuid(record.RequestId); RequireGuid(record.ProjectId);
            if (record.Version != 1 || string.IsNullOrWhiteSpace(record.ProjectName) || record.ProjectName.Length > 200)
                throw new InvalidDataException("相談記録の形式が不正です。");
            var created = ParseTime(record.CreatedAt); var saved = ParseTime(record.RecordedAt);
            if (saved < created) throw new InvalidDataException("回答記録日時が相談作成日時より前です。");
            // 既存と同じ文字数・必須・MD隔離の検証を使う。保存した回答は実行しない。
            record.Transcript();
        }
        private void RebuildConsultationViews(ProjectStorageManifest project, List<ProjectConsultationRecord> records)
        {
            var selected = records.Where(r => r.ProjectId == project.ProjectId).OrderByDescending(r => ParseTime(r.RecordedAt)).ThenBy(r => r.RequestId, StringComparer.Ordinal).ToList();
            if (selected.Count == 0) return;
            _files.MakeDirectory("相談全文");
            var index = new StringBuilder("# 案件の手動相談履歴\n\n案件ID: " + project.ProjectId + "\n\nすべて未確認・未承認の回答。正式合意や採用済みの方針ではない。\n\n");
            foreach (var r in selected)
            {
                var file = ParseTime(r.RecordedAt).ToString("yyyyMMdd", CultureInfo.InvariantCulture) + "　" + r.RequestId + ".md";
                _files.WriteView("相談全文/" + file, r.Transcript());
                index.Append("- ").Append(Text(r.RecordedAt)).Append(" / [").Append(Text(r.Title)).Append("](../../")
                    .Append(Uri.EscapeDataString("相談全文")).Append('/').Append(Uri.EscapeDataString(file)).Append(") / ").Append(r.RequestId).Append('\n');
            }
            _files.WriteView(project.RelativeDirectory + "/相談履歴.md", index.ToString());
        }
    }
}
