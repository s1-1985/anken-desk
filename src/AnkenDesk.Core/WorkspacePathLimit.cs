using System;
using System.IO;

namespace AnkenDesk.Core
{
    /// <summary>
    /// 保存ルート（Work space）の深さの上限。案件フォルダは
    /// 「保存ルート\_案件デスク資料\営業案件\yyyyMMdd　案件名(最大24字)　案件ID(32字)」に作り、全体が170字を超えると作れない。
    /// 保存ルートを選んだ時点（設定・復元）で、最長の案件名でも収まるかを先に確かめるために使う。
    /// </summary>
    public static class WorkspacePathLimit
    {
        /// <summary>案件フォルダの絶対パスの上限。派生MDと原子的保存の一時名の分を残すため、Windowsの260字より短い。</summary>
        public const int MaxProjectDirectoryLength = 170;

        /// <summary>保存ルートの下に置く資料保管ルートの名前。</summary>
        public const string DocumentFolderName = "_案件デスク資料";

        /// <summary>案件フォルダ名に入れる案件名の最大字数。</summary>
        public const int MaxProjectNameLength = 24;

        /// <summary>資料保管ルートから見た、案件フォルダの相対パスの最大字数。</summary>
        public static int MaxProjectRelativeLength => "営業案件".Length + 1 + 8 + 1 + MaxProjectNameLength + 1 + 32;

        /// <summary>資料保管ルート（保存ルート\_案件デスク資料）の最大字数。</summary>
        public static int MaxDocumentRootLength => MaxProjectDirectoryLength - 1 - MaxProjectRelativeLength;

        /// <summary>保存ルートの最大字数。</summary>
        public static int MaxWorkspaceRootLength => MaxDocumentRootLength - 1 - DocumentFolderName.Length;

        /// <summary>絶対パスにし、末尾の区切りを除いた字数。案件フォルダを作るときと同じ数え方。</summary>
        public static int Measure(string workspaceRoot)
        {
            if (string.IsNullOrWhiteSpace(workspaceRoot)) throw new ArgumentException("保存先を指定してください。");
            return Path.GetFullPath(workspaceRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Length;
        }

        /// <summary>深すぎるときは理由の文を返す。収まるときはnull。</summary>
        public static string? Check(string workspaceRoot)
        {
            var length = Measure(workspaceRoot);
            if (length <= MaxWorkspaceRootLength) return null;
            return "保存先の場所が深すぎます（" + length + "字。上限は" + MaxWorkspaceRootLength + "字）。\r\n"
                + "このままでは、案件フォルダを作るときに失敗します。もっと浅い場所（ドライブ直下に近いフォルダ）を選んでください。";
        }
    }
}
