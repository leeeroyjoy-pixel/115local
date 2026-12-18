using HtmlAgilityPack;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Local115;

partial class LiveStore
{
    const string ArchiveRoot = "https://avdanyuwiki.com/";
    const string MonthPattern = @"(?:19[89]\d|20\d\d)/(?:0[1-9]|1[012])";

    // Only discover month names. Never follow an arbitrary URL supplied by the page.
    static string[] ArchiveMonths(string html)
    {
        var pattern = @"<option\b[^>]*\bvalue\s*=\s*['""](?:https://avdanyuwiki\.com)?/(" + MonthPattern + @")/['""]";
        var months = Regex.Matches(html, pattern, RegexOptions.IgnoreCase, TimeSpan.FromSeconds(2))
            .Select(m => m.Groups[1].Value.Replace('/', '-')).Distinct().OrderDescending(StringComparer.Ordinal).ToArray();
        if (months.Length == 0) throw new Exception("未识别到 avdanyu 月度归档");
        return months;
    }

    sealed record Cursor(string[] Months, int Index = 0, int Page = 1, int Pages = 1, string Previous = "")
    {
        public bool Done => Index == Months.Length;
        public string Label => Done ? $"已完成 {Index} 个月的归档" :
            $"已完成 {Index}/{Months.Length} 个月 · {Months[Index]} 第 {Page}" + (Page == 1 ? " 页" : $"/{Pages} 页");
    }
    Cursor? Checkpoint() => State("archiveCursor") is { Length: > 0 } json ? JsonSerializer.Deserialize<Cursor>(json) : null;
    public bool Pending => State("archiveMode") == "pending";
    public void PauseArchive() { if (Pending) Put("archiveMode", "paused"); }

    static int PageCount(string html, string home)
    {
        int pages = 1;
        foreach (Match m in Regex.Matches(html, Regex.Escape(home) + @"page/(\d+)/"))
        {
            if (!int.TryParse(m.Groups[1].Value, out int page) || page > 10000) throw new Exception("归档页码异常");
            pages = Math.Max(pages, page);
        }
        return pages;
    }

    // Yield between batches so the wall and the Wiki can refresh while history is loading.
    public async Task ArchiveBatch(Action<string> progress, CancellationToken ct, int limit = 16,
        Func<string,CancellationToken,Task<string>>? read = null)
    {
        bool throttle = read == null;
        read ??= Fetch;
        var cursor = Checkpoint();
        if (cursor == null)
        {
            progress("正在读取 avdanyu 月度归档…");
            cursor = new Cursor(ArchiveMonths(await read(ArchiveRoot, ct)));
            Put("archiveCursor", JsonSerializer.Serialize(cursor));
        }
        for (int i = 0; i < limit && !cursor.Done; i++)
        {
            ct.ThrowIfCancellationRequested();
            string ym = cursor.Months[cursor.Index];
            string month = ym.Replace('-', '/');
            if (!Regex.IsMatch(month, "^" + MonthPattern + "$")) throw new Exception("归档月份异常");
            string home = ArchiveRoot + month + "/";
            string url = cursor.Page == 1 ? home : home + "page/" + cursor.Page + "/";
            progress("历史资料 · " + cursor.Label);
            if (throttle) await Task.Delay(1300, ct);
            var html = await read(url, ct);
            int pages = Math.Max(cursor.Pages, PageCount(html, home));
            var doc = new HtmlDocument();
            doc.LoadHtml(html);
            var rows = doc.DocumentNode.Descendants("article").Select(a => ParseArticle(a, ym))
                .OfType<Post>().DistinctBy(p => p.post).ToArray();
            var signature = string.Join(",", rows.Select(p => p.post).Order());
            if (rows.Length == 0 || signature == cursor.Previous || rows.All(p => Keys(p.meta).Length == 0))
                throw new Exception("归档内容重复或缺少编号，已保留上次进度");
            var next = cursor.Page == pages ? new Cursor(cursor.Months, cursor.Index + 1)
                : cursor with { Page = cursor.Page + 1, Pages = pages, Previous = signature };
            Merge(rows, ym, ct, () =>
            {
                Put("archiveCursor", JsonSerializer.Serialize(next));
                Put("archiveError", "");
                if (next.Done) Put("archiveMode", "done");
                if (cursor.Page == pages && ym == DateTime.Now.ToString("yyyy-MM"))
                {
                    Put("full", ym);
                    Put("month", ym);
                    Put("works", Now);
                }
            });
            cursor = next;
        }
        progress(cursor.Label);
    }
}
