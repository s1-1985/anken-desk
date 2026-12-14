using System;
using AnkenDesk.Core;
using Xunit;

namespace AnkenDesk.Core.Tests
{
    /// <summary>Windowsにサインインしたときの自動起動の登録内容と、起動のしかた（ダミーのパスのみ）。</summary>
    public sealed class AutoStartTests
    {
        private const string Exe = @"C:\Tools\AnkenDesk\AnkenDesk.exe";

        [Fact]
        public void The_startup_argument_is_removed_before_the_data_directory_is_read()
        {
            bool startup;
            Assert.Empty(AutoStart.StripStartupArgument(new[] { "--startup" }, out startup));
            Assert.True(startup);
            Assert.Equal(new[] { "--data-dir", @"D:\試験" }, AutoStart.StripStartupArgument(new[] { "--startup", "--data-dir", @"D:\試験" }, out startup));
            Assert.True(startup);
            Assert.Equal(new[] { "--data-dir", @"D:\試験" }, AutoStart.StripStartupArgument(new[] { "--data-dir", @"D:\試験" }, out startup));
            Assert.False(startup);
            Assert.Empty(AutoStart.StripStartupArgument(new string[0], out startup));
            Assert.False(startup);
        }

        [Fact]
        public void The_command_line_quotes_paths_and_keeps_the_alternate_data_directory()
        {
            Assert.Equal("\"" + Exe + "\" --startup", AutoStart.CommandLine(Exe, null));
            Assert.Equal("\"" + Exe + "\" --startup --data-dir \"D:\\試験 データ\"", AutoStart.CommandLine(Exe, @"D:\試験 データ"));
            Assert.Throws<ArgumentException>(() => AutoStart.CommandLine("", null));
            Assert.Throws<ArgumentException>(() => AutoStart.CommandLine("C:\\a\"b.exe", null));
            Assert.True(AutoStart.IsRegistered(" \"c:\\tools\\ankendesk\\ankendesk.exe\" --startup ", AutoStart.CommandLine(Exe, null)));
            Assert.False(AutoStart.IsRegistered("\"" + Exe + "\"", AutoStart.CommandLine(Exe, null))); // 古い・別の登録
            Assert.False(AutoStart.IsRegistered(null, AutoStart.CommandLine(Exe, null)));
        }

        [Fact]
        public void Each_data_directory_has_its_own_entry_name()
        {
            Assert.Equal("AnkenDesk", AutoStart.ValueName(null));
            var a = AutoStart.ValueName(@"D:\試験A");
            Assert.StartsWith("AnkenDesk.", a);
            Assert.Equal(16 + "AnkenDesk.".Length, a.Length);
            Assert.NotEqual(a, AutoStart.ValueName(@"D:\試験B"));
            Assert.Equal(a, AutoStart.ValueName(@"d:\試験a"));
        }

        [Fact]
        public void Signed_in_start_goes_to_the_tray_only_when_closing_to_the_tray_is_chosen()
        {
            Assert.Equal(StartupWindow.Normal, AutoStart.WindowFor(false, true));
            Assert.Equal(StartupWindow.Tray, AutoStart.WindowFor(true, true));
            Assert.Equal(StartupWindow.Minimized, AutoStart.WindowFor(true, false));
        }
    }
}
