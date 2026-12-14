using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace AnkenDesk.Core
{
    // 営業案件のフォルダと、種類ごとのフォルダの雛形（DECISIONS.md 05、schema 16）。
    public sealed partial class AnkenDb
    {
        /// <summary>種類のフォルダの雛形。登録の無い種類は空。</summary>
        public IReadOnlyList<string> GetProjectKindFolderTemplate(string kind)
        {
            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT folder_template FROM project_kind WHERE name=$n";
                cmd.Parameters.AddWithValue("$n", kind ?? "");
                var text = cmd.ExecuteScalar() as string;
                return text == null ? new List<string>() : ProjectFolders.ParseTemplate(text);
            }
        }

        /// <summary>種類のフォルダの雛形を保存する（1行に1つのフォルダ名）。作ったフォルダは変えない。</summary>
        public void SetProjectKindFolderTemplate(string kind, string template)
        {
            var folders = ProjectFolders.ParseTemplate(template);
            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "UPDATE project_kind SET folder_template=$t WHERE name=$n";
                cmd.Parameters.AddWithValue("$n", kind ?? "");
                cmd.Parameters.AddWithValue("$t", string.Join("\n", folders));
                if (cmd.ExecuteNonQuery() != 1) throw new InvalidOperationException("種類が見つかりません。");
            }
        }

        /// <summary>案件のフォルダを作る前の確認用に、場所と中に作るフォルダを決める。フォルダはまだ作らない。</summary>
        public ProjectFolderPlan PlanProjectFolder(Guid projectId, string workspaceRoot)
        {
            var project = GetSalesProject(projectId) ?? throw new InvalidOperationException("案件が見つかりません。");
            if (project.FolderPath.Length > 0) throw new InvalidOperationException("この案件のフォルダは作成済みです。");
            var parent = project.ParentId.HasValue ? GetSalesProject(project.ParentId.Value) : null;
            var relative = ProjectFolders.PlanRelativePath(project, parent);
            var full = ProjectFolders.FullPath(workspaceRoot, relative);
            ProjectFolders.CheckNoLinks(workspaceRoot, full);
            var users = ListSalesProjects().Where(p => p.Id != projectId && p.FolderPath.Length > 0
                && string.Equals(ProjectFolders.FullPath(workspaceRoot, p.FolderPath), full, StringComparison.OrdinalIgnoreCase)).ToList();
            if (users.Count > 0) throw new InvalidOperationException("同じ場所のフォルダを、別の案件「" + users[0].Name + "」が使っています。案件名を変えてから作ってください。");
            var template = GetProjectKindFolderTemplate(project.Kind);
            return new ProjectFolderPlan
            {
                ProjectId = projectId,
                RelativePath = relative,
                FullPath = full,
                AlreadyExists = Directory.Exists(full),
                Subfolders = template.Where(t => !Directory.Exists(System.IO.Path.Combine(full, t))).ToList(),
            };
        }

        /// <summary>
        /// 確認した内容でフォルダを作り、案件に場所を記録する。既にあるフォルダ・ファイルは変えない（消さない・動かさない）。
        /// 確認のあとで案件が変わっていたら（場所が変わる・作成済み・途中がリンクに替わった）、何も作らずに拒否する。
        /// </summary>
        public void CreateProjectFolder(ProjectFolderPlan plan, string workspaceRoot)
        {
            if (plan == null) throw new ArgumentNullException(nameof(plan));
            var current = PlanProjectFolder(plan.ProjectId, workspaceRoot);
            if (!string.Equals(current.RelativePath, plan.RelativePath, StringComparison.Ordinal))
                throw new InvalidOperationException("確認のあとで案件の名前・得意先が変わりました。もう一度やり直してください。");
            Directory.CreateDirectory(current.FullPath);
            foreach (var sub in current.Subfolders) Directory.CreateDirectory(System.IO.Path.Combine(current.FullPath, sub));
            using (var conn = Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "UPDATE sales_project SET folder_path=$f WHERE id=$id AND folder_path=''";
                cmd.Parameters.AddWithValue("$id", plan.ProjectId.ToString("N"));
                cmd.Parameters.AddWithValue("$f", current.RelativePath);
                if (cmd.ExecuteNonQuery() != 1) throw new InvalidOperationException("この案件のフォルダは、他の画面で作成済みです。");
            }
        }

        /// <summary>案件のフォルダの中に、フォルダを1つ足す（雛形に無いもの）。作ったフォルダのフルパスを返す。</summary>
        public string AddProjectSubfolder(Guid projectId, string workspaceRoot, string name)
        {
            ProjectFolders.CheckFolderName(name, "足すフォルダ");
            var project = GetSalesProject(projectId) ?? throw new InvalidOperationException("案件が見つかりません。");
            if (project.FolderPath.Length == 0) throw new InvalidOperationException("先に「フォルダを作る」で案件のフォルダを作ってください。");
            var full = ProjectFolders.FullPath(workspaceRoot, project.FolderPath);
            if (!Directory.Exists(full)) throw new InvalidOperationException("案件のフォルダが見つかりません。\r\n" + full);
            var target = ProjectFolders.FullPath(workspaceRoot, System.IO.Path.Combine(project.FolderPath, name.Trim()));
            if (Directory.Exists(target) || File.Exists(target)) throw new InvalidOperationException("同じ名前のフォルダ（またはファイル）が既にあります。");
            ProjectFolders.CheckNoLinks(workspaceRoot, target);
            Directory.CreateDirectory(target);
            return target;
        }
    }
}
