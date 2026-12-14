using System.IO;
using AnkenDesk.Core;
using Xunit;

namespace AnkenDesk.Core.Tests
{
    /// <summary>閉じるボタンでトレイにしまうかの判断と、二重起動を防ぐ名前（ダミーのパスのみ）。</summary>
    public sealed class TrayResidentTests
    {
        [Fact]
        public void Only_a_close_by_the_user_hides_to_the_tray_and_only_when_chosen()
        {
            Assert.False(TrayResident.ShouldHide(false, true, false)); // 初期値（設定OFF）は従来どおり終了
            Assert.True(TrayResident.ShouldHide(true, true, false));
            Assert.False(TrayResident.ShouldHide(true, false, false)); // Windowsの終了など、本人以外の理由では終了する
            Assert.False(TrayResident.ShouldHide(true, true, true)); // トレイの「終了」を選んだ
        }

        [Fact]
        public void The_instance_name_depends_on_the_data_folder_only()
        {
            var a = Path.Combine(Path.GetTempPath(), "AnkenDeskDummyA");
            var b = Path.Combine(Path.GetTempPath(), "AnkenDeskDummyB");
            Assert.Equal(TrayResident.InstanceName(a), TrayResident.InstanceName(a + Path.DirectorySeparatorChar)); // 末尾の区切りは同じ場所
            Assert.NotEqual(TrayResident.InstanceName(a), TrayResident.InstanceName(b)); // 別データ起動は同時に開ける
            Assert.StartsWith("Local\\AnkenDesk.", TrayResident.InstanceName(a)); // 同じログオンの中だけ
            Assert.Equal(TrayResident.InstanceName(a) + ".Show", TrayResident.ShowRequestName(a));
        }

        [Fact]
        public void The_notice_says_how_to_quit()
        {
            Assert.Contains("「終了」", TrayResident.HiddenNotice(false));
            Assert.Contains("定期的な追跡を続けます", TrayResident.HiddenNotice(true));
            Assert.DoesNotContain("定期的な追跡", TrayResident.HiddenNotice(false));
        }
    }
}
