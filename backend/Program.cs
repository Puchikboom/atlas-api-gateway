using StackExchange.Redis;
using System.Net;
using System.Text.Json;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseUrls("http://127.0.0.1:5090");
var redisConfig = builder.Configuration["Redis"] ?? "127.0.0.1:6379";
var upstreamConfig = builder.Configuration["Upstream"] ?? "http://127.0.0.1:5091/";
if (!Uri.TryCreate(upstreamConfig, UriKind.Absolute, out var upstream) ||
    upstream.Scheme != "http" || !upstream.IsLoopback || upstream.UserInfo.Length != 0 ||
    upstream.AbsolutePath != "/" || upstream.Query.Length != 0 || upstream.Fragment.Length != 0)
    throw new InvalidOperationException("The demo upstream must be a loopback HTTP origin.");
builder.Services.AddSingleton<IConnectionMultiplexer>(_ => { var options = ConfigurationOptions.Parse(redisConfig); options.AbortOnConnectFail = false; return ConnectionMultiplexer.Connect(options); });
builder.Services.AddHttpClient("catalog", client =>
{
    client.BaseAddress = upstream;
    client.Timeout = TimeSpan.FromSeconds(3);
    client.MaxResponseContentBufferSize = 1_048_576;
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });

var app = builder.Build();
const int maxRequests = 5;
const int windowMs = 10000;
const string script = """
local count = redis.call('INCR', KEYS[1])
if count == 1 then redis.call('PEXPIRE', KEYS[1], ARGV[1]) end
local ttl = redis.call('PTTL', KEYS[1])
return {count, ttl}
""";
app.MapGet("/health", () => Results.Ok(new { status="ok", scope="process" }));
app.MapGet("/api/catalog", async (HttpContext context, IConnectionMultiplexer redis, IHttpClientFactory factory, CancellationToken token) =>
{
    // Global demo bucket across gateway instances; no spoofable client identity.
    try
    {
        var db = redis.GetDatabase();
        var reply = (RedisResult[])(await db.ScriptEvaluateAsync(script, new RedisKey[]{"atlas:catalog:fixed-window:v1"}, new RedisValue[]{windowMs}))!;
        var count=(long)reply[0]; var ttl=(long)reply[1];
        context.Response.Headers["X-RateLimit-Limit"]=maxRequests.ToString();
        context.Response.Headers["X-RateLimit-Remaining"]=Math.Max(0,maxRequests-count).ToString();
        if (count>maxRequests)
        {
            context.Response.Headers.RetryAfter=Math.Max(1,(int)Math.Ceiling(ttl/1000d)).ToString();
            return Results.Json(new { error="Rate limit exceeded" },statusCode:429);
        }
    }
    catch (RedisException) { return Results.Json(new { error="Rate limiter unavailable" },statusCode:503); }

    try
    {
        var client=factory.CreateClient("catalog");
        using var response=await client.GetAsync("catalog", token);
        if (response.StatusCode!=HttpStatusCode.OK) return Results.Json(new { error="Upstream failed" },statusCode:502);
        if (response.Content.Headers.ContentType?.MediaType!="application/json")
            return Results.Json(new {error="Invalid upstream content type"},statusCode:502);
        using var document=JsonDocument.Parse(await response.Content.ReadAsStringAsync(token));
        if (document.RootElement.ValueKind != JsonValueKind.Object || !document.RootElement.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array || items.EnumerateArray().Any(item => item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.Number || !id.TryGetInt32(out _) || !item.TryGetProperty("name", out var name) || name.ValueKind != JsonValueKind.String))
            return Results.Json(new {error="Invalid upstream schema"},statusCode:502);
        return Results.Json(document.RootElement.Clone());
    }
    catch (HttpRequestException) { return Results.Json(new {error="Upstream unavailable"},statusCode:502); }
    catch (JsonException) { return Results.Json(new {error="Invalid upstream JSON"},statusCode:502); }
    catch (OperationCanceledException) when (!token.IsCancellationRequested) { return Results.Json(new {error="Upstream timeout"},statusCode:504); }
});
app.Run();
