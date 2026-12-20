using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;

namespace Local115;

// Offline fixture for --mosaic-test --relay-grid. Exercise the real local HTTP
// relay and mpv demuxer without loading account information or connecting to 115.
sealed class GridSource
{
    readonly byte[] movie;
    int active, requests;
    public int Peak {get; private set;}
    public GridSource()
    {
        using var data = new MemoryStream();
        data.Write("YUV4MPEG2 W128 H72 F15:1 Ip A1:1 C420jpeg\n"u8);
        var frame = new byte[128*72*3/2];
        new Random(7).NextBytes(frame);
        for(int i=0;i<900;i++)
        {
            data.Write("FRAME\n"u8);
            frame[0]=(byte)i;
            data.Write(frame);
        }
        movie=data.ToArray();
    }
    public Relay Create(Library lib) => new(lib, mosaic:true)
    {
        resolve = (_, f, _) => Task.FromResult(new StreamInfo(f.id, "", true)),
        fetch = Read
    };

    async Task<HttpResponseMessage> Read(StreamInfo source, string? range, CancellationToken ct)
    {
        var n = Interlocked.Increment(ref active);
        try
        {
            lock(this) Peak=Math.Max(Peak,n);
            await Task.Delay(45,ct);
            if (n>4 || Interlocked.Increment(ref requests)==1) return new(HttpStatusCode.TooManyRequests);
            var r=RangeHeaderValue.Parse(range!).Ranges.Single();
            var start=(int)r.From!.Value;
            int end=(int)Math.Min(movie.Length-1,r.To??long.MaxValue);
            if(start>end) return new(HttpStatusCode.RequestedRangeNotSatisfiable);
            var content = new ByteArrayContent(movie,start,end-start+1);
            content.Headers.ContentRange=new(start,end,movie.Length);
            return new(HttpStatusCode.PartialContent){Content=content};
        }
        finally { Interlocked.Decrement(ref active); }
    }

    public async Task CheckRanges(Library lib)
    {
        using var client = new HttpClient(new HttpClientHandler{UseProxy=false}){Timeout=TimeSpan.FromSeconds(10)};
        using var relay = Create(lib);
        var url = await relay.Prepare(new Video{id="999",bytes=movie.Length});
        using var head = await client.SendAsync(new(HttpMethod.Head,url));
        if(head.Content.Headers.ContentLength!=movie.Length)throw new Exception("HEAD length");
        await Task.WhenAll(Enumerable.Range(0,8).Select(async i=>{
            int start = i*7919, end=start+2500000;
            using var req = new HttpRequestMessage(HttpMethod.Get,url);
            req.Headers.Range=new(start,end);
            using var response = await client.SendAsync(req);
            var body=await response.Content.ReadAsByteArrayAsync();
            if (response.StatusCode!=HttpStatusCode.PartialContent || !movie.AsSpan(start,end-start+1).SequenceEqual(body))
                throw new Exception("corrupt range");
        }));
        if(Peak is <2 or >3)throw new Exception("unexpected concurrency "+Peak);
        using var stale = Create(lib);
        int count = 0;
        stale.fetch = (info,range,ct) => Interlocked.Increment(ref count)==1
            ? Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden)) : Read(info,range,ct);
        var renewed = await stale.Prepare(new Video{id="600",bytes=movie.Length});
        using var probe = await client.SendAsync(new(HttpMethod.Head,renewed));
        if(!probe.IsSuccessStatusCode || count!=2)throw new Exception("renewal");
        using var wrong = Create(lib);
        using var invalid = await client.SendAsync(new(HttpMethod.Head,await wrong.Prepare(new Video{id="601",bytes=movie.Length+1})));
        if(invalid.StatusCode!=HttpStatusCode.BadGateway)throw new Exception("unexpected total accepted");
        using var playlist = Create(lib);
        var preview = new StreamInfo("https://media.115.com/film.m3u8","",false);
        playlist.fetch = (info,_,_) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){
            Content = info == preview ? new StringContent("#EXTM3U\n#EXTINF:1,\nsegment.ts\n") : new ByteArrayContent([1,2,3])
        });
        var body = await client.GetStringAsync(await playlist.Prepare(new Video{id="602"},preview));
        var child = body.Split('\n')[2];
        if (!child.StartsWith(playlist.Base,StringComparison.Ordinal) || !(await client.GetByteArrayAsync(child)).SequenceEqual(new byte[]{1,2,3}))
            throw new Exception("HLS child");
    }
}
