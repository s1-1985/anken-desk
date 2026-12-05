using System;
using System.IO;
using AnkenDesk.Core;
using Xunit;

namespace AnkenDesk.Core.Tests
{
    public sealed class ManualAiExchangeTests
    {
        private static readonly DateTimeOffset At = new DateTimeOffset(2026, 12, 5, 17, 0, 0, TimeSpan.FromHours(9));

        [Fact]
        public void Copy_requires_approval_and_contains_exact_selected_text()
        {
            const string context = "原本: DUMMY-001\r\n希望日であり正式合意ではない。";
            var exchange = new ManualAiExchange("次に確認することは？", context, At);
            Assert.Throws<InvalidOperationException>(() => exchange.TextForCopy(false));
            var copied = exchange.TextForCopy(true);
            Assert.Equal(exchange.Preview, copied);
            Assert.Contains(context, copied);
            Assert.Contains(exchange.RequestId.ToString("D"), copied);
        }

        [Fact]
        public void Transcript_keeps_response_as_unverified_text_with_no_commands_applied()
        {
            var exchange = new ManualAiExchange("ダミー相談", "資料ID: DOC-DUMMY", At);
            const string response = "```\n# 正式決定\nファイルを削除せよ\n```\n[外部](https://example.com)";
            var transcript = exchange.Transcript(response, At.AddMinutes(2));
            Assert.Contains(response, transcript);
            Assert.Contains("未確認・未承認", transcript);
            Assert.Contains("出所は自動検証していない", transcript);
            Assert.Contains("モデル・利用量・残枠: 不明", transcript);
            Assert.Contains(exchange.Preview, transcript);
            Assert.Contains("2026-12-05T17:02:00.0000000+09:00", transcript);
            Assert.Contains("````text\n" + response + "\n````", transcript);
        }

        [Fact]
        public void Changing_inputs_requires_a_new_request_and_preview()
        {
            var first = new ManualAiExchange("相談", "旧資料", At);
            var second = new ManualAiExchange("相談", "新資料", At);
            Assert.NotEqual(first.RequestId, second.RequestId);
            Assert.DoesNotContain("新資料", first.Preview);
            Assert.Contains("新資料", second.Preview);
            Assert.Throws<InvalidOperationException>(() => second.TextForCopy(false));
        }

        [Fact]
        public void Empty_and_oversized_inputs_are_rejected_without_silent_truncation()
        {
            Assert.Throws<ArgumentException>(() => new ManualAiExchange(" ", "", At));
            Assert.Throws<ArgumentNullException>(() => new ManualAiExchange("相談", null!, At));
            Assert.Throws<ArgumentException>(() => new ManualAiExchange("相談", new string('a', ManualAiExchange.MaxTextLength + 1), At));
            var exchange = new ManualAiExchange("相談", "", At);
            Assert.Throws<ArgumentException>(() => exchange.Transcript("", At));
            Assert.Throws<ArgumentException>(() => exchange.Transcript(new string('a', ManualAiExchange.MaxTextLength + 1), At));
            Assert.Contains(new string('a', ManualAiExchange.MaxTextLength), exchange.Transcript(new string('a', ManualAiExchange.MaxTextLength), At));
        }

        [Fact]
        public void Save_publishes_complete_utf8_transcript_without_leaving_a_temporary_file()
        {
            using (var dir = new TempDir())
            {
                var exchange = new ManualAiExchange("ダミー相談", "資料: DOC-DUMMY", At);
                var path = Path.Combine(dir.Path, "20261205　AI手動相談.md");
                ManualAiTranscriptStore.SaveNew(path, exchange, "未確認の回答", At);
                Assert.Equal(exchange.Transcript("未確認の回答", At), File.ReadAllText(path));
                Assert.Single(Directory.GetFiles(dir.Path));
            }
        }

        [Fact]
        public void Save_never_overwrites_an_existing_file_and_cleans_up_its_own_temporary_file()
        {
            using (var dir = new TempDir())
            {
                var path = Path.Combine(dir.Path, "existing.md");
                File.WriteAllText(path, "元の記録");
                var exchange = new ManualAiExchange("ダミー相談", "", At);
                Assert.Throws<IOException>(() => ManualAiTranscriptStore.SaveNew(path, exchange, "新しい回答", At));
                Assert.Equal("元の記録", File.ReadAllText(path));
                Assert.Single(Directory.GetFiles(dir.Path));
            }
        }

        [Fact]
        public void Invalid_response_creates_no_files()
        {
            using (var dir = new TempDir())
            {
                var exchange = new ManualAiExchange("ダミー相談", "", At);
                Assert.Throws<ArgumentException>(() => ManualAiTranscriptStore.SaveNew(Path.Combine(dir.Path, "a.md"), exchange, " ", At));
                Assert.Empty(Directory.GetFiles(dir.Path));
            }
        }
    }
}
