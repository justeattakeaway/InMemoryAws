using System.Net;
using InMemoryAws.Server;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;

namespace InMemoryAws.Tests.Server;

/// <summary>The server, listening on a port of its own until it is disposed.</summary>
internal sealed class RunningServer : IAsyncDisposable
{
    private readonly WebApplication _app;

    private RunningServer(WebApplication app, CloudRegistry registry, string url)
    {
        _app = app;
        Registry = registry;
        Url = url;
    }

    public CloudRegistry Registry { get; }

    /// <summary>Where it listens, with no slash at the end.</summary>
    public string Url { get; }

    public static async Task<RunningServer> StartAsync(IamEnforcement enforcement = IamEnforcement.Audit)
    {
        // The default appsettings.json sources are registered with reloadOnChange:true, so every host starts two
        // FileSystemWatchers over the output directory, which dominates a run of many tests at once. They never read
        // configuration from disk, so the watchers are turned off.
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = ["--hostBuilder:reloadConfigOnChange=false"] });

        // The system picks the port as it is bound: one picked beforehand can be taken by another test's server meanwhile.
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        var app = builder.Build();
        AwsBridgeMiddleware? middleware = null;
        app.Map("{**path}", context => middleware!.InvokeAsync(context));
        await app.StartAsync();

        // The registry needs the URL, which is known only now. Nobody else knows it yet, so no request comes before this.
        var url = app.Urls.Single();
        var registry = new CloudRegistry("000000000000", "us-east-1", new Uri(url), enforcement);
        middleware = new AwsBridgeMiddleware(registry);
        return new RunningServer(app, registry, url);
    }

    public ValueTask DisposeAsync() => _app.DisposeAsync();
}
