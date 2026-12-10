using System.Text.Json;
using System.Text.Json.Nodes;
using ModelAtlas.Core;

namespace ModelAtlas.Web;
public static class Mcp
{
    static object Schema(object properties, string[] required) => new
    {
        type = "object",
        properties,
        required
    };
    public static async Task<IResult> Handle(HttpContext c, Repository repo)
    {
        var message = await c.Request.ReadFromJsonAsync<JsonObject>() ?? throw new Fault("Missing request.");
        var method = message["method"]?.ToString();
        var args = message["params"] as JsonObject;
        var tool = args?["name"]?.ToString();
        bool write = method == "tools/call" && tool == "change_model";
        var s = Endpoints.ApiSession(c, repo, null, "latest", write, write ? "write" : "read", true);
        if (method == "notifications/initialized")
            return Results.Accepted();
        object? result;
        try
        {
            switch (method)
            {
                case "initialize":
                    result = new
                    {
                        protocolVersion = "2025-03-26",
                        capabilities = new
                        {
                            tools = new
                            {
                            }
                        },
                        serverInfo = new
                        {
                            name = "ModelAtlas",
                            version = "1.0"
                        }
                    };
                    break;
                case "ping":
                    result = new
                    {
                    };
                    break;
                case "tools/list":
                    result = new
                    {
                        tools = new object[]
                        {
                            new
                            {
                                name = "read_model",
                                description = "List resources in the authorized landscape.",
                                inputSchema = Schema(new { resource = new { type = "string" } }, ["resource"])
                            },
                            new
                            {
                                name = "change_model",
                                description = "Apply an authorized object, connection, diagram or decision command.",
                                inputSchema = Schema(new { action = new { type = "string" }, id = new { type = "string" }, fields = new { type = "object", additionalProperties = new { type = "string" } } }, ["action", "fields"])
                            }
                        }
                    };
                    break;
                case "tools/call":
                {
                    var a = args?["arguments"] as JsonObject ?? new();
                    object data;
                    if (tool == "read_model")
                        data = repo.Read(db =>
                        {
                            var(o, _, _, g) = Repository.Resolve(db, s);
                            var resource = a["resource"]?.ToString() ?? "objects";
                            return resource == "teams" ? o.Teams.Select(t => new { t.Id, t.Name }).ToArray() : Endpoints.Resource(g, resource);
                        });
                    else if (tool == "change_model")
                    {
                        var cmd = a.Deserialize<Command>(Data.Json) ?? throw new Fault("Invalid command.");
                        // MCP and REST reject the same null/missing command members before executing changes.
                        cmd.Validate();
                        Data.Check(cmd.Action is "object" or "connection" or "diagram" or "place" or "move" or "decision", "Unsupported MCP operation.");
                        data = repo.Execute(s, cmd);
                    }
                    else
                        throw new Fault("Unknown tool.");
                    result = new
                    {
                        content = new[]
                        {
                            new
                            {
                                type = "text",
                                text = JsonSerializer.Serialize(data, Data.Json)
                            }
                        }
                    };
                    break;
                }

                default:
                    throw new Fault("Method not found.");
            }
        }
        catch (Exception e) when (e is Fault or JsonException)
        {
            // Deserializer diagnostics contain implementation details; return a stable protocol input error.
            return Results.Json(new { jsonrpc = "2.0", id = message["id"], error = new { code = -32602, message = e is Fault ? e.Message : "Invalid command arguments." } });
        }

        return Results.Json(new { jsonrpc = "2.0", id = message["id"], result });
    }
}
