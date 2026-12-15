using System;
using System.Net.Http;
using System.Text;

/// <summary>
/// Tiny HTTP helper for RunState Bridge. Reference copy — real code lives in
/// DevBuildRunner / ATRunner. Soft-fails so a busy or missing lamp never blocks a build:
/// we simply skip status updates when we do not own the lamp.
/// </summary>
public sealed class RunStateClient
{
    public bool Enabled { get; set; } = true;
    public string BaseUrl { get; set; } = "http://127.0.0.1:5179";
    public int TimeoutMs { get; set; } = 1000;

    /// <summary>True after a successful <c>running</c> (204) until ok/fail/idle.</summary>
    public bool OwnsLamp { get; private set; }

    /// <summary>
    /// Claim the lamp. Never blocks the caller.
    /// On 409 we continue the build/run without sending further status.
    /// </summary>
    public void TryRunning(string source)
    {
        OwnsLamp = false;
        if (!Enabled) return;
        OwnsLamp = Post(source, "running") == 204;
    }

    public void ReportOk(string source) => Release(source, "ok");
    public void ReportFail(string source) => Release(source, "fail");
    public void ReportIdle(string source) => Release(source, "idle");

    void Release(string source, string state)
    {
        if (!OwnsLamp) return;
        Post(source, state);
        OwnsLamp = false;
    }

    int Post(string source, string state)
    {
        if (!Enabled) return 0;
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromMilliseconds(TimeoutMs) };
            var json = "{\"source\":\"" + source + "\",\"state\":\"" + state + "\"}";
            var body = new StringContent(json, Encoding.UTF8, "application/json");
            var res = http.PostAsync(BaseUrl.TrimEnd('/') + "/status", body).GetAwaiter().GetResult();
            int code = (int)res.StatusCode;
            if (code == 503) return 0;
            return code;
        }
        catch
        {
            return 0;
        }
    }
}
