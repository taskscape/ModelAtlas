using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace ModelAtlas.Core;
public static class AiDescriptions
{
    public static async Task<string> Generate(IConfiguration c, IHttpClientFactory factory, Account user, Graph graph, string[] ids, string mode = "detailed", CancellationToken cancel = default)
    {
        Data.Check(user.Ai, "Enable AI in personal preferences first.", 403);
        Data.Check(Uri.TryCreate(c["AiEndpoint"], UriKind.Absolute, out var endpoint), "Configure the AI provider endpoint first.", 503);
        var objects = ids.Distinct().Select(graph.Objects.Find).Select(o => new { o.Name, o.Type, o.Summary, o.Description }).ToArray();
        var edges = graph.Connections.Where(e => ids.Contains(e.From) || ids.Contains(e.To)).Select(e => new { sender = graph.Label(e.From), receiver = graph.Label(e.To), e.Name });
        var request = new
        {
            model = c["AiModel"] ?? "gpt-4.1-mini",
            messages = new[]
            {
                new
                {
                    role = "system",
                    content = mode == "display" ? "Write one short architecture label." : mode == "summary" ? "Summarize the selected architecture and its relationships." : "Write an accurate detailed architecture description based only on the supplied data."
                },
                new
                {
                    role = "user",
                    content = JsonSerializer.Serialize(new { objects, edges })
                }
            }
        };
        using var req = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = JsonContent.Create(request)
        };
        if (!string.IsNullOrEmpty(c["AiKey"]))
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", c["AiKey"]);
        using var response = await factory.CreateClient("outbound").SendAsync(req, cancel);
        Data.Check(response.IsSuccessStatusCode, "AI provider returned an error.", 502);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancel));
        return body.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString() ?? "";
    }
}
