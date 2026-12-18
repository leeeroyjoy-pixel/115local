using System.IO;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using HtmlAgilityPack;
namespace Local115;
partial class LiveStore
{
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
            File.WriteAllText(report, "PASS: post parsing, supplement promotion, repeat merge, title retention, rollback, resource removal"); return 0;
        }
        catch (Exception e) { File.WriteAllText(report, e.Message + " " + e.StackTrace); return 1; }
    }
}
