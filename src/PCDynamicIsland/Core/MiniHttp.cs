using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace PCDynamicIsland.Core;

public sealed record HttpRequestLite(string Method, string Path, IReadOnlyDictionary<string, string> Headers, string Body);

/// <summary>
/// Very small HTTP/1.1 request reader / response writer for the loopback Brave bridge (one request per connection, no keep-alive).
/// Limits: header block 8 KB, body 64 KB. Not a general web server.
/// </summary>
public static class MiniHttp
{
    public const int MaxHeaderBytes = 8192, MaxBodyBytes = 65536;

    public static async Task<HttpRequestLite?> ReadRequestAsync(Stream s, CancellationToken ct)
    {
        var head = new MemoryStream();
        var one = new byte[1];
        int matched = 0;                                   // matches of \r\n\r\n
        while (head.Length < MaxHeaderBytes)
        {
            int n = await s.ReadAsync(one.AsMemory(0, 1), ct);
            if (n == 0) return null;
            head.WriteByte(one[0]);
            byte b = one[0];
            matched = (matched, b) switch { (0, 13) => 1, (1, 10) => 2, (2, 13) => 3, (3, 10) => 4, (_, 13) => 1, _ => 0 };
            if (matched == 4) break;
        }
        if (matched != 4) return null;

        var lines = Encoding.ASCII.GetString(head.ToArray()).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length == 0) return null;
        var first = lines[0].Split(' ');
        if (first.Length < 3 || !first[2].StartsWith("HTTP/1.", StringComparison.Ordinal)) return null;
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 1; i < lines.Length; i++)
        {
            int c = lines[i].IndexOf(':');
            if (c > 0) headers[lines[i][..c].Trim()] = lines[i][(c + 1)..].Trim();
        }
        int len = 0;
        if (headers.TryGetValue("Content-Length", out var cl) && (!int.TryParse(cl, out len) || len < 0 || len > MaxBodyBytes)) return null;
        string body = "";
        if (len > 0)
        {
            var buf = new byte[len];
            int read = 0;
            while (read < len)
            {
                int n = await s.ReadAsync(buf.AsMemory(read, len - read), ct);
                if (n == 0) return null;
                read += n;
            }
            body = Encoding.UTF8.GetString(buf);
        }
        string path = first[1];
        int q = path.IndexOf('?');
        if (q >= 0) path = path[..q];
        return new HttpRequestLite(first[0].ToUpperInvariant(), path, headers, body);
    }

    public static async Task WriteResponseAsync(Stream s, int status, string body, CancellationToken ct, string contentType = "application/json")
    {
        string reason = status switch { 200 => "OK", 204 => "No Content", 400 => "Bad Request", 401 => "Unauthorized", 403 => "Forbidden", 404 => "Not Found", 405 => "Method Not Allowed", _ => "Error" };
        var bytes = Encoding.UTF8.GetBytes(body);
        // No Access-Control-Allow-Origin header on purpose: web pages must not be able to read bridge responses.
        string head = $"HTTP/1.1 {status} {reason}\r\nContent-Type: {contentType}; charset=utf-8\r\nContent-Length: {bytes.Length}\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n";
        await s.WriteAsync(Encoding.ASCII.GetBytes(head), ct);
        if (bytes.Length > 0) await s.WriteAsync(bytes, ct);
        await s.FlushAsync(ct);
    }
}
