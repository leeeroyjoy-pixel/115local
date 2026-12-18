namespace Local115;

static class WikiBatchTest
{
    public static async Task Run()
    {
        static WikiResource Link(int rid, string name = "", long size = 50, bool ltx = false)
        {
            string url = $"magnet:?xt=urn:btih:{rid:X40}&dn={name}&xl={size}";
            return new(rid, CloudPlan.Parse(url)!, ltx);
        }
        static WikiWork Work(int n) => new(n, $"DEMO-{n:D3}", null, [Link(n)]);
        var split = new WikiWork(1, "DEMO-001", new Movie { files = [new Video { part = "1" }] }, [
            Link(1, "DEMO-001-CD1"), Link(2, "DEMO-001-CD2", 100),
            Link(3, "DEMO-001-CD2", 40, true), Link(4, "DEMO-001-CD2", 60, true),
            Link(5, "DEMO-001-CD3"), Link(6, "OTHER-999"), Link(7, "DEMO-001", 200)
        ]);
        var works = new List<WikiWork> { split, Work(5), Work(8), Work(9), Work(10), Work(11) };
        works.AddRange(Enumerable.Range(12, 200).Reverse().Select(Work));
        var remote = new CloudItem(8.ToString("x40"), "", "active", "", 0, "", "", "", false, false);
        var batch = WikiBatch.Select(works, [remote, remote with { hash = "", url = Link(9).link.url },
            remote with { hash = "", status = "failed", url = Link(11).link.url }],
            [CloudPlan.Digest(Link(10).link.identity)], default);
        if (batch.Owned != 1 || batch.Conflicts != 1 || batch.Duplicates != 4 ||
            batch.Rows.Count != 100 || !batch.Rows.Take(5).Select(x => x.id).SequenceEqual([4, 5, 11, 211, 210]))
            throw new Exception("Wiki batch ranking, parts, order or limit");
        var next = WikiBatch.Select([split], [remote with { url = Link(4).link.url }], [], default);
        if (!next.Rows.Select(x => x.id).SequenceEqual([5]))
            throw new Exception("Wiki batch must not submit an alternate version");
        if (WikiBatch.Select([], [], [], default).Rows.Count != 0) throw new Exception("empty batch");
        foreach (var scenario in new[] { "cancel", "unknown", "quota" })
        {
            using var stop = new CancellationTokenSource();
            var log = new List<Submission>();
            int calls = 0;
            await CloudPlan.Run(batch.Rows, _ =>
            {
                calls++;
                if (scenario == "cancel") stop.Cancel();
                return Task.FromResult(scenario switch {
                    "cancel" => new CloudReply(true, "", ""),
                    "unknown" => new CloudReply(false, "", "timeout", true),
                    _ => new CloudReply(false, "", "配额不足")
                });
            }, log.Add, stop.Token, 0);
            if (calls != 1 || log.Count(x => x.state == "skipped") != 99) throw new Exception("Wiki batch " + scenario);
        }
    }
}
