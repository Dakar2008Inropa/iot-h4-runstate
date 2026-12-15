using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;

namespace RunState.Desk.Services;

/// <summary>Tiny HTTP client for RunState Bridge. Desk always sends source=manual.</summary>
public class BridgeApiClient
{
    HttpClient http = CreateClient(DeskPorts.ApiBaseUrl);

    static HttpClient CreateClient(string baseUrl) => new()
    {
        BaseAddress = new Uri(baseUrl),
        Timeout = TimeSpan.FromSeconds(2),
    };

    public void SetApiBaseUrl(string baseUrl)
    {
        var old = http;
        http = CreateClient(baseUrl);
        old.Dispose();
    }

    public Task<JsonElement> GetHealth() => http.GetFromJsonAsync<JsonElement>("/health");

    public Task<HttpResponseMessage> PostStatus(string state) =>
        http.PostAsJsonAsync("/status", new { source = "manual", state });

    public Task<HttpResponseMessage> Release() => http.PostAsync("/device/release", null);

    public Task<HttpResponseMessage> Attach() => http.PostAsync("/device/attach", null);

    public Task<HttpResponseMessage> SetPort(string port) =>
        http.PostAsJsonAsync("/device/port", new { port });
}
