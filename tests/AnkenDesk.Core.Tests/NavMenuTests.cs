using System.IO;
using AnkenDesk.Core;
using Xunit;

namespace AnkenDesk.Core.Tests
{
    /// <summary>左メニューを畳んでおくか（初期値は広げる）。ダミーのDBのみ。</summary>
    public sealed class NavMenuTests
    {
        [Fact]
        public void Only_one_collapses()
        {
            Assert.False(NavMenu.IsCollapsed((string?)null));
            Assert.False(NavMenu.IsCollapsed(""));
            Assert.False(NavMenu.IsCollapsed("0"));
            Assert.False(NavMenu.IsCollapsed("x"));
            Assert.True(NavMenu.IsCollapsed("1"));
            Assert.True(NavMenu.IsCollapsed(" 1 "));
        }

        [Fact]
        public void Starts_expanded_and_remembers_the_choice()
        {
            using (var t = new TempDir())
            using (var db = new AnkenDb(Path.Combine(t.Path, "a.db")))
            {
                Assert.False(NavMenu.IsCollapsed(db));
                NavMenu.Set(db, true);
                Assert.True(NavMenu.IsCollapsed(db));
                NavMenu.Set(db, false);
                Assert.False(NavMenu.IsCollapsed(db));
            }
        }

        [Fact]
        public void Collapsing_gives_the_table_at_least_230px()
        {
            Assert.True(NavMenu.ExpandedWidth - NavMenu.CollapsedWidth >= 230);
        }
    }
}
