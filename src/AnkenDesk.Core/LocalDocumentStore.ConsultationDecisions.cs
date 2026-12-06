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
        public static IReadOnlyList<string> ConsultationDecisionStates { get; } = Array.AsReadOnly(new[] { "採用", "一部採用", "見送り", "保留", "撤回" });

        public ConsultationDecisionSnapshot ReadConsultationDecision(Guid projectId, string requestId)
        {
            RequireGuid(requestId);
            using (_files.Lock()) return ReadDecisionSnapshot(projectId, requestId);
        }
        private ConsultationDecisionSnapshot ReadDecisionSnapshot(Guid projectId, string requestId)
        {
            var record = ReadConsultationRecords().SingleOrDefault(r => r.ProjectId == projectId.ToString("N") && r.RequestId == requestId)
                ?? throw new InvalidOperationException("この案件に指定の相談はありません。");
            var hash = ConsultationRecordHash(requestId);
            return new ConsultationDecisionSnapshot { Consultation = record, ConsultationHash = hash, History = ReadDecisionEvents(record, hash) };
        }

        public ConsultationDecisionWriteResult SaveConsultationDecision(Guid projectId, string requestId, string expectedConsultationHash,
            Guid eventId, long expectedRevision, string state, string scope, string reason, bool userConfirmed, DateTimeOffset now)
        {
            if (!userConfirmed) throw new InvalidOperationException("採否・対象範囲・理由を本人の判断として確認してください。");
            RequireGuid(requestId);
            if (eventId == Guid.Empty || expectedRevision < 0 || expectedRevision > 100) throw new ArgumentException("判断イベントIDまたは版が不正です。");
            using (_files.Lock())
            {
                var snapshot = ReadDecisionSnapshot(projectId, requestId);
                if (snapshot.ConsultationHash != expectedConsultationHash)
                    throw new InvalidOperationException("相談の正本が変わっています。読み直してから判断してください。");
                var entry = new ConsultationDecision { EventId = eventId.ToString("N"), ProjectId = projectId.ToString("N"), RequestId = requestId,
                    ConsultationHash = snapshot.ConsultationHash, Revision = checked(expectedRevision + 1), State = state,
                    Scope = (scope ?? "").Trim(), Reason = (reason ?? "").Trim(), UserConfirmed = true, RecordedAt = now.ToString("O", CultureInfo.InvariantCulture) };
                ValidateDecision(entry);
                var history = snapshot.History.ToList();
                var retry = history.SingleOrDefault(e => e.EventId == entry.EventId);
                if (retry != null)
                {
                    if (retry.Revision != entry.Revision || retry.State != entry.State || retry.Scope != entry.Scope || retry.Reason != entry.Reason)
                        throw new InvalidOperationException("同じ判断イベントIDを変更内容で再利用できません。");
                    entry = retry;
                }
                else
                {
                    if (expectedRevision != history.Count) throw new InvalidOperationException("別の画面で判断が更新されています。読み直してください。");
                    if (history.Count >= 100) throw new InvalidDataException("この相談の判断履歴は100件が上限です。");
                    if (entry.State == "撤回" && history.Count == 0) throw new InvalidOperationException("撤回する以前の判断がありません。");
                    if (now < ParseTime(history.LastOrDefault()?.RecordedAt ?? snapshot.Consultation.RecordedAt))
                        throw new InvalidDataException("判断記録日時が直前の記録より前です。PCの日時を確認してください。");
                    _files.MakeDirectory("相談判断"); _files.MakeDirectory("相談判断/" + requestId);
                    _files.WriteNew("相談判断/" + requestId + "/" + DecisionFileName(entry), entry);
                }
                var result = new ConsultationDecisionWriteResult { Entry = entry };
                try { RebuildConsultationDecisionViews(ReadProject("案件索引/" + entry.ProjectId + ".json"), ReadConsultationRecords()); }
                catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException)
                { result.ViewError = "判断履歴の正本JSONは保存済み。MDの更新を保留しました。" + ex.Message; }
                return result;
            }
        }
        private string ConsultationRecordHash(string requestId) => DocumentStoreFiles.HashFile(_files.PathOf("相談記録/" + requestId + ".json"));
        private static string DecisionFileName(ConsultationDecision entry) => entry.Revision.ToString("D4", CultureInfo.InvariantCulture) + "_" + entry.EventId + ".json";
        private static void ValidateDecision(ConsultationDecision entry)
        {
            RequireGuid(entry.EventId); RequireGuid(entry.ProjectId); RequireGuid(entry.RequestId);
            if (entry.Version != 1 || !entry.UserConfirmed || entry.Revision < 1 || !ConsultationDecisionStates.Contains(entry.State)
                || string.IsNullOrWhiteSpace(entry.Scope) || entry.Scope.Length > 4000 || string.IsNullOrWhiteSpace(entry.Reason) || entry.Reason.Length > 2000
                || entry.ConsultationHash == null || entry.ConsultationHash.Length != 64 || entry.ConsultationHash.Any(c => !"0123456789abcdef".Contains(c)))
                throw new InvalidDataException("採否・対象範囲（1〜4000文字）・理由（1〜2000文字）・相談の根拠を確認してください。");
            ParseTime(entry.RecordedAt);
        }
        private List<ConsultationDecision> ReadDecisionEvents(ProjectConsultationRecord record, string hash)
        {
            var result = new List<ConsultationDecision>(); var directory = _files.PathOf("相談判断/" + record.RequestId);
            if (!Directory.Exists(directory)) return result;
            var paths = Directory.GetFileSystemEntries(directory).OrderBy(p => p, StringComparer.Ordinal).ToList();
            if (paths.Count > 100) throw new InvalidDataException("判断履歴の上限を超えています。");
            var time = ParseTime(record.RecordedAt); var ids = new HashSet<string>();
            foreach (var path in paths)
            {
                if (!File.Exists(path) || Path.GetExtension(path) != ".json") throw new InvalidDataException("判断履歴に未知のファイル/フォルダがあります。");
                var entry = _files.Read<ConsultationDecision>("相談判断/" + record.RequestId + "/" + Path.GetFileName(path)); ValidateDecision(entry);
                var at = ParseTime(entry.RecordedAt);
                if (entry.ProjectId != record.ProjectId || entry.RequestId != record.RequestId || entry.ConsultationHash != hash
                    || entry.Revision != result.Count + 1 || Path.GetFileName(path) != DecisionFileName(entry) || !ids.Add(entry.EventId)
                    || at < time || (result.Count == 0 && entry.State == "撤回"))
                    throw new InvalidDataException("判断の案件・相談の根拠・履歴順序が一致しません。");
                result.Add(entry); time = at;
            }
            return result;
        }
        private void ValidateConsultationDecisionBackup()
        {
            var root = _files.PathOf("相談判断"); if (!Directory.Exists(root)) return;
            var records = ReadConsultationRecords().ToDictionary(r => r.RequestId);
            var paths = Directory.GetFileSystemEntries(root);
            if (paths.Length > 2000) throw new InvalidDataException("判断対象の相談数が上限を超えています。");
            foreach (var path in paths)
            {
                var id = Path.GetFileName(path); RequireGuid(id); _files.PathOf("相談判断/" + id);
                if (!Directory.Exists(path) || !records.TryGetValue(id, out var record)) throw new InvalidDataException("判断履歴の参照先相談がありません。");
                ReadDecisionEvents(record, ConsultationRecordHash(id));
            }
        }
        public void RefreshConsultationDecisions(Guid projectId)
        { using (_files.Lock()) RebuildConsultationDecisionViews(ReadProject("案件索引/" + projectId.ToString("N") + ".json"), ReadConsultationRecords()); }
        private void RebuildConsultationDecisionViews(ProjectStorageManifest project, List<ProjectConsultationRecord> records)
        {
            var index = new StringBuilder("# 相談に対する本人の判断\n\n案件ID: " + project.ProjectId + "\n\n採否は本人の方針判断であり、AI回答の事実確認・相手との正式合意・実行済みを意味しない。\n\n");
            var any = false;
            foreach (var record in records.Where(r => r.ProjectId == project.ProjectId).OrderBy(r => r.RequestId, StringComparer.Ordinal))
            {
                var events = ReadDecisionEvents(record, ConsultationRecordHash(record.RequestId));
                if (events.Count == 0) continue;
                any = true; _files.MakeDirectory("相談判断表示");
                var file = ParseTime(record.RecordedAt).ToString("yyyyMMdd", CultureInfo.InvariantCulture) + "　" + record.RequestId + ".md";
                var md = new StringBuilder("# 相談に対する本人の判断履歴\n\n相談ID: " + record.RequestId + " / 案件ID: " + project.ProjectId
                    + "\n\n本人の採否と理由の記録。AI回答の確認状態・正式合意・実行状態は別。\n\n");
                foreach (var entry in events)
                    md.Append("## 版 ").Append(entry.Revision).Append(" / ").Append(entry.State).Append("\n\n記録日時: ").Append(entry.RecordedAt)
                        .Append("\n\nイベントID: ").Append(entry.EventId).Append("\n\n相談正本SHA-256: ").Append(entry.ConsultationHash)
                        .Append("\n\n対象・採用範囲:\n\n").Append(DecisionBlock(entry.Scope)).Append("\n\n理由:\n\n").Append(DecisionBlock(entry.Reason)).Append("\n\n");
                _files.WriteView("相談判断表示/" + file, md.ToString());
                index.Append("- [").Append(Text(record.Title)).Append("](../../").Append(Uri.EscapeDataString("相談判断表示")).Append('/').Append(Uri.EscapeDataString(file))
                    .Append(") / ").Append(record.RequestId).Append(" / 最新記録（対象範囲を参照）: ").Append(events.Last().State).Append(" / 版 ").Append(events.Count).Append('\n');
            }
            if (any) _files.WriteView(project.RelativeDirectory + "/相談判断.md", index.ToString());
        }
        private static string DecisionBlock(string value)
        { var fence = "```"; while (value.Contains(fence)) fence += "`"; return fence + "text\n" + value + "\n" + fence; }
    }
}
