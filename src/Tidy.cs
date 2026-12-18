using System.IO;
using System.Text;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
namespace Local115;

record TFile(string id, string parent, string name, string dir, bool folder = false, long bytes = 0, string sha = "", bool star = false)
{
    public string full => dir.TrimEnd('/') + "/" + name;
    public bool hashed => !folder && bytes > 0 && Regex.IsMatch(sha, "^[A-F0-9]{40}$");
    public string ext => Path.GetExtension(name).ToLowerInvariant();
}
record TInfo(TFile item, bool empty, string[] ancestors);
record TOptions(int depth, bool protect, string find, string replace, string[] exclude);
record TRow(int index, string mode, TFile item, string action, string reason, string target, string name, string dest, TFile? keep, bool conflict);
record TStep(string op, TFile? item, string target, string dir, string name, TFile? keep = null);
record TPlan(string token, DateTime expires, TFile scope, TOptions options, TRow[] rows, TStep[] steps)
{
    public string Digest() => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(this)));
}
interface ITidy
{
    Task<TFile[]> List(TFile folder, CancellationToken ct);
    Task<TInfo> Detail(string id, CancellationToken ct);
    Task<string> Write(TStep step, CancellationToken ct);
}
static class TidyRules
{
    public static readonly TFile Root = new("0", "", "", "", true);
    public static string Norm(string name) => name.Normalize(NormalizationForm.FormKC).TrimEnd(' ', '.').ToUpperInvariant();
    static readonly Dictionary<string, string> types = new()
    {
        ["视频"] = "mp4 mkv avi mov wmv flv webm m4v ts mpg mpeg m2ts rmvb rm 3gp vob asf mts f4v",
        ["图片"] = "jpg jpeg png webp bmp gif heic heif tif tiff avif",
        ["音频"] = "mp3 ogg wav flac m4a aac wma opus ape aiff",
        ["文档"] = "doc docx xls xlsx ppt pptx pdf txt md rtf csv epub odt",
        ["压缩包"] = "rar zip 7z tar gz tgz bz2 xz"
    };
    static readonly Dictionary<string, string> byExt = types.SelectMany(t => t.Value.Split(' ').Select(s => (s, t.Key))).ToDictionary(x => "." + x.s, x => x.Key);
    static string Type(TFile f) => byExt.GetValueOrDefault(f.ext, "");
    static readonly Regex prefix = new(@"^(?:[\[【]?(?:www\.)?[a-z0-9-]+(?:\.[a-z0-9-]+)*\.(?:com|net|org|cc|la|me|cn|tv|xyz|vip|top|co|io|club|app|site|info|live|pro)(?:[\]】]|[@＠]|\s+)[\s_-]*)+", RegexOptions.IgnoreCase);
    static readonly Regex code = new(@"^(?<a>[A-Za-z]{2,10}|T[23]8|C)[-_ .]?(?<b>\d{3,6})(?<tail>.*)$", RegexOptions.IgnoreCase);
    static readonly Regex safe = new(@"^(?:[\s._\-\[\]()【】]*(?:(?:CD|PART|EP|D|HHB|4KS)[. _-]?\d{1,2}|LTX|4K|8K|1080P|720P|2160P|HD|FHD|60FPS|120FPS|H26[45]|X26[45]|HEVC|HDR|VR|UC|无码破解|無碼破解|无码|中字|字幕|中文|CHS|CHT|C|U))*[\s._\-\[\]()【】]*$", RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(100));
    static readonly Regex segment = new(@"(?:CD|PART|EP|D|HHB|4KS)[. _-]?(\d{1,2})(?!\d)", RegexOptions.IgnoreCase);
    static readonly Regex extra = new(@"预告|預告|花絮|采访|特典|个人|個人|样片|写真|自拍|家庭|私人|TRAILER|SAMPLE|EXTRA|PREVIEW|BEHIND|MAKING|BONUS|^IMG[_-]|^VID[_-]|^DSC[_-]", RegexOptions.IgnoreCase);
    static readonly Regex promo = new(@"推广|推廣|广告|廣告|扫码下载|扫码安装|立即下载|安装教程|APP下载|APP下載|下载APP|加群|博彩|在线赌场|注册送|註冊送|最新网址|最新地址|永久网址|最新域名|充值返", RegexOptions.IgnoreCase);
    public static bool Locked(TFile f, bool protect) => protect && (f.star || f.full.Split('/').Contains("星标"));
    static string SplitKey(TFile file)
    {
        if (Type(file) != "视频" && file.ext != ".iso") return "";
        string stem = Path.GetFileNameWithoutExtension(file.name);
        var m = Regex.Match(stem, @"(?i)(?:CD|PART|EP|HHB|4KS|DISC|DISK|DVD)[. _-]?(\d{1,3})(?!\d)");
        if (m.Success) return "CD" + int.Parse(m.Groups[1].Value);
        return Regex.Match(stem.ToUpperInvariant(), @"(?:^|[-_ .])([A-E]|SP\d*|\d{1,2})$").Groups[1].Value;
    }
    static bool Valid(string n) => n.Length is > 0 and <= 200 && n.Trim() == n && !n.EndsWith('.') && !n.Any(char.IsControl) && n.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && Encoding.UTF8.GetByteCount(n) <= 250;
    public static List<TRow> Make(TFile root, TOptions opt, List<TFile> items, HashSet<string> empty, HashSet<string> excluded)
    {
        List<TRow> rows = [];
        var names = items.GroupBy(x => x.parent).ToDictionary(g => g.Key, g => g.Select(x => Norm(x.name)).ToHashSet());
        var reserved = new Dictionary<(string, string), HashSet<string>>();
        HashSet<string> Used(string m, string id)
        {
            if (!reserved.TryGetValue((m, id), out var set)) reserved[(m, id)] = set = names.TryGetValue(id, out var orig) ? new(orig) : [];
            return set;
        }
        void Add(string mode, TFile f, string why, string op = "", string target = "", string name = "", string dest = "", TFile? keep = null, bool conflict = false)
            => rows.Add(new(rows.Count, mode, f, op, why, target, name, dest, keep, conflict));
        void Suggest(string mode, TFile f, string why, string target, string dir, string n)
        {
            bool move = target != f.parent;
            if (!move && Norm(n) == Norm(f.name)) return;
            if (!Valid(n)) { Add("review", f, "目标名无效或过长，跳过 " + n); return; }
            var source = Used(mode, f.parent); var dest = Used(mode, target);
            string original = n;
            for (int k = 2; dest.Contains(Norm(n)) || n != f.name && source.Contains(Norm(n)); k++)
                n = Path.GetFileNameWithoutExtension(original) + " (" + k + ")" + Path.GetExtension(original);
            if (!Valid(n)) { Add("review", f, "无法生成安全的名称"); return; }
            source.Add(Norm(n)); dest.Add(Norm(n));
            Add(mode, f, why, move ? "move" : "rename", target, n, dir, null, original != n);
        }
        var files = items.Where(x => !x.folder && !excluded.Contains(x.id)).ToList();
        var paired = new HashSet<string>();
        static string Stem(TFile f) => Norm(Path.GetFileNameWithoutExtension(f.name));
        foreach (var directory in items.Where(f => !f.folder).GroupBy(f => f.parent))
        {
            var media = directory.Where(f => Type(f) == "视频" || f.ext == ".iso").ToArray();
            if (media.Length == 0) continue;
            var stems = media.ToLookup(Stem);
            foreach (var sidecar in directory.Where(x => x.ext is ".ass" or ".srt" or ".ssa" or ".sub" or ".idx" or ".vtt" or ".nfo" || Type(x) == "图片"))
            {
                var key = Regex.Replace(Stem(sidecar), @"(?:[._ -](?:CHS|CHT|ZH|ZH-CN|CN|ENG|EN|JA|FORCED|DEFAULT|POSTER|FANART|THUMB))+$", "");
                var matches = stems[key].Concat(stems[Stem(sidecar)]).ToArray();
                if (matches.Length == 0 && Type(sidecar) == "图片" && key is not ("POSTER" or "FANART" or "COVER" or "FOLDER")) continue;
                paired.Add(sidecar.id);
                foreach (var video in matches.Length > 0 ? matches : media) paired.Add(video.id);
            }
        }
        var groups = new List<(TFile f, string label, int priority)>();
        var protectedFiles = new HashSet<string>();
        var top = items.Where(x => x.parent == root.id).ToLookup(x => Norm(x.name));
        var ambiguous = files.Where(f => Type(f) == "视频" && f.bytes > 0 && f.bytes <= 60 * 1024 * 1024 && !extra.IsMatch(f.name) && promo.IsMatch(f.name)).GroupBy(f => f.parent).Where(g => g.Count() >= 2).Select(g => g.Key).ToHashSet();
        foreach (var f in items)
        {
            if (excluded.Contains(f.id)) { Add("review", f, "已排除或受星标保护，目录内不扫描"); continue; }
            if (f.folder)
            {
                if (empty.Contains(f.id))
                {
                    if (f.name is "云下载" or "星标" || f.star) Add("review", f, "特殊目录，保留");
                    else Add("empty", f, "当前清单中为空，执行时将再次核对目录列表与详情", "trash", f.parent);
                }
                continue;
            }
            bool side = paired.Contains(f.id);
            string type = Type(f);
            if (side || ((type == "视频" || f.ext == ".iso") && extra.IsMatch(f.name))) { protectedFiles.Add(f.id); Add("review", f, side ? "有配套字幕或资料，保留整组" : "疑似预告、花絮或个人短片，保留"); continue; }
            if (!f.hashed) { Add("review", f, "缺少有效 SHA-1 或大小为零，跳过"); continue; }
            if (type != "")
            {
                var existing = top[Norm(type)].ToArray();
                if (existing.Length == 0) Suggest("classify", f, type, "@" + type, root.full.TrimEnd('/') + "/" + type, f.name);
                else if (existing.Length == 1 && existing[0].folder && !excluded.Contains(existing[0].id))
                    Suggest("classify", f, type, existing[0].id, existing[0].full, f.name);
                else Add("review", f, "分类目录重名或受保护，跳过分类");
            }
            if (f.parent != root.id) Suggest("flat", f, "平铺至所选目录", root.id, root.full, f.name);
            if (opt.find != "" && f.name.Contains(opt.find, StringComparison.Ordinal))
                Suggest("replace", f, "区分大小写，包含扩展名", f.parent, f.dir, f.name.Replace(opt.find, opt.replace, StringComparison.Ordinal));
            if (type != "视频" && f.ext != ".iso") continue;
            string stem = Path.GetFileNameWithoutExtension(f.name);
            string clean = prefix.Replace(stem, "");
            if (clean.Length == 0 || extra.IsMatch(clean)) continue;
            var v = new Video { name = clean + Path.GetExtension(f.name), path = f.dir }; Codes.Parse(v);
            var match = code.Match(clean);
            string tail = match.Groups["tail"].Value;
            bool simple = match.Success && v.code != "" && v.code.Equals(match.Groups["a"].Value + "-" + match.Groups["b"].Value, StringComparison.OrdinalIgnoreCase) && safe.IsMatch(tail) && !Regex.IsMatch(tail, @"(?i)^[\s._-]*[ABCDE]$");
            bool fc = v.code.StartsWith("FC2-PPV-") && Regex.IsMatch(clean, @"(?i)^FC2[-._ ]?(?:PPV[-._ ]?)?\d{5,8}(?!\d)") && safe.IsMatch(v.tail);
            if (fc) tail = v.tail;
            var parts = segment.Matches(tail);
            if ((simple || fc) && parts.Count <= 1)
            {
                var part = parts.Count == 0 ? "整片" : "CD" + int.Parse(parts[0].Groups[1].Value);
                groups.Add((f, v.code + " · " + part, v.ltx));
                clean = v.code + tail;
            }
            else if (v.code != "") Add("review", f, "编号或分片后缀不明确，不参与版本取舍");
            if (clean != stem) Suggest("clean", f, clean != prefix.Replace(stem, "") ? "规范番号，保留原分片与后缀" : "移除明确的站点前缀", f.parent, f.dir, clean + Path.GetExtension(f.name));
            if (type == "视频" && f.bytes <= 60 * 1024 * 1024 && v.code == "")
            {
                var hit = promo.Match(clean);
                if (hit.Success) Add("ads", f, "疑似推广 · " + hit.Value, "trash", f.parent);
                else if (Regex.IsMatch(clean, "AI生成視頻|美女直播|最新手游"))
                {
                    if (ambiguous.Contains(f.parent)) Add("ads", f, "同目录有多条推广短片，需人工确认", "trash", f.parent);
                    else Add("review", f, "短片用途不明确，保留");
                }
            }
        }
        foreach (var g in files.Where(f => f.hashed && !protectedFiles.Contains(f.id)).GroupBy(f => (f.sha, f.bytes)).Where(g => g.Count() > 1))
        {
            if (g.Select(SplitKey).Distinct().Count() > 1)
            {
                foreach (var f in g) Add("review", f, "内容相同但分片标记不一致，保留");
                continue;
            }
            var sorted = g.OrderByDescending(f => new Video { name = f.name, path = f.dir }.ltx).ThenBy(f => f.id.Length).ThenBy(f => f.id, StringComparer.Ordinal).ToList();
            foreach (var f in sorted.Skip(1)) Add("exact", f, "字节数与 SHA-1 一致", "trash", f.parent, keep: sorted[0]);
        }
        foreach (var g in groups.GroupBy(x => x.label).OrderBy(g => g.Key).Where(g => g.Count() > 1))
        {
            var sorted = g.OrderByDescending(x => x.priority).ThenByDescending(x => x.f.bytes).ThenBy(x => x.f.id.Length).ThenBy(x => x.f.id, StringComparer.Ordinal).ToList();
            var first = sorted[0];
            foreach (var x in sorted.Skip(1))
            {
                var reason = g.Key + " · " + (first.priority > x.priority ? "LTX 优先" : first.f.bytes > x.f.bytes ? "保留大版" : "大小相同");
                if (first.f.sha != x.f.sha && first.priority == x.priority && first.f.bytes == x.f.bytes) Add("review", x.f, reason + "，内容不同，保留两份", keep: first.f);
                else Add("version", x.f, reason + (first.f.sha != x.f.sha ? " · 内容不同" : " · 相同内容"), "trash", x.f.parent, keep: first.f);
            }
        }
        return rows;
    }
}
