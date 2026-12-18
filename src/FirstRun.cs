using Microsoft.Data.Sqlite;
using System.IO;

namespace Local115;

// Create an independent library without copying an existing user's data or session.
static class FirstRun
{
    static void Create(string path, string schema)
    {
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = schema;
        cmd.ExecuteNonQuery();
    }

    public static int Initialize()
    {
        var data = Path.Combine(Paths.Root, "data");
        var final = Path.Combine(data, "wiki14");
        var temp = Path.Combine(data, "init-" + Guid.NewGuid().ToString("N"));
        try
        {
            if (Directory.Exists(final) || Directory.EnumerateFiles(data).Any())
            {
                Paths.Log("Initialization skipped because data already exists.");
                return 2;
            }
            Directory.CreateDirectory(temp);
            Create(Path.Combine(temp, "catalog.db"), """
                create table works(id integer primary key, doc text not null);
                create table codes(k text, id integer, unique(k,id));
                create index ci on codes(id);
                create table avatars(name text primary key, data blob);
                create table aliases(name text primary key, items text);
                """);
            Create(Path.Combine(temp, "wiki.db"), """
                create table listing(id integer primary key,code text,published text,available integer,extra integer);
                create table search(id integer primary key,words text);
                create table supplement(id integer primary key,k text unique,doc text);
                create table resources(rid integer primary key,id integer,source text,link text,bytes integer);
                create table posts(post text primary key,id integer);
                create table pending(id integer primary key,attempts integer default 0);
                create table facets(kind text,value text,id integer);
                create table syncState(k text primary key,v text);
                create table customTitle(id integer primary key,v text);
                create table retired(identity text primary key);
                create table aliasesMap(id integer primary key,target integer);
                create index recent on listing(published desc,id desc,available,extra);
                create index by_code on listing(code,id,available,extra);
                create index by_work on resources(id,bytes desc,rid);
                create index findFacet on facets(kind,value,id);
                create index workFacet on facets(id);
                create index refcode on supplement(k);
                pragma user_version=2;
                """);
            File.WriteAllText(Path.Combine(temp, "seed.json"), "[]");
            File.WriteAllText(Path.Combine(temp, "makers.json"), "{}");
            Directory.Move(temp, final);
            foreach (string name in new[] { "seed.json", "makers.json" })
                File.Move(Path.Combine(final, name), Paths.Data(name));
            var lib = new Library();
            lib.Load();
            var page = new Wiki().Read(lib.all, new WikiQuery("", "", "", "", "recent"), 1);
            if (page.total != 0 || lib.videos.Count != 0) throw new InvalidDataException();
            Paths.Log("New library ready.");
            return 0;
        }
        catch (Exception ex)
        {
            Paths.Log("Initialization failed: " + ex.GetType().Name);
            return 1;
        }
    }
}
