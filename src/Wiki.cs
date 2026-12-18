using Microsoft.Data.Sqlite;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Text;
using System.IO;

namespace Local115;

record WikiQuery(string text, string ownership, string source, string year, string sort, string genres = "[]", bool requireAll = false, string preferences = "{}");
record Association(string kind, string name);
class Selection
{
    public List<Association> facets { get; set; } = [];
    public List<int>? include { get; set; }
    public List<int> exclude { get; set; } = [];
    public List<string> blocked { get; set; } = [];
    public bool byHistory { get; set; }
    public bool onlyBlocked { get; set; }
    public string month { get; set; } = "";
    public Dictionary<string, string[]> aliases { get; set; } = [];
}
record WikiLink(int rid, string source, string type, long size, string name, string digest);
record WikiCard(Meta meta, string code, string owned, bool ambiguous, bool extra, List<WikiLink> links);
record WikiPage(int total, int count, int number, int pages, int owned, int available, List<WikiCard> rows, int hits, int have, int miss, int unsure);

partial class Wiki
{
    const int PageSize = 60;
    readonly object gate = new();
    WikiQuery? last;
    Dictionary<string, Movie>? snapshot;
    List<int> matches = [];
    readonly Dictionary<int, string> owned = [];
    readonly HashSet<int> ambiguous = [];
    int total, available, hits, have, miss, unsure;
    GenreIndex? genres;
    public GenreCount[] GenreChoices => genres?.choices ?? [];

    static SqliteConnection Open()
    {
        var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Paths.Data("wiki.db"), Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        db.Open();
        return db;
    }
    static SqliteCommand Cmd(SqliteConnection db, string sql, params object[] args)
    {
        var cmd = db.CreateCommand();
        cmd.CommandText = sql;
        for (int i = 0; i < args.Length; i++) cmd.Parameters.AddWithValue("$p" + i, args[i]);
        return cmd;
    }
    void Match(SqliteConnection db, Dictionary<string, Movie> library)
    {
        using var stats = Cmd(db, "select count(*),coalesce(sum(available),0) from listing");
        using (var rd = stats.ExecuteReader()) { rd.Read(); total = rd.GetInt32(0); available = rd.GetInt32(1); }
        owned.Clear(); ambiguous.Clear();
        using var find = Cmd(db, "select id from ref.codes where k=$p0 union select id from supplement where k=$p0", "");
        foreach (var m in library.Values)
        {
            if (m.meta is { mid: > 0 } meta) { owned.TryAdd(meta.mid, m.key); continue; }
            var code = m.manual is null or "NFO" ? m.code : m.manual.Split('|')[0];
            if (code.Length == 0) continue;
            find.Parameters[0].Value = Codes.Key(code);
            using var rd = find.ExecuteReader();
            if (!rd.Read()) continue;
            int id = rd.GetInt32(0);
            if (!rd.Read()) owned.TryAdd(id, m.key);
            else
            {
                ambiguous.Add(id);
                do { ambiguous.Add(rd.GetInt32(0)); } while (rd.Read());
            }
        }
        ambiguous.ExceptWith(owned.Keys);
        snapshot = library; last = null;
    }
    public void Invalidate() { lock (gate) { last = null; snapshot = null; genres = null; } }
    public static object Lookup(string kind, string search)
    {
        using var db = Open();
        using (var attach = Cmd(db, "attach database $p0 as ref", Paths.Data("catalog.db"))) attach.ExecuteNonQuery();
        using var cmd = Cmd(db, @"select value,count(distinct id) n from facets where kind=$p0 and ($p1='' or instr(lower(value),lower($p1))>0
          or value in (select name from ref.aliases where instr(lower(items),lower($p1))>0)) group by value order by n desc,value limit 150", kind, search.Trim());
        List<object> list = []; using var r = cmd.ExecuteReader(); while (r.Read()) list.Add(new { name = r.GetString(0), count = r.GetInt32(1) }); return list;
    }
    void Filter(SqliteConnection db, WikiQuery q)
    {
        var allowed = genres!.Select(q.genres, q.requireAll);
        var args = new List<object>(); var where = new List<string>();
        if (q.source == "links") where.Add("available=1");
        if (q.source == "main") where.Add("extra=0");
        if (q.source == "extra") where.Add("extra=1");
        if (Regex.IsMatch(q.year, @"^\d{4}$")) { where.Add("substr(published,1,4)=$p0"); args.Add(q.year); }
        var pref = JsonSerializer.Deserialize<Selection>(q.preferences)!;
        if (Regex.IsMatch(pref.month, @"^(?:0[1-9]|1[012])$")) { where.Add($"substr(published,6,2)=$p{args.Count}"); args.Add(pref.month); }
        var include = pref.include?.ToHashSet(); var excluded = pref.exclude.ToHashSet();
        foreach (var f in pref.facets.Take(24))
        {
            var names = new List<string> { f.name };
            if (f.kind is "cast" or "actors" or "director")
            {
                using (var find = Cmd(db, "select items from ref.aliases where name=$p0", f.name)) if (find.ExecuteScalar() is string json) names.AddRange(JsonSerializer.Deserialize<string[]>(json) ?? []);
                foreach (var a in pref.aliases.Values.Where(x => x.Contains(f.name))) names.AddRange(a);
            }
            string kind = "$p" + args.Count; args.Add(f.kind);
            List<string> pars = [];
            foreach (string n in names.Distinct().Take(12)) { pars.Add("$p" + args.Count); args.Add(n); }
            where.Add($"id in (select id from facets where kind={kind} and value in ({string.Join(',', pars)}))");
        }
        if (pref.onlyBlocked && pref.blocked.Count == 0) where.Add("0");
        if (pref.blocked.Count > 0)
        {
            var filters = new List<string>();
            foreach (string t in pref.blocked.Take(50))
            {
                string b = Regex.Replace(t.Normalize(NormalizationForm.FormKC).ToLowerInvariant(), @"[\s._-]", "");
                if (b == "") continue;
                filters.Add("instr(words,$p" + args.Count + ")>0"); args.Add(b);
            }
            if (filters.Count > 0) where.Add((pref.onlyBlocked ? "id in " : "id not in ") + "(select id from search where " + string.Join(" or ", filters) + ")"); else if (pref.onlyBlocked) where.Add("0");
        }
        string query = q.text.Normalize(NormalizationForm.FormKC).Trim().ToLowerInvariant();
        if (Regex.IsMatch(query, @"^(?:h_?\d+|\d*)[a-z]+[-_ .]?\d{3,7}v?$"))
        {
            string par = "$p" + args.Count;
            where.Add($"id in (select id from ref.codes where k={par} union select id from supplement where k={par})");
            args.Add(Codes.Key(query));
        }
        else if (query.Length > 0)
        {
            List<string> terms = [];
            foreach (var word in Regex.Split(query, @"\s+").Distinct().Take(12))
            {
                terms.Add("instr(words,$p" + args.Count + ")>0");
                args.Add(Regex.Replace(word, @"[._-]", ""));
            }
            where.Add("id in (select id from search where " + string.Join(" and ", terms) + ")");
        }
        string order = q.sort == "code" ? "code,id" : q.sort == "old" ? "published,id" : "published desc,id desc";
        using var cmd = Cmd(db, "select id from listing" + (where.Count == 0 ? "" : " where " + string.Join(" and ", where)) + " order by " + order, args.ToArray());
        using var rd = cmd.ExecuteReader();
        List<int> result = []; hits = have = miss = unsure = 0;
        while (rd.Read())
        {
            int i = rd.GetInt32(0);
            if (excluded.Contains(i) || include != null && !include.Contains(i)) continue;
            if (allowed != null && !allowed.Contains(i)) continue;
            hits++;
            if (owned.ContainsKey(i)) have++; else if (ambiguous.Contains(i)) unsure++; else miss++;
            if (q.ownership == "maybe" && !ambiguous.Contains(i)) continue;
            if (q.ownership == "yes" && !owned.ContainsKey(i) || q.ownership == "no" && (owned.ContainsKey(i) || ambiguous.Contains(i))) continue;
            result.Add(i);
        }
        if (pref.byHistory && pref.include != null) { var set = result.ToHashSet(); result = pref.include.Where(set.Contains).Distinct().ToList(); }
        matches = result; last = q;
    }
    static Incoming? Parse(string url)
    {
        var parsed = CloudPlan.Parse(url);
        return parsed?.type is "ED2K" or "磁力" ? parsed : null;
    }
    static string IdList(int[] ids) => string.Join(",", ids.Select(id => id.ToString(System.Globalization.CultureInfo.InvariantCulture)));
    public WikiPage Read(Dictionary<string, Movie> library, WikiQuery query, int page)
    {
        lock (gate)
        {
            using var db = Open();
            using (var attach = Cmd(db, "attach database $p0 as ref", Paths.Data("catalog.db"))) attach.ExecuteNonQuery();
            genres ??= new GenreIndex(db);
            if (!ReferenceEquals(snapshot, library)) Match(db, library);
            if (last != query) Filter(db, query);
            int pages = Math.Max(1, (matches.Count + PageSize - 1) / PageSize);
            page = Math.Clamp(page, 1, pages);
            int[] ids = matches.Skip((page - 1) * PageSize).Take(PageSize).ToArray();
            List<WikiCard> rows = new(ids.Length);
            if (ids.Length > 0)
            {
                // Only internal integer IDs enter these two fixed-size page queries.
                var keys = IdList(ids);
                Dictionary<int,List<WikiLink>> links = [];
                using (var cmd = Cmd(db, $"select id,rid,source,link from resources where id in ({keys}) order by id,bytes desc,rid"))
                using (var r = cmd.ExecuteReader())
                {
                    while (r.Read())
                    {
                        var x = Parse(r.GetString(3)); if (x == null) continue;
                        int id = r.GetInt32(0);
                        if (!links.TryGetValue(id, out var group)) links[id] = group = [];
                        group.Add(new(r.GetInt32(1), r.GetString(2), x.type, x.size, x.type == "磁力" && x.title.StartsWith("磁力链接") ? "" : x.title, CloudPlan.Digest(x.identity)));
                    }
                }
                Dictionary<int,WikiCard> cards = [];
                using var doc = Cmd(db, $"""
                    select l.id,l.code,l.extra,coalesce(w.doc,s.doc) from listing l
                    left join ref.works w on w.id=l.id left join supplement s on s.id=l.id
                    where l.id in ({keys})
                    """);
                using var rd = doc.ExecuteReader();
                while (rd.Read())
                {
                    int id = rd.GetInt32(0);
                    var m = JsonSerializer.Deserialize<Meta>(rd.GetString(3))!;
                    if (m.mid != id) throw new InvalidDataException();
                    cards[id] = new(m, rd.GetString(1), owned.GetValueOrDefault(id, ""), ambiguous.Contains(id), rd.GetBoolean(2), links.GetValueOrDefault(id) ?? []);
                }
                foreach (int id in ids) rows.Add(cards[id]);
            }
            return new(total, matches.Count, page, pages, owned.Count, available, rows, hits, have, miss, unsure);
        }
    }
    public static Incoming Resolve(int work, int rid)
    {
        using var db = Open();
        using var cmd = Cmd(db, "select link from resources where id=$p0 and rid=$p1", work, rid);
        return Parse(cmd.ExecuteScalar() as string ?? "") ?? throw new Exception("资源已变更，请刷新 Wiki");
    }
    public static Destination Folder(IEnumerable<Destination> roots)
    {
        var dirs = roots.Where(x => x.path == "/云下载" && x.id != "0").ToList();
        return dirs.Count == 1 ? dirs[0] : throw new Exception("未找到唯一的 /云下载 文件夹，未提交任务");
    }
    public static async Task<CloudReply> Submit(Incoming input, Destination dir, IEnumerable<CloudItem> remote,
        Func<string, string, Task<CloudReply>> send)
    {
        if (dir.path != "/云下载" || dir.id == "0") throw new Exception("下载目录不正确");
        if (remote.Any(t => t.status != "failed" && (CloudPlan.Parse(t.url)?.identity == input.identity ||
           input.identity.Equals("bt:" + t.hash, StringComparison.OrdinalIgnoreCase))))
            return new(false, "", "115 中已有此任务，请在云下载中查看");
        return await send(input.url, dir.id);
    }

    public static async Task Test(Library library)
    {
        var wiki = new Wiki();
        var q = new WikiQuery("", "", "", "", "");
        var first = wiki.Read(library.all, q, 1);
        // Check the linked library entries, since several movie keys can share one Wiki ID.
        if (wiki.owned.Values.Any(key => library.all[key].meta == null))
            throw new Exception("Wiki owned a work without matching movie wall metadata");
        var top = wiki.GenreChoices.Take(2).ToArray();
        string selected = JsonSerializer.Serialize(top.Select(t => t.name));
        var any = wiki.Read(library.all, q with { genres = selected }, 1);
        var both = wiki.Read(library.all, q with { genres = selected, requireAll = true }, 1);
        var combo = wiki.Read(library.all, q with { genres = selected, requireAll = true, source = "links", ownership = "no" }, 1);
        int Hits(WikiCard r) => top.Count(t => r.meta.tags.Any(x => x.Trim() == t.name));
        if (any.count + both.count != top.Sum(t => t.count) || both.count <= 0 || both.count >= any.count ||
            both.rows.Any(x => Hits(x) != 2) || any.rows.Any(x => Hits(x) < 1) || combo.count < 1 ||
            combo.rows.Any(x => Hits(x) != 2 || x.owned != "" || x.links.Count == 0) ||
            wiki.Read(library.all, q with { genres = "[\"' unknown\"]" }, 1).count != 0) throw new Exception("genre match");
        var main = wiki.Read(library.all, q with { source = "main" }, 1);
        var extra = wiki.Read(library.all, q with { source = "extra" }, 1);
        var last = wiki.Read(library.all, q, int.MaxValue);
        var owned = wiki.Read(library.all, q with { ownership = "yes" }, 1);
        var missing = wiki.Read(library.all, q with { ownership = "no", source = "links" }, 1);
        var ordered = q with { source = "links", ownership = "no", sort = "old" };
        var second = wiki.Read(library.all, ordered, 2);
        var selection = wiki.Capture(ordered, library.all);
        var code = wiki.Read(library.all, q with { text = "mird00270" }, 1);
        var batch = WikiBatch.Select(ReadWorks(selection, default), [], [], default);
        var positions = selection.ids.Select((id, index) => (id, index)).ToDictionary(x => x.id, x => x.index);
        var order = batch.Rows.Select(x => positions[x.workId]).ToList();
        if (selection.ids[PageSize] != second.rows[0].meta.mid || batch.Rows.Count != 100 ||
            order.First() >= PageSize || order.Last() < PageSize || !order.SequenceEqual(order.Order()))
            throw new Exception("cross-page batch or changed filter");
        await WikiBatchTest.Run();
        if (first.total != main.count + extra.count || first.rows.Count != PageSize || last.number != first.pages || last.rows.Count == 0 ||
            first.owned != owned.count || owned.rows.Any(r => r.owned == "") || missing.rows.Any(r => r.owned != "" || r.links.Count == 0) ||
            !code.rows.Any(r => r.owned == "MIRD-270")) throw new Exception("paging/filtering");
        using (var db = Open())
        {
            using var cmd = Cmd(db, "select link from resources");
            using var r = cmd.ExecuteReader();
            while (r.Read()) if (Parse(r.GetString(0)) == null) throw new Exception("unsupported link");
        }
        var item = missing.rows.First();
        var input = Resolve(item.meta.mid, item.links[0].rid);
        var f = first.rows.First(z => z.meta.cast.Length > 0);
        var opt = new Selection { facets = [new("cast", f.meta.cast[0])], include = [f.meta.mid] };
        var limited = wiki.Read(library.all, q with { preferences = JsonSerializer.Serialize(opt) }, 1);
        if (limited.count != 1 || limited.rows[0].meta.mid != f.meta.mid) throw new Exception("personal filters");
        if (JsonSerializer.Serialize(item).Contains(input.url)) throw new Exception("raw url");
        try { Resolve(-1, item.links[0].rid); throw new InvalidOperationException(); } catch (Exception ex) when (ex.Message.Contains("资源")) { }
        var dest = Folder([new("8", "/a/云下载"), new("42", "/云下载")]);
        int sent = 0;
        Task<CloudReply> Fake(string url, string id)
        {
            if (id != "42" || url != input.url) throw new Exception("routing");
            sent++; return Task.FromResult(new CloudReply(true, "ok", ""));
        }
        var ok = await Submit(input, dest, [], Fake);
        var dup = await Submit(input, dest, [new CloudItem("", "", "active", "", 0, "", "", "42", false, true) { url = input.url }], Fake);
        if (!ok.ok || dup.ok || sent != 1) throw new Exception("duplicate");
        File.WriteAllText(Paths.Data("wiki-test.txt"), $"PASS tags={wiki.GenreChoices.Length} any={any.count} all={both.count} main={main.count} extra={extra.count} total={first.total} owned={owned.count} available={first.available} missingWithLinks={missing.count} pages={last.pages} mock={sent} batch={batch.Rows.Count}");
    }
}
