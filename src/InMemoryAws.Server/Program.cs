using InMemoryAws;
using InMemoryAws.Server;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

var builder = WebApplication.CreateSlimBuilder(args);

builder.Logging.SetMinimumLevel(LogLevel.Warning);

var port = builder.Configuration.GetValue("port", 5050);
var region = builder.Configuration.GetValue("region", "us-east-1")!;
var accountId = builder.Configuration.GetValue("account-id", "000000000000")!;
var enforcement = builder.Configuration.GetValue("iam-enforcement", "off")!;
if (!Enum.TryParse<IamEnforcement>(enforcement, ignoreCase: true, out var iamEnforcement) || !Enum.IsDefined(iamEnforcement))
{
    Console.Error.WriteLine($"--iam-enforcement must be off, audit or strict, not '{enforcement}'.");
    return 1;
}

builder.WebHost.UseUrls($"http://*:{port}");

// AWS reads header bytes as ISO-8859-1 (a SigV4 signature covers them as sent), and answers a header
// it stored that way with the same bytes; so each header character is one byte, both ways.
builder.WebHost.ConfigureKestrel(options =>
{
    options.RequestHeaderEncodingSelector = _ => System.Text.Encoding.Latin1;
    options.ResponseHeaderEncodingSelector = _ => System.Text.Encoding.Latin1;
});
builder.Services.Configure<HostOptions>(options => options.ShutdownTimeout = TimeSpan.Zero);

var registry = new CloudRegistry(accountId, region, new Uri($"http://localhost:{port}"), iamEnforcement);

var app = builder.Build();

// Dashboard UI
app.MapGet("/_ui", Dashboard.ServeHtml);
app.MapGet("/_ui/dashboard.css", Dashboard.ServeCss);
app.MapGet("/_ui/dashboard.js", Dashboard.ServeJs);

// Dashboard API
app.MapGet("/_ui/api/state", (HttpContext ctx) =>
{
    var account = ctx.Request.Query["account"].FirstOrDefault();
    var viewedRegion = ctx.Request.Query["region"].FirstOrDefault();
    return DashboardApi.GetState(registry, account, viewedRegion);
});
app.MapGet("/_ui/api/state/stream", (HttpContext ctx, CancellationToken ct) =>
{
    var account = ctx.Request.Query["account"].FirstOrDefault();
    var viewedRegion = ctx.Request.Query["region"].FirstOrDefault();
    return DashboardApi.StreamState(registry, account, viewedRegion, ct);
});
app.MapGet("/_ui/api/queues/{name}/messages", (HttpContext ctx, string name) =>
{
    var account = ctx.Request.Query["account"].FirstOrDefault();
    var viewedRegion = ctx.Request.Query["region"].FirstOrDefault();
    return DashboardApi.GetQueueMessages(registry, account, viewedRegion, name);
});
app.MapDelete("/_ui/api/queues/{name}/messages/{messageId}", (HttpContext ctx, string name, string messageId) =>
{
    var account = ctx.Request.Query["account"].FirstOrDefault();
    var viewedRegion = ctx.Request.Query["region"].FirstOrDefault();
    return DashboardApi.DeleteMessage(registry, account, viewedRegion, name, messageId);
});
app.MapPost("/_ui/api/topics/{name}/publish", (HttpContext ctx, string name) =>
{
    var account = ctx.Request.Query["account"].FirstOrDefault();
    var viewedRegion = ctx.Request.Query["region"].FirstOrDefault();
    return DashboardApi.PublishToTopic(registry, account, viewedRegion, name, ctx);
});
app.MapPost("/_ui/api/queues/{name}/redrive", (HttpContext ctx, string name) =>
{
    var account = ctx.Request.Query["account"].FirstOrDefault();
    var viewedRegion = ctx.Request.Query["region"].FirstOrDefault();
    return DashboardApi.StartRedrive(registry, account, viewedRegion, name);
});
app.MapPost("/_ui/api/move-tasks/{taskHandle}/cancel", (HttpContext ctx, string taskHandle) =>
{
    var account = ctx.Request.Query["account"].FirstOrDefault();
    var viewedRegion = ctx.Request.Query["region"].FirstOrDefault();
    return DashboardApi.CancelRedrive(registry, account, viewedRegion, taskHandle);
});

app.MapGet("/_ui/api/iam-audit", (HttpContext ctx) => DashboardApi.GetIamAudit(registry, ctx.Request.Query["account"].FirstOrDefault()));
app.MapDelete("/_ui/api/iam-audit", (HttpContext ctx) => DashboardApi.ClearIamAudit(registry, ctx.Request.Query["account"].FirstOrDefault()));

// Fallback: all other requests go to the AWS bridge middleware. The pattern takes paths that look
// like files too (the default fallback doesn't), such as an SNS SigningCertURL's .pem.
var middleware = new AwsBridgeMiddleware(registry);
app.MapFallback("{*path}", middleware.InvokeAsync);

Console.WriteLine($"InMemoryAws server listening on http://localhost:{port}");
Console.WriteLine($"  Region:     {region} (requests signed for another region are served from that region)");
Console.WriteLine($"  AccountId:  {accountId}");
Console.WriteLine($"  IAM:        {iamEnforcement}");
Console.WriteLine($"  Dashboard:  http://localhost:{port}/_ui");
Console.WriteLine($"  Multi-account support enabled (12-digit access key = account ID)");

app.Run();
return 0;
