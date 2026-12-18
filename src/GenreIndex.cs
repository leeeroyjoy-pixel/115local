using System.IO;
using System.Text.Json;
using Microsoft.Data.Sqlite;
namespace Local115;

record GenreCount(string name, int count);

// Keyed by the two local snapshots. The cache contains only exact tags and integer work IDs.
sealed class GenreIndex
{
    readonly Dictionary<string, int[]> ids;
    public readonly GenreCount[] choices;
    public GenreIndex(SqliteConnection db)
    {
        static string Stamp(string file)
        {
            var info = new FileInfo(Paths.Data(file));
            return $"{info.Length}:{info.LastWriteTimeUtc.Ticks}";
        }
        string stamp = Stamp("catalog.db") + "|" + Stamp("wiki.db");
        string path = Paths.Cache("genres-v1.json");
        ids = TryRead(path, stamp) ?? Build(db, path, stamp);
        choices = ids.Select(x => new GenreCount(x.Key, x.Value.Length)).OrderByDescending(x => x.count).ThenBy(x => x.name).ToArray();
    }
    record Cache(string stamp, Dictionary<string, int[]> index);
    static Dictionary<string, int[]>? TryRead(string path, string stamp)
    {
        try
        {
            using var file = File.OpenRead(path);
            var cache = JsonSerializer.Deserialize<Cache>(file);
            if (cache?.stamp == stamp) return cache.index;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        return null;
    }
    static Dictionary<string, int[]> Build(SqliteConnection db, string path, string stamp)
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = "select id,doc from ref.works union all select id,doc from supplement";
        using var rd = cmd.ExecuteReader();
        Dictionary<string, List<int>> groups = [];
        while (rd.Read())
        {
            int id = rd.GetInt32(0);
            using var doc = JsonDocument.Parse(rd.GetString(1));
            if (!doc.RootElement.TryGetProperty("tags", out var tags) || tags.ValueKind != JsonValueKind.Array) continue;
            foreach (var t in tags.EnumerateArray())
            {
                string name = t.GetString()?.Trim() ?? "";
                if (name == "") continue;
                if (!groups.TryGetValue(name, out var list)) groups[name] = list = [];
                if (list.Count == 0 || list[^1] != id) list.Add(id);
            }
        }
        var index = groups.ToDictionary(x => x.Key, x => x.Value.ToArray());
        try
        {
            var tmp = path + "." + Environment.ProcessId + ".tmp";
            using (var file = File.Create(tmp)) JsonSerializer.Serialize(file, new Cache(stamp, index));
            File.Move(tmp, path, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Paths.Log("genre cache write skipped"); }
        return index;
    }
    public HashSet<int>? Select(string json, bool all)
    {
        var tags = JsonSerializer.Deserialize<string[]>(json) ?? [];
        if (tags.Length == 0) return null;
        var groups = tags.Distinct().Select(t => ids.GetValueOrDefault(t, Array.Empty<int>())).OrderBy(g => g.Length).ToList();
        var set = groups[0].ToHashSet();
        foreach (var group in groups.Skip(1))
        {
            if (all) set.IntersectWith(group);
            else set.UnionWith(group);
        }
        return set;
    }
}
