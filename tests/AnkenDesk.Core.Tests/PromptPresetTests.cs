using System;
using System.IO;
using System.Linq;
using Xunit;

namespace AnkenDesk.Core.Tests
{
    public sealed class PromptPresetTests
    {
        [Fact]
        public void Saves_and_reuses_a_personal_prompt_without_changing_consultation_copy_confirmation()
        {
            using (var dir = new TempDir())
            {
                var path = Path.Combine(dir.Path, "anken.db");
                var text = "箇条書きにしてください。\r\n分からない箇所は明記してください。";
                Guid id;
                using (var db = new AnkenDb(path))
                {
                    Assert.Empty(db.ListPromptPresets());
                    id = db.SavePromptPreset("  確認用  ", text).Id;
                }
                using (var reopened = new AnkenDb(path))
                {
                    var saved = Assert.Single(reopened.ListPromptPresets());
                    Assert.Equal(id, saved.Id);
                    Assert.Equal("確認用", saved.Name);
                    Assert.Equal(text, saved.Text);
                    var exchange = new ManualAiExchange(saved.Text, "選んだ資料だけ", DateTimeOffset.Now);
                    Assert.Throws<InvalidOperationException>(() => exchange.TextForCopy(false));
                    Assert.Contains(text, exchange.TextForCopy(true));
                    Assert.Contains("選んだ資料だけ", exchange.Preview);
                    Assert.DoesNotContain("選んだ資料だけ", saved.Text);
                }
            }
        }

        [Fact]
        public void Old_revisions_cannot_replace_or_delete_a_changed_prompt()
        {
            using (var dir = new TempDir())
            using (var db = new AnkenDb(Path.Combine(dir.Path, "anken.db")))
            {
                var before = db.SavePromptPreset("案内", "以前の文");
                var after = db.SavePromptPreset("案内の修正", "更新後の文", before);
                Assert.Equal(before.Id, after.Id);
                Assert.Equal(2, after.Revision);
                Assert.Throws<InvalidOperationException>(() => db.SavePromptPreset("競合", "古い画面", before));
                Assert.Throws<InvalidOperationException>(() => db.DeletePromptPreset(before));
                Assert.Equal(after.Text, Assert.Single(db.ListPromptPresets()).Text);
                db.DeletePromptPreset(after);
                Assert.Empty(db.ListPromptPresets());
            }
        }

        [Fact]
        public void Rejects_invalid_and_duplicate_entries_and_protects_built_ins()
        {
            using (var dir = new TempDir())
            using (var db = new AnkenDb(Path.Combine(dir.Path, "anken.db")))
            {
                Assert.Throws<ArgumentException>(() => db.SavePromptPreset(" ", "文章"));
                Assert.Throws<ArgumentException>(() => db.SavePromptPreset("名前", " "));
                Assert.Throws<ArgumentException>(() => db.SavePromptPreset("名前", new string('x', ManualAiExchange.MaxTextLength + 1)));
                var builtIn = PromptPreset.BuiltIns.First();
                Assert.Throws<InvalidOperationException>(() => db.SavePromptPreset("名前", "文章", builtIn));
                Assert.Throws<InvalidOperationException>(() => db.DeletePromptPreset(builtIn));
                db.SavePromptPreset("Dummy", "登録した文");
                Assert.Throws<ArgumentException>(() => db.SavePromptPreset(" dummy ", "重複"));
                Assert.Equal("登録した文", Assert.Single(db.ListPromptPresets()).Text);
            }
        }
    }
}
