using System.Text.Json;
using Microsoft.Data.Sqlite;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
namespace Local115;

partial class LiveStore : IDisposable
{
    readonly SqliteConnection db;
    public LiveStore(string? folder = null)
    {
        string Data(string n) => folder == null ? Paths.Data(n) : Path.Combine(folder, n);
        db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Data("wiki.db"), Mode = SqliteOpenMode.ReadWrite, Pooling = false, DefaultTimeout = 8 }.ToString()); db.Open();
        Exec("attach database $p0 as ref", Data("catalog.db"));
        Exec("pragma busy_timeout=6000");
    }
    public void Dispose() => db.Dispose();
    SqliteCommand Q(string sql, params object[] vals)
    {
        var cmd = db.CreateCommand(); cmd.CommandText = sql;
        for (int i = 0; i < vals.Length; i++) cmd.Parameters.AddWithValue("$p" + i, vals[i]); return cmd;
    }
    void Exec(string sql, params object[] vals) { using var c = Q(sql, vals); c.ExecuteNonQuery(); }
    string Get(string sql, params object[] vals) { using var c = Q(sql, vals); return c.ExecuteScalar()?.ToString() ?? ""; }
    int Num(string sql, params object[] vals) => int.TryParse(Get(sql, vals), out int n) ? n : 0;
    T Atomic<T>(Func<T> f)
    {
        Exec("begin immediate");
        try { T r = f(); Exec("commit"); return r; } catch { Exec("rollback"); throw; }
    }
    public string State(string key) => Get("select v from syncState where k=$p0", key);
    public void Put(string key, string value) => Exec("insert or replace into syncState values($p0,$p1)", key, value);
    public object Status() => new
    {
        archive = State("archiveMode") == "bundled" ? "内置资料已就绪 · 121,118 部作品" : Checkpoint()?.Label ?? "尚未读取月份",
        archiveMode = State("archiveMode"),
        archiveError = State("archiveError"),
        works = State("works"),
        pool = State("pool"),
        translate = State("translate"),
        attempt = State("attempt"),
        last = State("last"),
        auto = State("auto") != "0",
        translateAuto = State("translateAuto") != "0",
        queue = Num("select count(*) from pending"),
        avatars = State("avatars"),
        person = State("person"),
        month = State("month"),
        reports = State("reports"),
        cursor = State("cursor")
    };
    Meta? MetaById(int i)
    {
        string doc = Get("select doc from ref.works where id=$p0 union all select doc from supplement where id=$p0", i);
        return doc == "" ? null : JsonSerializer.Deserialize<Meta>(doc);
    }
    static string[] Keys(Meta m) => m.codes.Select(Codes.Key).Where(x => x.Length > 1).Distinct().ToArray();
    static string Standard(string[] codes)
    {
        string code = codes.FirstOrDefault(x => Regex.IsMatch(x, @"^[a-zA-Z0-9]+-\d{3,}$")) ?? codes.FirstOrDefault(x => x != "") ?? "";
        if (code.Contains('-')) return code.ToUpperInvariant();
        var n = Regex.Match(Codes.Key(code), @"^([a-z]+)(\d+)$");
        return n.Success ? n.Groups[1].Value.ToUpperInvariant() + "-" + n.Groups[2].Value.PadLeft(3, '0') : code.ToUpperInvariant();
    }
    string Words(Meta m, string code)
    {
        var terms = new List<string> { code, m.title, m.zh, m.studio, m.series, m.label, m.director };
        terms.AddRange(m.codes.Concat(Keys(m)).Concat(m.tags).Concat(m.cast).Concat(m.actors));
        foreach (var person in m.cast)
        {
            string aliases = Get("select items from ref.aliases where name=$p0", person);
            if (aliases != "") terms.AddRange(JsonSerializer.Deserialize<string[]>(aliases) ?? []);
        }
        return Regex.Replace(string.Join('|', terms.Where(s => s != "").Distinct()).Normalize(NormalizationForm.FormKC).ToLowerInvariant(), @"[\s._-]+", "");
    }
    void Index(Meta m, bool extra, string month)
    {
        int i = m.mid;
        var keys = Keys(m); string doc = JsonSerializer.Serialize(m);
        if (extra) Exec("insert or replace into supplement values($p0,$p1,$p2)", i, keys.First(), doc);
        else
        {
            Exec("insert or replace into ref.works values($p0,$p1)", i, doc);
            foreach (var key in keys) Exec("insert or ignore into ref.codes values($p0,$p1)", key, i);
        }
        string code = Standard(m.codes), date = m.date.Replace('/', '-').Replace('.', '-');
        if (!Regex.IsMatch(date, @"^\d{4}-\d\d")) date = month;
        Exec("insert or replace into listing values($p0,$p1,$p2,exists(select 1 from resources where id=$p0),$p3)", i, code, date, extra ? 1 : 0);
        Exec("insert or replace into search values($p0,$p1)", i, Words(m, code));
        Exec("delete from facets where id=$p0", i);
        void Facet(string kind, string name) { if (name != "") Exec("insert into facets values($p0,$p1,$p2)", kind, name, i); }
        foreach (var n in m.cast) Facet("cast", n);
        foreach (var n in m.actors) Facet("actors", n);
        Facet("studio", m.studio); Facet("director", m.director); Facet("label", m.label); Facet("series", m.series);
        if (m.zh == "" && m.title != "" && !m.codes.Contains(m.title)) Exec("insert or ignore into pending(id) values($p0)", i);
    }
    void Title(int id, string zh, bool manual)
    {
        var m = MetaById(id) ?? throw new Exception("作品不存在");
        if (!manual && m.zh != "") { Exec("delete from pending where id=$p0", id); return; }
        m.zh = zh;
        string doc = JsonSerializer.Serialize(m);
        Exec("update ref.works set doc=$p1 where id=$p0", id, doc);
        Exec("update supplement set doc=$p1 where id=$p0", id, doc);
        Exec("update search set words=$p1 where id=$p0", id, Words(m, Standard(m.codes)));
        if (manual) Exec("insert or replace into customTitle values($p0,$p1)", id, zh);
        Exec("delete from pending where id=$p0", id);
    }
    public void Edit(int id, string text)
    {
        if (text.Trim().Length is 0 or > 1500) throw new Exception("请填写有效标题");
        Atomic(() => { Title(id, text.Trim(), true); return 0; });
    }
    int Find(string k)
    {
        return Num("select case when count(*)=1 then min(id) when count(*)=0 then 0 else -1 end from ref.codes where k=$p0", k);
    }
    int Extra(string k) => Num("select id from supplement where k=$p0", k);
    record Post(string post, Meta meta);
    string Merge(IEnumerable<Post> posts, string month, CancellationToken ct, Action? checkpoint = null) => Atomic(() =>
    {
        int added = 0, filled = 0, conflicts = 0;
        int next = Num("select max(id) from ref.works where id<1000000000") + 1;
        foreach (var row in posts)
        {
            ct.ThrowIfCancellationRequested();
            var m = row.meta; var keys = Keys(m);
            int id = Num("select id from posts where post=$p0", row.post);
            if (id == 0)
            {
                var ids = keys.Select(Find).Where(x => x != 0).Distinct().ToArray();
                if (ids.Length > 1 || ids.Contains(-1)) { conflicts++; continue; }
                id = ids.FirstOrDefault();
            }
            if (id > 0)
            {
                var old = MetaById(id)!;
                if (!Keys(old).Intersect(keys).Any() && old.title != m.title) { conflicts++; continue; }
                Exec("insert or ignore into posts values($p0,$p1)", row.post, id);
                string before = JsonSerializer.Serialize(old);
                if (old.title == "") old.title = m.title;
                if (old.cast.Length == 0) old.cast = m.cast;
                if (old.actors.Length == 0) old.actors = m.actors;
                if (old.tags.Length == 0) old.tags = m.tags;
                if (old.studio == "") old.studio = m.studio;
                if (old.director == "") old.director = m.director;
                if (old.label == "") old.label = m.label;
                if (old.series == "") old.series = m.series;
                if (old.cover == "") old.cover = m.cover;
                if (old.duration == "") old.duration = m.duration;
                if (old.date == "") old.date = m.date;
                if (old.codes.All(string.IsNullOrEmpty)) old.codes = m.codes;
                if (before != JsonSerializer.Serialize(old)) { Index(old, false, month); filled++; }
                continue;
            }
            var supplements = keys.Select(Extra).Where(x => x > 0).Distinct().ToList();
            if (supplements.Count > 1) { conflicts++; continue; }
            id = supplements.FirstOrDefault();
            if (id > 0)
            {
                var previous = MetaById(id)!;
                if (previous.title == m.title || Get("select v from customTitle where id=$p0", id) != "") m.zh = previous.zh;
                Exec("delete from supplement where id=$p0", id);
            }
            else id = next++;
            m.mid = id; Index(m, false, month); Exec("insert into posts values($p0,$p1)", row.post, id); added++;
        }
        ct.ThrowIfCancellationRequested();
        checkpoint?.Invoke();
        return $"{month} · 新增 {added}，补全 {filled}，跳过冲突 {conflicts}";
    });
}
