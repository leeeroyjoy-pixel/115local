using System.IO;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using HtmlAgilityPack;
namespace Local115;
partial class LiveStore
{
    static async Task ArchiveTest(string folder)
    {
        const string index = """
            <option value='https://avdanyuwiki.com/2020/02/'>Feb</option>
            <option value="/2020/03/">Mar</option><option value='/2020/03/'>Mar</option>
            <option value='https://example.org/2021/01/'>Unrelated</option>
            """;
        static string Page(int n) => $"<article id='post-{n}'><h2>Test</h2><p>品番：TEST-{n}<br>出演：Test</p></article>";
        List<string> calls = [];
        Task<string> Fixture(string url, CancellationToken ct)
        {
            calls.Add(url);
            return Task.FromResult(url switch
            {
                ArchiveRoot => index,
                ArchiveRoot + "2020/03/" => Page(301) + "<a href='https://avdanyuwiki.com/2020/03/page/2/'>2</a>",
                ArchiveRoot + "2020/03/page/2/" => Page(302),
                ArchiveRoot + "2020/02/" => Page(303),
                _ => throw new Exception("Unexpected origin")
            });
        }
        using (var db = new LiveStore(folder))
        {
            db.Put("archiveMode","pending");
            await db.ArchiveBatch(_ => {}, default, 1, Fixture);
            if (db.Checkpoint()?.Page != 2 || db.Find("test301") <= 0 || calls.Count != 2) throw new Exception("First page");
            db.PauseArchive();
        }
        using var resumed = new LiveStore(folder);
        if (resumed.Pending) throw new Exception("Persistent pause");
        resumed.Put("archiveMode", "pending");
        using var cancel = new CancellationTokenSource();
        try
        {
            await resumed.ArchiveBatch(_ => {}, cancel.Token, 1, (_,_) => { cancel.Cancel(); return Task.FromResult(Page(302)); });
            throw new Exception("Cancellation ignored");
        }
        catch (OperationCanceledException) { }
        try
        {
            await resumed.ArchiveBatch(_ => {}, default, 1, (_,_) => Task.FromResult(Page(301)));
            throw new Exception("Duplicate page accepted");
        }
        catch (Exception e) when (e.Message.Contains("归档内容重复")) { }
        if (resumed.Checkpoint()?.Page != 2 || resumed.Find("test302") != 0) throw new Exception("Checkpoint advanced");
        await resumed.ArchiveBatch(_ => {}, default, 8, Fixture);
        await resumed.ArchiveBatch(_ => {}, default, 8, Fixture);
        if (calls.Count != 4 || !calls[2].EndsWith("/page/2/") || resumed.State("archiveMode") != "done" ||
            resumed.Find("test302") <= 0 || resumed.Find("test303") <= 0 || resumed.Checkpoint()?.Index != 2)
            throw new Exception("Archive resume or completion");
    }

    public static int OfflineTest()
    {
        var folder = Path.Combine(Paths.Root, "build", "isolated-verify");
        Directory.CreateDirectory(folder);
        string report = Paths.Data("offline-feed.txt");
        try
        {
            foreach (string file in new[] { "wiki.db", "catalog.db" })
            {
                string path = Path.Combine(folder, file);
                using var mock = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
                mock.Open();
                using var copy = mock.CreateCommand(); copy.CommandText = "attach database $p as src"; copy.Parameters.AddWithValue("$p", Paths.Data(file)); copy.ExecuteNonQuery();
                var sql = new List<string>();
                using var defs = mock.CreateCommand(); defs.CommandText = "select sql from src.sqlite_master where type='table' and name not like 'sqlite_%'";
                using (var rows = defs.ExecuteReader()) while (rows.Read()) sql.Add(rows.GetString(0));
                using var init = mock.CreateCommand(); init.CommandText = "begin;" + string.Join(";", sql.Select(s => s.Replace("CREATE TABLE ", "CREATE TABLE IF NOT EXISTS ", StringComparison.OrdinalIgnoreCase))) + ";commit;";
                init.ExecuteNonQuery();
            }
            using var d = new LiveStore(folder);
            foreach (var name in new[] { "ref.works", "ref.codes", "posts", "listing", "resources", "supplement", "facets", "pending", "search", "syncState", "customTitle", "retired" }) d.Exec("delete from " + name);
            string link = "ed2k://|file|DEMO-101.mp4|4000123123|11111111111111111111111111111111|/";
            string pool = JsonSerializer.Serialize(new { items = new[] { new { code = "DEMO-101", links = new[] { link } } }, sync_cursor = 34 });
            d.Pool(pool, default);
            int id = d.Extra("demo101");
            if (id == 0) throw new Exception("supplement");
            var html = new HtmlDocument(); html.LoadHtml("<article id='post-1'><h2>Example</h2><p>品番：DEMO-101<br>出演：Alice<br>ジャンル：A、B<br>メーカー：Studio</p></article>");
            var post = ParseArticle(html.DocumentNode.SelectSingleNode("//article"), "2026-12")!;
            d.Merge([post], "2026-12", default); d.Edit(id, "手工编辑");
            d.Pool(pool, default); d.Merge([post], "2026-12", default);
            if (d.Find("demo101") != id || d.Num("select count(*) from listing") != 1 || d.Num("select count(*) from resources") != 1 ||
              d.MetaById(id)?.zh != "手工编辑" || d.Num("select count(*) from facets") != 2 || d.Num("select count(*) from pending") != 0) throw new Exception("repeat merge");
            try { d.Atomic<int>(() => { d.Exec("update listing set available=0"); throw new OperationCanceledException(); }); } catch (OperationCanceledException) { }
            if (d.Num("select available from listing") != 1) throw new Exception("rollback");
            var del = JsonSerializer.Serialize(new { items = Array.Empty<string>(), deleted = new[] { new { link } } });
            d.Pool(del, default); d.Pool(pool, default);
            if (d.Num("select available from listing") != 0 || d.Num("select count(*) from resources") != 0) throw new Exception("retired link");
            ArchiveTest(folder).GetAwaiter().GetResult();
            File.WriteAllText(report, "PASS: archive discovery, resume, pause, cancellation, duplicate pages, completion, post parsing, supplement promotion, repeat merge, title retention, rollback, resource removal"); return 0;
        }
        catch (Exception e) { File.WriteAllText(report, e.Message + " " + e.StackTrace); return 1; }
    }
}
