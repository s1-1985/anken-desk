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
    }
}
