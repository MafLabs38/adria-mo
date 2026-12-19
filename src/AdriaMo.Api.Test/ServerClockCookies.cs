using System.Collections.Concurrent;

namespace AdriaMo.Api.Test;

/// <summary>
/// The cookies of one test client, kept whatever their expiry date. Many tests run the back end on a simulated clock in the past, so the
/// expiry it writes is in the past of the real clock, and a <see cref="System.Net.CookieContainer"/> would drop the session at once. The
/// back end still checks the expiry of a session against its own clock; a cookie it clears (an empty value) is forgotten here.
/// </summary>
internal sealed class ServerClockCookies : DelegatingHandler
{
    private readonly ConcurrentDictionary<string, string> _cookies = new(StringComparer.Ordinal);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (!_cookies.IsEmpty && !request.Headers.Contains("Cookie"))
        {
            request.Headers.Add("Cookie", string.Join("; ", _cookies.Select(c => $"{c.Key}={c.Value}")));
        }

        var response = await base.SendAsync(request, cancellationToken);
        if (response.Headers.TryGetValues("Set-Cookie", out var setCookies))
        {
            foreach (var setCookie in setCookies)
            {
                var pair = setCookie.Split(';', 2)[0];
                var equals = pair.IndexOf('=', StringComparison.Ordinal);
                if (equals <= 0)
                {
                    continue;
                }

                var name = pair[..equals].Trim();
                var value = pair[(equals + 1)..].Trim();
                if (value.Length == 0)
                {
                    _cookies.TryRemove(name, out _);
                }
                else
                {
                    _cookies[name] = value;
                }
            }
        }

        return response;
    }
}
