using System;
using System.Linq;

namespace AnkenDesk.Core
{
    /// <summary>
    /// 起動時のメール追跡（アプリを閉じていた間のメールを取りに行く。DECISIONS.md 24の一部）。
    /// 設定で選んだときだけ行う（初期値は行わない）。Outlookは起動しない（起動中のときだけつなぐ）。
    /// </summary>
    public static class MailCatchUp
    {
        public const string SettingKey = "track_mail_on_startup";

        /// <summary>行うならnull。行わないなら、その理由（画面に出す。設定がOFFなら空文字）。</summary>
        public static string? SkipReason(bool enabled, int enabledWatches)
        {
            if (!enabled) return "";
            if (enabledWatches == 0) return "追跡中の会話がないため、起動時の追跡は行いませんでした。";
            return null;
        }

        public static int EnabledWatches(AnkenDb db) => db.ListMailWatches().Count(w => w.Enabled);

        /// <summary>結果の短い表示（左メニューの下に出す）。</summary>
        public static string Describe(MailSyncResult result, DateTimeOffset finishedAt) => Describe(result, finishedAt, "起動時");

        /// <summary>結果の短い表示。label は「起動時」「定期」など（MAIL_PERIODIC_TRACKING.md）。</summary>
        public static string Describe(MailSyncResult result, DateTimeOffset finishedAt, string label)
        {
            var head = "メール追跡（" + label + "） " + finishedAt.ToLocalTime().ToString("HH:mm") + "\r\n";
            var body = "取得 " + result.Imported + "件・保存済み " + result.AlreadySaved + "件";
            if (result.NewCandidates > 0) body += "・別の会話の候補 " + result.NewCandidates + "件（メール追跡の画面で確認）"; // MAIL_THREAD_CANDIDATES.md
            return head + body + (result.Errors.Count == 0 ? "" : "\r\n▲ エラー " + result.Errors.Count + "件（ここを押すと詳細）");
        }
    }
}
