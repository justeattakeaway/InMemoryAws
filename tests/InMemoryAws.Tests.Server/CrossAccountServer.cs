using System.Net;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SimpleNotificationService;
using Amazon.SQS;
using InMemoryAws.Server;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;

namespace InMemoryAws.Tests.Server;

/// <summary>A server with strict enforcement, and clients that act in each of its accounts.</summary>
public abstract class CrossAccountServer : IAsyncDisposable
{
    protected const string Caller = "111111111111";
    protected const string Owner = "222222222222";
    protected const string Unknown = "333333333333";

    private WebApplication? _app;

    private protected CloudRegistry Registry { get; private set; } = null!;

    private protected string Url { get; private set; } = string.Empty;

    [Before(Test)]
    public async Task Setup()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = ["--hostBuilder:reloadConfigOnChange=false"] });
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        _app = builder.Build();
        AwsBridgeMiddleware? middleware = null;
        _app.Map("{**path}", context => middleware!.InvokeAsync(context));
        await _app.StartAsync();

        // Only now is the port known: one picked beforehand could be taken by another test's server meanwhile.
        Url = _app.Urls.Single();
        Registry = new CloudRegistry("000000000000", "us-east-1", new Uri(Url), IamEnforcement.Strict);
        middleware = new AwsBridgeMiddleware(Registry);
    }

    public async ValueTask DisposeAsync()
    {
        if (_app is not null)
        {
            await _app.DisposeAsync();
        }

        GC.SuppressFinalize(this);
    }

    protected static BasicAWSCredentials Root(string account) => new(account, "any");

    protected AmazonSimpleNotificationServiceClient Sns(AWSCredentials credentials, string region = "us-east-1") =>
        new(credentials, new AmazonSimpleNotificationServiceConfig { ServiceURL = Url, AuthenticationRegion = region, MaxErrorRetry = 0 });

    protected AmazonSQSClient Sqs(string account = Owner, string region = "us-east-1") =>
        new(Root(account), new AmazonSQSConfig { ServiceURL = Url, AuthenticationRegion = region, MaxErrorRetry = 0 });

    /// <summary>Credentials of a new user of <see cref="Caller"/>, whose policy allows <paramref name="action"/> on everything, under the <paramref name="condition"/>.</summary>
    protected async Task<AWSCredentials> UserAsync(string name, string action, string condition = "{}")
    {
        using var iam = new AmazonIdentityManagementServiceClient(Root(Caller), new AmazonIdentityManagementServiceConfig { ServiceURL = Url, MaxErrorRetry = 0 });
        await iam.CreateUserAsync(new CreateUserRequest(name));
        await iam.PutUserPolicyAsync(new PutUserPolicyRequest(name, "inline",
            $$"""{"Version":"2012-10-17","Statement":[{"Effect":"Allow","Action":"{{action}}","Resource":"*","Condition":{{condition}} }]}"""));
        var key = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = name })).AccessKey;
        return new BasicAWSCredentials(key.AccessKeyId, key.SecretAccessKey);
    }
}
