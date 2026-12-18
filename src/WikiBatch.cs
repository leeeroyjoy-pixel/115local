namespace Local115;

record WikiResource(int rid, Incoming link, bool ltx);
record WikiWork(int mid, string code, Movie? local, List<WikiResource> resources);
record WikiSelection(IReadOnlyList<int> ids, Dictionary<int, string> owned, Dictionary<string, Movie> movies);

partial class Wiki
{
    public WikiSelection Capture(WikiQuery query, Dictionary<string, Movie> movies)
    {
        lock (gate)
        {
            if (last != query || !ReferenceEquals(snapshot, movies))
                throw new Exception("筛选结果已更新，请刷新 Wiki 后重试");
            // Filter replaces the list. Later page reads cannot change this order.
            return new(matches, new(owned), movies);
        }
    }

    public static IEnumerable<WikiWork> ReadWorks(WikiSelection selection, CancellationToken ct)
    {
        using var db = Open();
        using var cmd = Cmd(db, """
            select l.code,r.rid,r.source,r.link from listing l
            join resources r on r.id=l.id where l.id=$p0 order by r.bytes desc,r.rid
            """, 0);
        foreach (int mid in selection.ids)
        {
            ct.ThrowIfCancellationRequested();
            cmd.Parameters[0].Value = mid;
            using var r = cmd.ExecuteReader();
            string code = "";
            List<WikiResource> links = [];
            while (r.Read())
            {
                ct.ThrowIfCancellationRequested();
                code = r.GetString(0);
                if (Parse(r.GetString(3)) is { } link)
                    links.Add(new(r.GetInt32(1), link, r.GetString(2).StartsWith("LTX", StringComparison.OrdinalIgnoreCase)));
            }
            if (links.Count == 0) continue;
            selection.movies.TryGetValue(selection.owned.GetValueOrDefault(mid, code), out var movie);
            yield return new(mid, code, movie, links);
        }
    }
}

class WikiBatch
{
    public const int Limit = 100;
    public List<PlanRow> Rows { get; } = [];
    public int Duplicates { get; private set; }
    public int Owned { get; private set; }
    public int Conflicts { get; private set; }

    public static WikiBatch Select(IEnumerable<WikiWork> works, IEnumerable<CloudItem> remote,
        HashSet<string> blocked, CancellationToken ct)
    {
        var batch = new WikiBatch();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var task in remote)
        {
            if (task.status == "failed") continue;
            if (CloudPlan.Parse(task.url) is { } link) seen.Add(link.identity);
            if (task.hash != "") seen.Add("bt:" + task.hash);
        }
        bool AlreadySubmitted(Incoming link) =>
            seen.Contains(link.identity) || blocked.Contains(CloudPlan.Digest(link.identity)) ||
            (link.identity.StartsWith("bt:") && blocked.Contains("h" + link.identity[3..].ToLowerInvariant()));

        var parts = new HashSet<(string, string)>();
        foreach (var work in works)
        {
            ct.ThrowIfCancellationRequested();
            var key = Codes.Key(work.code);
            var candidates = new List<PlanRow>();
            foreach (var resource in work.resources)
            {
                var x = resource.link;
                var video = x.type == "磁力" && x.title.StartsWith("磁力链接 · ")
                    ? new Video() : CloudPlan.ParseVideo(x.title);
                if (key != "" && video.code != "" && Codes.Key(video.code) != key)
                {
                    batch.Conflicts++;
                    continue;
                }
                candidates.Add(new PlanRow {
                    id = resource.rid, input = x, code = work.code, part = CloudPlan.VideoPart(video, work.local),
                    ltx = resource.ltx || video.ltx > 0, size = x.size, workId = work.mid
                });
            }
            // Rank before deduplication so a second click never picks a lower-ranked copy.
            var ranked = candidates.OrderByDescending(x => x.ltx).ThenByDescending(x => x.size).ThenBy(x => x.id).ToList();
            if (ranked.Count == 0) continue;
            bool split = ranked[0].part != "" || work.local?.files.Any(f => f.part != "") == true;
            foreach (var group in ranked.Where(x => (x.part != "") == split).GroupBy(x => x.part).OrderBy(g => Codes.Order(g.Key)))
            {
                var row = group.First();
                if (work.local?.files.Any(f => f.part == "" || f.part == row.part) == true)
                {
                    batch.Owned++;
                    continue;
                }
                if (!parts.Add((key == "" ? "#" + work.mid : key, row.part)) ||
                    group.Any(x => AlreadySubmitted(x.input!)))
                {
                    batch.Duplicates++;
                    continue;
                }
                seen.Add(row.input!.identity);
                batch.Rows.Add(row);
                if (batch.Rows.Count == Limit) return batch;
            }
        }
        return batch;
    }
}
