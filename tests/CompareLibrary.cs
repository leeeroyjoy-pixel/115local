using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace Local115;

// Linked into two scratch builds by compare.ps1. Never runs against a live library.
static class CompareLibrary
{
    static string Digest<T>(T value) => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));
    static string Movies(Library lib) => Digest(lib.all.Values.Select(m => new { m, m.covers }));
    public static int Main()
    {
        if (!File.Exists(Path.Combine(Paths.Root,"comparison.marker"))) return 2;
        SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_winsqlite3());
        var lib = new Library();
        lib.Load();
        var coverKey = lib.all.Values.First(m => m.meta == null).key;
        var custom = Pictures.Custom(coverKey);
        File.WriteAllBytes(custom, [1]);
        lib.Load();
        if (!lib.all[coverKey].custom) throw new InvalidDataException("custom cover");
        File.Delete(custom);
        lib.Load();
        if (lib.all[coverKey].custom) throw new InvalidDataException("reset cover");
        var before = Movies(lib);
        var wiki = new Wiki();
        var query = new WikiQuery("", "", "", "", "recent");
        var pages = Digest(new[] { wiki.Read(lib.all, query, 1), wiki.Read(lib.all, query, 2),
            wiki.Read(lib.all, query with { ownership = "no", source = "links" }, 3) });
        var selection = wiki.Capture(query with { ownership = "no", source = "links" }, lib.all);
        var batch = WikiBatch.Select(Wiki.ReadWorks(selection, default), [], [], default);
        var order = Digest(batch.Rows.Select(r => new { r.id, r.workId, r.part, r.ltx, r.size }));

        var item = lib.all.Values.First(m => m.meta?.mid > 0 && m.code.Length > 0 && m.candidates == 1);
        var other = lib.all.Values.First(m => m.meta?.mid > 0 && m.code.Length > 0 && m.candidates == 1 && m.meta.mid != item.meta!.mid);
        var sw = Stopwatch.StartNew();
        lib.Assign(item.key, other.code + "|" + other.meta!.mid);
        sw.Stop();
        if (lib.all[item.key].meta?.mid != other.meta.mid) throw new InvalidDataException("manual match");
        var manual = Movies(lib);
        var nfo = Paths.Data("test.nfo");
        File.WriteAllText(nfo, "<movie><title>Test</title><genre>A</genre><actor><name>Test</name></actor></movie>");
        lib.ImportNfo(item.key,nfo);
        if (lib.all[item.key].manual != "NFO") throw new InvalidDataException("NFO");
        var imported = Movies(lib);
        lib.Assign(item.key,"");
        if (Movies(lib) != before) throw new InvalidDataException("restore");
        lib.Load();
        if (Movies(lib) != before) throw new InvalidDataException("reload");
        File.WriteAllText(Paths.Data("comparison.json"),JsonSerializer.Serialize(new {
            before, pages, order, manual, imported, elapsed = sw.Elapsed.TotalMilliseconds
        }));
        return 0;
    }
}
