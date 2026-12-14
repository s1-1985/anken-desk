using System;
using System.IO;
using AnkenDesk.Core;
using Xunit;

namespace AnkenDesk.Core.Tests
{
    /// <summary>ホームの帯を出すか（初期値は出す）。ダミーのDBのみ。</summary>
    public sealed class HomeBandsTests
    {
        [Fact]
        public void Only_zero_hides_a_band()
        {
            Assert.True(HomeBands.IsShown((string?)null));
            Assert.True(HomeBands.IsShown(""));
            Assert.True(HomeBands.IsShown("1"));
            Assert.True(HomeBands.IsShown("x"));
            Assert.False(HomeBands.IsShown("0"));
            Assert.False(HomeBands.IsShown(" 0 "));
        }

        [Fact]
        public void Bands_start_shown_and_each_is_kept_separately()
        {
            using (var t = new TempDir())
            using (var db = new AnkenDb(Path.Combine(t.Path, "a.db")))
            {
                foreach (var band in HomeBands.All) Assert.True(HomeBands.IsShown(db, band.Key));
                HomeBands.Set(db, HomeBands.Backup, false);
                Assert.False(HomeBands.IsShown(db, HomeBands.Backup));
                Assert.True(HomeBands.IsShown(db, HomeBands.NewMail));
                HomeBands.Set(db, HomeBands.Backup, true);
                Assert.True(HomeBands.IsShown(db, HomeBands.Backup));
                Assert.Throws<ArgumentException>(() => HomeBands.IsShown(db, "home_band_unknown"));
                Assert.Equal(4, HomeBands.All.Count);
            }
        }

        [Fact]
        public void Order_starts_as_default_and_repairs_a_broken_value()
        {
            var defaults = new[] { HomeBands.ProjectDue, HomeBands.Pinned, HomeBands.NewMail, HomeBands.Backup };
            Assert.Equal(defaults, HomeBands.Order((string?)null));
            Assert.Equal(defaults, HomeBands.Order(""));
            // 不明なキー・重複は捨て、足りない帯は初期の順で後ろに足す
            Assert.Equal(new[] { HomeBands.Backup, HomeBands.Pinned, HomeBands.ProjectDue, HomeBands.NewMail },
                HomeBands.Order(" home_band_backup ,home_band_unknown,home_band_pinned,home_band_backup"));
        }

        [Fact]
        public void Order_is_saved_only_when_every_band_appears_once()
        {
            using (var t = new TempDir())
            using (var db = new AnkenDb(Path.Combine(t.Path, "a.db")))
            {
                var order = new[] { HomeBands.NewMail, HomeBands.Backup, HomeBands.ProjectDue, HomeBands.Pinned };
                HomeBands.SetOrder(db, order);
                Assert.Equal(order, HomeBands.Order(db));
                Assert.Throws<ArgumentException>(() => HomeBands.SetOrder(db, new[] { HomeBands.NewMail, HomeBands.Backup, HomeBands.ProjectDue }));
                Assert.Throws<ArgumentException>(() => HomeBands.SetOrder(db, new[] { HomeBands.NewMail, HomeBands.NewMail, HomeBands.ProjectDue, HomeBands.Pinned }));
                Assert.Throws<ArgumentException>(() => HomeBands.SetOrder(db, new[] { HomeBands.NewMail, "home_band_unknown", HomeBands.ProjectDue, HomeBands.Pinned }));
                Assert.Equal(order, HomeBands.Order(db));
                Assert.Equal("新着のメール", HomeBands.Label(HomeBands.NewMail));
            }
        }
    }
}
