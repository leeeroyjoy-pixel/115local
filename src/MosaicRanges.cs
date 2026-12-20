using System.Buffers;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;

namespace Local115;
sealed partial class Relay
{
    // mpv keeps open-ended requests alive even while paused. Share short upstream
    // reads across tiles, releasing the slot BEFORE a potentially blocking local write.
    static readonly SemaphoreSlim slots = new(3, 3);
    const int Block = 2 * 1024 * 1024;
    readonly SemaphoreSlim refresh = new(1, 1);
    Video? source;
    public volatile string Failure = "";
    internal Func<Library, Video, CancellationToken, Task<StreamInfo>> resolve = Drive.Stream;
    internal Func<StreamInfo, string?, CancellationToken, Task<HttpResponseMessage>> fetch = Drive.Request;

    async Task Renew(string id, StreamInfo old, CancellationToken ct)
    {
        await refresh.WaitAsync(ct);
        try
        {
            if (!ReferenceEquals(links[id], old)) return;
            var info = await resolve(lib, source!, ct);
            if (!info.Original) throw new InvalidDataException("播放源已变更");
            links[id] = info;
        }
        finally { refresh.Release(); }
    }

    async Task ServeRanges(Stream output, string id, string? range, bool head, CancellationToken ct)
    {
        var requested = range == null ? null : RangeHeaderValue.Parse(range).Ranges.Single();
        long position = requested?.From ?? 0, last = requested?.To ?? long.MaxValue;
        long? length = null;
        bool sent = false;
        byte[] buffer = ArrayPool<byte>.Shared.Rent(Block);
        try
        {
            while (position <= last)
            {
                int size = !sent ? (head ? 1 : 256 * 1024) : Block;
                long end = position + Math.Min(last - position, size - 1);
                int count = 0;
                for (int attempt = 0; ; attempt++)
                {
                    var info = links[id];
                    bool renew = false, sequential = false;
                    TimeSpan delay = TimeSpan.FromMilliseconds(400 * (1 << attempt) + Random.Shared.Next(200));
                    await slots.WaitAsync(ct);
                    try
                    {
                        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                        timeout.CancelAfter(TimeSpan.FromSeconds(18));
                        using var response = await fetch(info, $"bytes={position}-{end}", timeout.Token);
                        var headers = response.Content.Headers;
                        int code = (int)response.StatusCode;
                        if (code == 206)
                        {
                            var r = headers.ContentRange;
                            if (r?.Unit != "bytes" || r.From != position || r.To is not long to || to > end ||
                                r.Length is not long total || to >= total || (length != null && length != total) ||
                                (source!.bytes > 0 && source.bytes != total))
                                throw new InvalidDataException("分段范围不一致");
                            count = checked((int)(to - position + 1));
                            var input = await response.Content.ReadAsStreamAsync(timeout.Token);
                            await input.ReadExactlyAsync(buffer.AsMemory(0, count), timeout.Token);
                            length = total;
                            last = Math.Min(last, total - 1);
                            break;
                        }
                        if (code == 200 && position == 0 && !sent && requested?.To == null)
                        {
                            // Some sources only support a sequential response. Never splice
                            // one into a seek or hold a shared range slot during playback.
                            sequential = true;
                            slots.Release();
                            var len = headers.ContentLength is long n ? $"Content-Length: {n}\r\n" : "";
                            sent = true;
                            await output.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nConnection: close\r\n{len}\r\n"), ct);
                            if (!head) await response.Content.CopyToAsync(output, ct);
                            return;
                        }
                        renew = (code is 401 or 403 or 410) && attempt == 0;
                        if (!renew && code is not (408 or 429 or 500 or 502 or 503 or 504))
                            throw new HttpRequestException(null, null, response.StatusCode);
                        var retry = response.Headers.RetryAfter;
                        var wait = retry?.Delta ?? (retry?.Date - DateTimeOffset.UtcNow);
                        if (wait > TimeSpan.FromSeconds(8) || attempt >= 2) throw new HttpRequestException(null, null, response.StatusCode);
                        if (wait > delay) delay = wait.Value;
                    }
                    catch (Exception ex) when (!ct.IsCancellationRequested && attempt < 2 &&
                        !sequential && (ex is HttpRequestException { StatusCode: null } or IOException or OperationCanceledException))
                    { /* Nothing from this block has reached mpv. Retry the exact offset. */ }
                    finally { if (!sequential) slots.Release(); }
                    await Task.Delay(delay, ct);
                    if (renew) await Renew(id, info, ct);
                }
                Failure = "";
                if (!sent)
                {
                    string status = requested == null ? "200 OK" : "206 Partial Content";
                    var cr = requested == null ? "" : $"Content-Range: bytes {position}-{last}/{length}\r\n";
                    var header = $"HTTP/1.1 {status}\r\nConnection: close\r\nAccept-Ranges: bytes\r\n{cr}Content-Length: {last-position+1}\r\nContent-Type: application/octet-stream\r\n\r\n";
                    await output.WriteAsync(Encoding.ASCII.GetBytes(header), ct);
                    sent = true;
                    if (head) return;
                }
                await output.WriteAsync(buffer.AsMemory(0, count), ct);
                position += count;
            }
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            if (sent && ex is IOException && ex is not EndOfStreamException) return; // mpv closed the local socket on seek
            Failure = ex switch
            {
                HttpRequestException { StatusCode: HttpStatusCode.TooManyRequests } => "115 限流，请稍后重试",
                HttpRequestException { StatusCode: { } code } => "HTTP " + (int)code,
                OperationCanceledException => "分段读取超时",
                InvalidDataException => "播放源或范围已变化",
                _ => "读取失败"
            };
            Paths.Log("mosaic relay " + Failure);
            if (!sent) await output.WriteAsync("HTTP/1.1 502 Bad Gateway\r\nConnection: close\r\n\r\n"u8.ToArray(), ct);
        }
        finally { ArrayPool<byte>.Shared.Return(buffer); }
    }
}
