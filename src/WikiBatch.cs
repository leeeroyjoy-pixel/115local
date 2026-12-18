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
        // Fetch bounded groups, restore the exact captured order before ranking.
        foreach (var ids in selection.ids.Chunk(128))
        {
            ct.ThrowIfCancellationRequested();
            using var cmd = Cmd(db, $"""
                select r.id,l.code,r.rid,r.source,r.link from resources r
                join listing l on l.id=r.id where r.id in ({IdList(ids)})
                order by r.id,r.bytes desc,r.rid
                """);
            Dictionary<int,WikiWork> batch = [];
            using (var r = cmd.ExecuteReader())
            {
                while (r.Read())
                {
                    ct.ThrowIfCancellationRequested();
                    if (Parse(r.GetString(4)) is not { } link) continue;
                    int mid = r.GetInt32(0);
                    if (!batch.TryGetValue(mid, out var work))
                    {
                        string code = r.GetString(1);
                        selection.movies.TryGetValue(selection.owned.GetValueOrDefault(mid, code), out var movie);
                        batch[mid] = work = new(mid, code, movie, []);
                    }
                    work.resources.Add(new(r.GetInt32(2), link, r.GetString(3).StartsWith("LTX", StringComparison.OrdinalIgnoreCase)));
                }
            }
            foreach (int mid in ids)
                if (batch.TryGetValue(mid, out var work)) yield return work;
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
