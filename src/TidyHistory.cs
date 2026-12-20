using System.IO;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Local115;

partial class TidyRun
{
    public record Batch(string token, string time, string folder, int count);

    static SqliteConnection OpenHistory(string folder)
    {
        Directory.CreateDirectory(folder);
        var db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(folder, "renames.db"), Pooling = false
        }.ToString());
        try
        {
            db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = """
                PRAGMA synchronous=FULL;
                CREATE TABLE IF NOT EXISTS renames(
                    account TEXT NOT NULL, batch TEXT NOT NULL, id TEXT NOT NULL,
                    scope TEXT NOT NULL, original TEXT NOT NULL, name TEXT NOT NULL,
                    verified TEXT NOT NULL, undone TEXT, PRIMARY KEY(account,batch,id)
                );
                """;
            cmd.ExecuteNonQuery();
            return db;
        }
        catch { db.Dispose(); throw; }
    }

    // Commit before clearing pending.json. Read-only audit can safely repeat this
    // local transaction after interruption without issuing a second cloud write.
    static void RememberRename(string folder, Pending p)
    {
        if (p.step.op != "rename" || p.account == null || p.batch == null || p.scope == null) return;
        using var db = OpenHistory(folder);
        using var cmd = db.CreateCommand();
        cmd.Parameters.AddWithValue("$account", p.account);
        cmd.Parameters.AddWithValue("$batch", p.undo ?? p.batch);
        cmd.Parameters.AddWithValue("$id", p.id);
        cmd.Parameters.AddWithValue("$time", DateTime.UtcNow.ToString("O"));
        if (p.undo == null)
        {
            cmd.CommandText = """
                INSERT INTO renames(account,batch,id,scope,original,name,verified)
                VALUES($account,$batch,$id,$scope,$original,$name,$time)
                ON CONFLICT(account,batch,id) DO NOTHING
                """;
            cmd.Parameters.AddWithValue("$scope", JsonSerializer.Serialize(p.scope));
            cmd.Parameters.AddWithValue("$original", JsonSerializer.Serialize(p.step.item));
            cmd.Parameters.AddWithValue("$name", p.step.name);
        }
        else
            cmd.CommandText = "UPDATE renames SET undone=coalesce(undone,$time) WHERE account=$account AND batch=$batch AND id=$id";
        cmd.ExecuteNonQuery();
    }

    public static List<Batch> History(string folder, string account)
    {
        using var db = OpenHistory(folder);
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            SELECT batch,max(verified),scope,count(*) FROM renames
            WHERE account=$account AND undone IS NULL GROUP BY batch ORDER BY max(verified) DESC
            """;
        cmd.Parameters.AddWithValue("$account",account);
        using var reader = cmd.ExecuteReader();
        List<Batch> list = [];
        while (reader.Read())
            list.Add(new(reader.GetString(0),reader.GetString(1),JsonSerializer.Deserialize<TFile>(reader.GetString(2))!.full,reader.GetInt32(3)));
        return list;
    }

    public static async Task<TidyRun> UndoScan(ITidy api, string folder, string batch, Action<string> report, CancellationToken ct)
    {
        List<(TFile original, string name)> entries = [];
        TFile? scope = null;
        using (var db = OpenHistory(folder))
        using (var cmd = db.CreateCommand())
        {
            cmd.CommandText = "SELECT scope,original,name,id FROM renames WHERE account=$account AND batch=$batch AND undone IS NULL ORDER BY rowid DESC";
            cmd.Parameters.AddWithValue("$account",api.AccountId);
            cmd.Parameters.AddWithValue("$batch",batch);
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                scope ??= JsonSerializer.Deserialize<TFile>(reader.GetString(0));
                var f = JsonSerializer.Deserialize<TFile>(reader.GetString(1))!;
                Check(f.hashed && f.id == reader.GetString(3), "改名记录不完整");
                entries.Add((f,reader.GetString(2)));
            }
        }
        if (scope == null) throw new Exception("当前账号没有这批可撤回的改名");
        var run = new TidyRun(api, scope, new(0,true,"","",[]), folder) { undoBatch=batch };
        await run.Current(scope, ct);
        foreach (var group in entries.GroupBy(x => x.original.parent))
        {
            ct.ThrowIfCancellationRequested();
            report($"正在按文件 ID 核对改名记录 {run.files} / {entries.Count}");
            var dir = await api.Detail(group.Key,ct);
            bool valid = dir.item.folder && dir.item.id == group.Key && !TidyRules.Locked(dir.item,true) &&
                (scope.id == "0" || group.Key == scope.id || dir.ancestors.Contains(scope.id));
            var current = valid ? (await api.List(dir.item,ct)).ToDictionary(f => f.id) : [];
            run.items.AddRange(current.Values);
            run.folders++;
            foreach (var (original,name) in group)
            {
                var expected = original with { name=name };
                bool safe = current.TryGetValue(original.id, out var actual) && Same(expected,actual)
                    && !TidyRules.Locked(actual,true) && TidyRules.Valid(original.name);
                run.files++;
                run.rows.Add(new(run.rows.Count, safe ? "undo" : "review", expected, safe ? "rename" : "",
                    safe ? "恢复原名" : "已变动、已移走、受保护或原名无效，跳过", original.parent, original.name, original.dir, null, false, "undo"));
            }
        }
        TidyRules.MarkConflicts(run.rows,run.items);
        return run;
    }
}
