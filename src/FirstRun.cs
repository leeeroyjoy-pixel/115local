using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using System.IO;
namespace Local115;

static class FirstRun
{
    static string Resource(string name)
    {
        using var input = typeof(FirstRun).Assembly.GetManifestResourceStream("Local115." + name)
            ?? throw new FileNotFoundException(name);
        using var reader = new StreamReader(input);
        return reader.ReadToEnd();
    }

    static void Create(string path, string schema)
    {
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = schema;
        cmd.ExecuteNonQuery();
    }

    static void Unpack(string source, string temp, string wiki)
    {
        var hashes = JsonSerializer.Deserialize<Dictionary<string, string>>(Resource("base.json"))!;
        foreach (string kind in new[] { "catalog", "wiki" })
        {
            string name = kind + ".pack";
            using var file = File.OpenRead(Path.Combine(source, name));
            if (!Convert.ToHexString(SHA256.HashData(file)).Equals(hashes[name], StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Invalid bundled data: " + name);
            file.Position = 0;
            using var archive = new ZipArchive(file, ZipArchiveMode.Read);
            string dbFile = kind + ".db";
            string path = Path.Combine(wiki, dbFile);
            archive.GetEntry(dbFile)!.ExtractToFile(path);
            if (kind == "catalog") archive.GetEntry("makers.json")!.ExtractToFile(Path.Combine(temp, "makers.json"));
            var indexes = Resource(kind + ".sql").Split(';', StringSplitOptions.TrimEntries)
                .Where(sql => sql.StartsWith("create index ", StringComparison.OrdinalIgnoreCase));
            Create(path, "begin;" + string.Join(";", indexes) + ";commit;");
        }
        using var check = new LiveStore(wiki);
        check.VerifyBundle();
    }

    public static int Initialize(string? source = null)
    {
        string data = Path.Combine(Paths.Root, "data");
        string temp = Path.Combine(Paths.Root, "init-" + Guid.NewGuid().ToString("N"));
        try
        {
            bool existing = Directory.Exists(data) && Directory.EnumerateFileSystemEntries(data).Any();
            if (existing && source == null)
            {
                Paths.Log("Initialization skipped because data already exists.");
                return 2;
            }
            string wiki = Directory.CreateDirectory(Path.Combine(temp, "wiki14")).FullName;
            Directory.CreateDirectory(Path.Combine(temp, "covers"));
            if (source == null)
            {
                foreach (var kind in new[] { "catalog", "wiki" })
                    Create(Path.Combine(wiki, kind + ".db"), Resource(kind + ".sql"));
                File.WriteAllText(Path.Combine(temp, "makers.json"), "{}");
            }
            else if (existing)
            {
                foreach (string name in new[] { "library.db", "catalog.db", "wiki.db", "makers.json" })
                    if (!File.Exists(Paths.Data(name))) throw new InvalidDataException("Incomplete data directory");
                using var store = new LiveStore();
                if (store.HasBundle) { Paths.Log("Existing bundle preserved."); return 0; }
                Unpack(source, temp, wiki);
                store.MergeBundle(wiki);
                Paths.Log("Merged bundled catalogue without replacing personal library.");
                return 0;
            }
            else Unpack(source, temp, wiki);
            File.WriteAllText(Path.Combine(temp, "seed.json"), "[]");
            Create(Path.Combine(temp, "library.db"), Library.Schema + "insert into prefs values('snapshot','[]')");
            // Only publish a complete tree. Never merge into an existing private library.
            if (Directory.Exists(data)) Directory.Delete(data, recursive: false);
            Directory.Move(temp, data);
            Paths.Log(source == null ? "New library ready. Archive sync pending." : "Installed bundled catalogue: 121118");
            return 0;
        }
        catch (Exception ex)
        {
            Paths.Log("Initialization failed: " + ex.GetType().Name + " " + ex.Message);
            return 1;
        }
        finally
        {
            if (Directory.Exists(temp))
            {
                try { Directory.Delete(temp, true); }
                catch (Exception ex) { Paths.Log("Staging cleanup: " + ex.GetType().Name); }
            }
        }
    }
}
