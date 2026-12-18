using System.Text;
using System.Text.RegularExpressions;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using System.IO;
namespace Local115;
static class Paths
{
    public static readonly string Root = Directory.GetParent(AppContext.BaseDirectory.TrimEnd('\\'))!.FullName;
    public static string Data(string path) => Path.Combine(Root, "data", path is "catalog.db" or "wiki.db" ? "wiki14" : "", path);
    public static string Cache(string path) => Path.Combine(Root, "cache", path);
    public static string Read(string path) => File.ReadAllText(Data(path));
    public static T Json<T>(string path) => JsonSerializer.Deserialize<T>(Read(path))!;
    public static void Log(string info) { try { lock (typeof(Paths)) File.AppendAllText(Path.Combine(Root, "logs", "client.log"), DateTime.Now.ToString("s") + " " + info + "\n"); } catch { } }
}
class Video
{
    public string id { get; set; } = ""; public string name { get; set; } = ""; public string parent_id { get; set; } = ""; public string sha1 { get; set; } = ""; public string path { get; set; } = "";
    public long bytes { get; set; }
    public long added { get; set; }
    public string code = "", tail = "";
    public string part { get; set; } = "";
    public int ltx => name.Contains("ltx", StringComparison.OrdinalIgnoreCase) ? 2 : Regex.IsMatch(path, @"(?i)(^|/)ltx破解(/|$)") ? 1 : 0;
    public string[] marks => Regex.Matches(name.ToUpperInvariant(), @"(?<![A-Z])(?:[48]K|60FPS|120FPS|1080P|VR|UC|RESTORED|HDR|无码破解)").Select(m => m.Value).Concat(ltx > 0 ? ["LTX"] : Array.Empty<string>()).Distinct().ToArray();
}
class Meta
{
    public int mid { get; set; }
    public string title { get; set; } = ""; public string zh { get; set; } = ""; public string cover { get; set; } = ""; public string duration { get; set; } = ""; public string date { get; set; } = ""; public string studio { get; set; } = ""; public string director { get; set; } = ""; public string series { get; set; } = ""; public string label { get; set; } = "";
    public string[] cast { get; set; } = []; public string[] actors { get; set; } = []; public string[] tags { get; set; } = []; public string[] codes { get; set; } = [];
}
class Movie
{
    public string key { get; set; } = ""; public string code { get; set; } = "";
    public List<Video> files { get; set; } = [];
    public Meta? meta { get; set; }
    public int candidates { get; set; }
    public bool custom { get; set; }
    public string[] aliases { get; set; } = [];
    public string? manual { get; set; }
    public string[] covers = [];
    public List<Video> Lineup(string start)
    {
        var entry = files.First(x => x.id == start);
        if (entry.part == "" || entry.part.StartsWith("SP")) return [entry];
        var seq = files.Where(x => x.part.Length > 0 && !x.part.StartsWith("SP") && char.IsDigit(x.part[0]) == char.IsDigit(entry.part[0])).GroupBy(x => x.part).Select(g => g.First()).SkipWhile(x => x.part != entry.part).ToList();
        seq[0] = entry; return seq;
    }
}
static class Codes
{
    static readonly Regex Pattern = new(@"(?<![A-Z0-9])(\d{0,3}[A-Z]{2,12}|T[23]8|C)[_. -]?([0-9]{3,7})(?!\d)", RegexOptions.Compiled);
    static readonly HashSet<string> skip = new("XXX ALLICELEO EMILIABUNNY JESS HLS SUMMERS ONLYFANS SEX ID VIP BYE FILES MOODYZ CYBERPUNK EROTIX SPECIAL OF MAKOSHAKE HONEYBIRD NOVEMBER AUGUST JANUARY VIDEO XCHIMERA WHIP GIFT AZUL FEVER SASS MOBILE MISSION BUSTYCLARY DILDO DRVR OCULUS FC IMG MOV VID DSC DJI CLIP CAMERA MP HD KTR UUE UUC UU UUR PART EP CODEC H264 FHD".Split(' '));
    public static string Key(string v)
    {
        var s = Regex.Replace(v.ToLowerInvariant(), @"[^a-z0-9]", "");
        s = Regex.Replace(Regex.Replace(s, @"^h\d+", ""), @"^\d+(?=[a-z])", "");
        return Regex.Replace(s, @"^([a-z]+)0*([0-9]+)v?$", "$1$2");
    }
    public static void Parse(Video f)
    {
        string s = Path.GetFileNameWithoutExtension(f.name.Normalize(NormalizationForm.FormKC)).ToUpperInvariant();
        s = Regex.Replace(s, @"^20\d\d-\d\d-\d\d(?=[A-Z])|^HHD800.COM@|^H_1814(?=NMSL)|^1(?=START|FSDSS|FSFST|DANDYA|HAME)", "");
        s = Regex.Replace(s, @"FHDIPSD-045(\d)OF8", "IPSD-045-CD$1");
        f.part = f.code = f.tail = "";
        var fc = Regex.Match(s, @"(?<![A-Z])FC2[-._ ]?(?:PPV[-._ ]?)?(\d{5,8})(?!\d)");
        if (fc.Success) { f.code = "FC2-PPV-" + fc.Groups[1].Value; f.tail = s[(fc.Index + fc.Length)..]; return; }
        foreach (Match m in Pattern.Matches(s))
        {
            var a = m.Groups[1].Value; var b = m.Groups[2].Value; var t = s[(m.Index + m.Length)..];
            if (skip.Contains(a) || a == "LASO" || ((b == "1080" || b == "720" || b == "2160") && t.StartsWith('P')) || char.IsDigit(a[0]) && !Regex.IsMatch(a, @"^\d{3}")) continue;
            f.code = a + "-" + int.Parse(b).ToString("D3"); f.tail = t; return;
        }
    }
    public static string Part(string tail, bool letters)
    {
        var m = Regex.Match(tail, @"^[_. -]*(?:CD|PART[. ]?|EP|#|D|DIRECTOR|HHB|4KS)(\d{1,2})(?!\d)|^[-_](\d{1,2})(?![A-Z0-9])");
        if (m.Success) return int.Parse(m.Groups[1].Value + m.Groups[2].Value).ToString();
        if (letters && (m = Regex.Match(tail, @"^[-_]?([ABCDE])(?![A-Z0-9])")).Success) return m.Groups[1].Value;
        return Regex.Match(tail, @"^[-_](SP\d*)").Groups[1].Value;
    }
    public static int Order(string p) => p == "" ? 0 : int.TryParse(p, out var i) ? i : p.StartsWith("SP") ? 500 + (int.TryParse(p[2..], out var k) ? k : 0) : 100 + p[0];
}
class Library
{
    readonly SqliteConnection db;
    readonly bool hasSupplement;
    public Dictionary<string, Movie> all = new();
    public List<Video> videos = [];
    public Dictionary<string, string> makers = Paths.Json<Dictionary<string, string>>("makers.json");
    internal const string Schema = "CREATE TABLE IF NOT EXISTS prefs(k text primary key,v text);CREATE TABLE IF NOT EXISTS updates(k text primary key,doc text);";
    public Library()
    {
        db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Paths.Data("library.db"), Pooling = false }.ToString()); db.Open();
        Exec("PRAGMA journal_mode=WAL;PRAGMA busy_timeout=5000;" + Schema + "ATTACH DATABASE $a AS ref", Paths.Data("catalog.db"));
        var wiki = Paths.Data("wiki.db");
        if (File.Exists(wiki))
        {
            try
            {
                Exec("ATTACH DATABASE $a AS wiki", wiki);
                hasSupplement = Scalar("select 1 from wiki.sqlite_master where type='table' and name=$a", "supplement") != null;
            }
            catch (SqliteException e) { Paths.Log($"Wiki supplement unavailable ({e.SqliteErrorCode})"); }
        }
        if (Scalar("select 1 from prefs where k=$a", "snapshot") == null) Set("snapshot", Paths.Read("seed.json"));
    }
    SqliteCommand Cmd(string sql, params object[] vals)
    {
        var cmd = db.CreateCommand(); cmd.CommandText = sql;
        for (int i = 0; i < vals.Length; i++) cmd.Parameters.AddWithValue("$" + (char)('a' + i), vals[i]); return cmd;
    }
    public void Exec(string sql, params object[] vals) { lock (db) { using var cmd = Cmd(sql, vals); cmd.ExecuteNonQuery(); } }
    object? Scalar(string sql, string k) { lock (db) { using var cmd = Cmd(sql, k); return cmd.ExecuteScalar(); } }
    public byte[]? Avatar(string name) => Scalar("select data from ref.avatars where name=$a", name) as byte[];
    public string? Get(string key) => Scalar("select v from prefs where k=$a", key) as string;
    public void Set(string k, string val) => Exec("insert or replace into prefs values($a,$b)", k, val);
    // Playback windows share one library on the UI thread. Keys match the movie wall.
    Dictionary<string, int>? reactions;
    public IReadOnlyDictionary<string, int> Reactions => reactions ??=
        JsonSerializer.Deserialize<Dictionary<string, int>>(Get("reactions") ?? "{}") ?? new();
    public event Action<string, int>? ReactionChanged;
    public void ToggleReaction(string key, int choice)
    {
        if (key.Length == 0 || choice is not (1 or -1)) return;
        int value = Reactions.GetValueOrDefault(key) == choice ? 0 : choice;
        var updated = new Dictionary<string, int>(Reactions);
        if (value == 0) updated.Remove(key);
        else updated[key] = value;
        Set("reactions", JsonSerializer.Serialize(updated));
        reactions = updated;
        ReactionChanged?.Invoke(key, value);
    }
    public string Status => Get("synced") ?? "本地导入";
    public void Backup()
    {
        var dir = Directory.CreateDirectory(Path.Combine(Paths.Root, "backups"));
        using var dest = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Path.Combine(dir.FullName, DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".db") }.ToString());
        dest.Open(); lock (db) db.BackupDatabase(dest);
    }
    public List<Meta> Find(string value)
    {
        var k = Codes.Key(value); List<Meta> list = [];
        if (k.Length < 2) return list;
        lock (db)
        {
            using var cmd = Cmd("select doc from ref.works where id in (select id from ref.codes where k=$a) limit 15", k);
            using (var rd = cmd.ExecuteReader()) while (rd.Read()) list.Add(JsonSerializer.Deserialize<Meta>(rd.GetString(0))!);
            // Leave ambiguous main catalogue matches for manual selection.
            if (list.Count == 0)
            {
                var doc = hasSupplement ? Scalar("select doc from wiki.supplement where k=$a", k) : null;
                doc ??= Scalar("select doc from updates where k=$a", k);
                if (doc is string more) list.Add(JsonSerializer.Deserialize<Meta>(more)!);
            }
        }
        return list;
    }
    public string[] Covers(Meta? m, string code)
    {
        if (m == null) return [];
        List<string> urls = [];
        if (m.cover.StartsWith("http")) urls.Add(m.cover.Replace("http://", "https://"));
        foreach (var c in m.codes.Append(code))
        {
            var test = Regex.Match(c.ToUpperInvariant(), @"^([A-Z0-9]+)-(\d+)$");
            if (test.Success && makers.TryGetValue(test.Groups[1].Value, out string? slug))
            {
                string pre = test.Groups[1].Value.ToLowerInvariant(), n = test.Groups[2].Value;
                urls.Add($"https://image.mgstage.com/images/{slug}/{pre}/{n}/pb_e_{pre}-{n}.jpg");
            }
        }
        foreach (var c in m.codes.Append(code))
        {
            if (!Regex.IsMatch(c, @"(?i)^[a-z0-9_]+-?\d+[a-z]?$")) continue;
            var cid = Regex.Replace(c.ToLowerInvariant(), @"^([a-z0-9]*[a-z])[-]?(\d+)$", a => a.Groups[1].Value + a.Groups[2].Value.PadLeft(5, '0'));
            if (!cid.Contains('-')) urls.Add($"https://pics.dmm.co.jp/digital/video/{cid}/{cid}pl.jpg");
        }
        return urls.Concat(urls.Where(x => x.Contains("/digital/video/")).Select(x => x.Replace("/digital/video/", "/mono/movie/adult/"))).Distinct().Take(6).ToArray();
    }
    // Keep each IN list below the parameter limit of older Windows SQLite builds.
    void ReadKeys(string query, IEnumerable<string> values, Action<string, string> add)
    {
        lock (db)
        {
            foreach (var keys in values.Chunk(400))
            {
                using var cmd = db.CreateCommand();
                var names = new string[keys.Length];
                for (int i = 0; i < keys.Length; i++)
                    cmd.Parameters.AddWithValue(names[i] = "$k" + i, keys[i]);
                cmd.CommandText = query.Replace("@keys", string.Join(',', names));
                using var rows = cmd.ExecuteReader();
                while (rows.Read()) add(rows.GetString(0), rows.GetString(1));
            }
        }
    }

    void Resolve(IEnumerable<Movie> movies)
    {
        var manual = JsonSerializer.Deserialize<Dictionary<string, string>>(Get("manual") ?? "{}")!;
        var nfos = JsonSerializer.Deserialize<Dictionary<string, Meta>>(Get("nfo") ?? "{}")!;
        var work = movies.Select(m => {
            m.manual = manual.GetValueOrDefault(m.key);
            string code = m.manual?.Split('|')[0] ?? m.code;
            return (m, code, key: code.Length == 0 ? "" : Codes.Key(code));
        }).ToArray();
        var matches = work.Select(x => x.key).Where(k => k.Length >= 2).Distinct()
            .ToDictionary(k => k, _ => new List<Meta>());
        void Add(string key, string doc)
        {
            var list = matches[key];
            if (list.Count < 15) list.Add(JsonSerializer.Deserialize<Meta>(doc)!);
        }
        // Same precedence, candidate order and cap as Find. Only misses fall through.
        ReadKeys("select c.k,w.doc from ref.codes c join ref.works w on w.id=c.id where c.k in (@keys) order by c.k,w.id", matches.Keys, Add);
        IEnumerable<string> Missing() => matches.Keys.Where(k => matches[k].Count == 0);
        if (hasSupplement) ReadKeys("select k,doc from wiki.supplement where k in (@keys)", Missing(), Add);
        ReadKeys("select k,doc from updates where k in (@keys)", Missing(), Add);

        foreach (var (m,code,key) in work)
        {
            if (matches.TryGetValue(key, out var found))
            {
                m.candidates = found.Count;
                m.meta = found.Count == 1 ? found[0] : found.FirstOrDefault(z => m.manual == code + "|" + z.mid);
            }
            if (nfos.TryGetValue(m.key, out var nfo)) { m.meta = nfo; m.manual = "NFO"; }
        }
        var aliases = new Dictionary<string,string[]>();
        ReadKeys("select name,items from ref.aliases where name in (@keys)",
            work.SelectMany(x => x.m.meta?.cast ?? []).Distinct(),
            (name,items) => aliases[name] = JsonSerializer.Deserialize<string[]>(items)!);
        HashSet<string>? covers = null;
        if (work.Length > 16 && Directory.Exists(Paths.Data("covers")))
        {
            try { covers = Directory.EnumerateFiles(Paths.Data("covers"), "*.jpg").ToHashSet(StringComparer.OrdinalIgnoreCase); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        foreach (var (m,code,_) in work)
        {
            if (m.meta != null)
            {
                m.aliases = m.meta.cast.SelectMany(n => aliases.GetValueOrDefault(n) ?? []).Distinct().ToArray();
                m.covers = Covers(m.meta, code);
            }
            else if (Regex.IsMatch(m.files[0].sha1, "^[A-Fa-f0-9]{40}$"))
                m.covers = ["https://static.115.com/video/" + m.files[0].sha1.ToUpperInvariant() + ".jpg"];
            m.custom = covers == null ? File.Exists(Pictures.Custom(m.key)) : covers.Count > 0 && covers.Contains(Pictures.Custom(m.key));
        }
    }

    readonly object reload = new();
    public void Load()
    {
        lock (reload)
        {
            var snapshot = JsonSerializer.Deserialize<List<Video>>(Get("snapshot")!)!;
            var result = new Dictionary<string,Movie>(snapshot.Count);
            // Reuse only filename-derived fields. Paths, sizes and part grouping may change.
            var previous = new Dictionary<string,Video>(videos.Count);
            foreach (var item in videos) previous[item.id] = item;
            foreach (var f in snapshot)
            {
                if (previous.TryGetValue(f.id, out var old) && old.name == f.name)
                    (f.code, f.tail) = (old.code, old.tail);
                else Codes.Parse(f);
                var key = f.code == "" ? "file-" + f.id : f.code;
                if (!result.TryGetValue(key, out var m)) result[key] = m = new() { code = f.code, key = key };
                m.files.Add(f);
            }
            foreach (var m in result.Values)
            {
                bool letters = m.files.Any(x => Regex.IsMatch(x.tail, @"^[-_]?[ABDE](?![A-Z0-9])"));
                foreach (var f in m.files) f.part = Codes.Part(f.tail, letters);
                if (m.files.Count > 1)
                    m.files = m.files.OrderBy(x => Codes.Order(x.part)).ThenByDescending(x => x.ltx).ThenByDescending(x => x.bytes).ToList();
            }
            Resolve(result.Values);
            videos = snapshot; all = result;
        }
    }
    // Wiki.Capture holds on to the old dictionary during batch downloads.
    // Publish a replacement instead of mutating that snapshot in place.
    void ReloadMovie(string key)
    {
        lock (reload)
        {
            if (!all.TryGetValue(key, out var old)) return;
            var next = new Movie { key = key, code = old.code, files = old.files };
            Resolve([next]);
            all = new(all) { [key] = next };
        }
    }
    public void ImportNfo(string key, string path)
    {
        if (new FileInfo(path).Length > 2097152) throw new Exception("NFO 超过 2 MB");
        using var xr = System.Xml.XmlReader.Create(path, new System.Xml.XmlReaderSettings { DtdProcessing = System.Xml.DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 2100000 });
        var root = System.Xml.Linq.XElement.Load(xr);
        string F(string k) => root.Element(k)?.Value.Trim() ?? "";
        string[] Values(string tag) => root.Elements(tag).Select(x => x.Value.Trim()).Where(x => x != "").ToArray();
        var m = new Meta { title = F("title"), zh = F("title"), mid = -2, cast = root.Elements("actor").Select(a => a.Element("name")?.Value.Trim() ?? "").Where(n => n.Length > 0).ToArray(), director = F("director"), studio = F("studio"), date = F("premiered") != "" ? F("premiered") : F("year"), tags = Values("genre"), duration = F("runtime") == "" ? "" : F("runtime") + " 分钟" };
        if (m.title.Length == 0) throw new Exception("没有找到 NFO 的 title 字段");
        var map = JsonSerializer.Deserialize<Dictionary<string, Meta>>(Get("nfo") ?? "{}")!;
        map[key] = m; Set("nfo", JsonSerializer.Serialize(map));
        foreach (var file in new[] { Path.ChangeExtension(path, ".jpg"), Path.Combine(Path.GetDirectoryName(path)!, "poster.jpg") })
        {
            if (File.Exists(file) && new FileInfo(file).Length < 15728640) { try { File.WriteAllBytes(Pictures.Custom(key), Pictures.Shrink(File.ReadAllBytes(file), 1200)); } catch { } break; }
        }
        ReloadMovie(key);
    }
    public void Assign(string k, string code)
    {
        var nfos = JsonSerializer.Deserialize<Dictionary<string, Meta>>(Get("nfo") ?? "{}")!; if (nfos.Remove(k)) Set("nfo", JsonSerializer.Serialize(nfos));
        var map = JsonSerializer.Deserialize<Dictionary<string, string>>(Get("manual") ?? "{}")!;
        if (code == "") map.Remove(k); else map[k] = code;
        Set("manual", JsonSerializer.Serialize(map)); ReloadMovie(k);
    }
}
