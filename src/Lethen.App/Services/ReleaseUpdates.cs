using System.IO;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace Lethen.App.Services;

internal sealed record ReleaseNotice(Version Version,string PageUrl,string Notes);
internal sealed class ReleaseRateLimitException(DateTimeOffset? retryAt)
    : HttpRequestException("GitHub temporarily limited release checks")
{
    internal DateTimeOffset? RetryAt {get;}=retryAt;
}

internal static class ReleaseUpdates
{
    internal static Version InstalledVersion=>Version.Parse(typeof(App).Assembly.GetName().Version!.ToString(3));
    private static readonly HttpClient Client=new(){Timeout=TimeSpan.FromSeconds(12)};
    internal static ReleaseNotice? Read(JsonElement release,Version installed)
    {
        if(release.ValueKind!=JsonValueKind.Object||!release.TryGetProperty("draft",out var draft)||draft.ValueKind!=JsonValueKind.False||
            !release.TryGetProperty("prerelease",out var preview)||preview.ValueKind is not (JsonValueKind.True or JsonValueKind.False)||
            !release.TryGetProperty("tag_name",out var name)||name.ValueKind!=JsonValueKind.String)return null;
        string tag=name.GetString()!;string number=tag.StartsWith('v')?tag[1..]:tag;
        if(!Version.TryParse(number,out var version)||version.Build<0||version.Revision>=0||version.ToString()!=number||version<=installed)return null;
        string zip=$"Lethen-{version}-portable-win-x64.zip";
        if(!release.TryGetProperty("assets",out var assets)||assets.ValueKind!=JsonValueKind.Array||!assets.EnumerateArray().Any(a=>a.ValueKind==JsonValueKind.Object&&a.TryGetProperty("name",out var n)&&n.ValueKind==JsonValueKind.String&&n.GetString()==zip))return null;
        string notes=release.TryGetProperty("body",out var body)&&body.ValueKind==JsonValueKind.String?body.GetString()??"":"";
        notes=notes[..Math.Min(notes.Length,4000)];
        notes=string.Join("\n",notes.ReplaceLineEndings("\n").Split('\n').Take(30));
        return new(version,$"https://github.com/DmitryHorizon/Lethen/releases/tag/{tag}",notes);
    }
    internal static ReleaseNotice? ReadList(JsonElement root,Version installed)
    {
        if(root.ValueKind!=JsonValueKind.Array)throw new InvalidDataException("Invalid release response");
        return root.EnumerateArray().Select(item=>Read(item,installed)).Where(item=>item is not null).OrderByDescending(item=>item!.Version).FirstOrDefault();
    }
    internal static async Task<ReleaseNotice?> FetchAsync(Version installed,CancellationToken cancellation,HttpClient? client=null,TimeProvider? clock=null)
    {
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancellation);timeout.CancelAfter(TimeSpan.FromSeconds(12));var token=timeout.Token;
        using var request=new HttpRequestMessage(HttpMethod.Get,"https://api.github.com/repos/DmitryHorizon/Lethen/releases?per_page=20");
        request.Headers.UserAgent.ParseAdd($"Lethen/{installed}");request.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var response=await (client??Client).SendAsync(request,HttpCompletionOption.ResponseHeadersRead,token).ConfigureAwait(false);
        if(response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
        {
            var rateLimit=await GetRateLimitAsync(response,(clock??TimeProvider.System).GetUtcNow(),token).ConfigureAwait(false);
            if(rateLimit is not null)throw rateLimit;
        }
        response.EnsureSuccessStatusCode();
        const int limit=1024*1024;if(response.Content.Headers.ContentLength>limit)throw new InvalidDataException("Release response too large");
        using var stream=await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);using var buffer=new MemoryStream();byte[] block=new byte[8192];
        while(true){int count=await stream.ReadAsync(block,token).ConfigureAwait(false);if(count==0)break;if(buffer.Length+count>limit)throw new InvalidDataException("Release response too large");buffer.Write(block,0,count);}
        using var json=JsonDocument.Parse(buffer.ToArray(),new JsonDocumentOptions{MaxDepth=32});return ReadList(json.RootElement,installed);
    }

    private static async Task<ReleaseRateLimitException?> GetRateLimitAsync(HttpResponseMessage response,DateTimeOffset now,CancellationToken token)
    {
        var retry=response.Headers.RetryAfter;
        DateTimeOffset? retryAt=retry?.Date;
        if(retry?.Delta is {} delay&&delay<=DateTimeOffset.MaxValue-now)retryAt=now+delay;
        bool exhausted=response.Headers.TryGetValues("x-ratelimit-remaining",out var remaining)&&remaining.FirstOrDefault()?.Trim()=="0";
        if(exhausted&&response.Headers.TryGetValues("x-ratelimit-reset",out var values)&&
            long.TryParse(values.FirstOrDefault(),NumberStyles.None,CultureInfo.InvariantCulture,out long unix)&&
            unix<=DateTimeOffset.MaxValue.ToUnixTimeSeconds())
        {
            var reset=DateTimeOffset.FromUnixTimeSeconds(unix);
            if(retryAt is null||reset>retryAt)retryAt=reset;
        }
        if(response.StatusCode==HttpStatusCode.TooManyRequests||exhausted||retry is not null)return new(retryAt);

        // A plain 403 can also mean forbidden access. Only examine a small error body for GitHub's rate-limit message.
        using var stream=await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        byte[] bytes=new byte[4096];
        int length=await stream.ReadAtLeastAsync(bytes,bytes.Length,false,token).ConfigureAwait(false);
        string message=Encoding.UTF8.GetString(bytes,0,length);
        return message.Contains("rate limit",StringComparison.OrdinalIgnoreCase)?new(retryAt):null;
    }
}
