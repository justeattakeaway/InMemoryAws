using System.Net;
using System.Net.Sockets;
using Amazon.DynamoDBv2;
using Amazon.EventBridge;
using Amazon.EventBridge.Model;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.SQS;
using Amazon.SecurityToken;
using Amazon.SecurityToken.Model;
using Amazon.SimpleNotificationService;
using InMemoryAws.Server;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;
using Shouldly;

namespace InMemoryAws.Tests.Server;

/// <summary>IAM and STS over HTTP, where the credentials a request is signed with also pick the account it is for.</summary>
public sealed class IamServerTests : IAsyncDisposable
{
    private const string Account = "111122223333";

    private WebApplication? _app;
    private string _url = string.Empty;

    [Before(Test)]
    public async Task Setup()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        _url = $"http://localhost:{port}";

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = ["--hostBuilder:reloadConfigOnChange=false"] });
        builder.WebHost.ConfigureKestrel(options => options.ListenLocalhost(port));
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        _app = builder.Build();
        _app.Map("{**path}", new AwsBridgeMiddleware(new CloudRegistry("000000000000", "us-east-1", new Uri(_url), IamEnforcement.Strict)).InvokeAsync);
        await _app.StartAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (_app is not null)
        {
            await _app.DisposeAsync();
        }
    }

    [Test]
    public async Task AnIssuedKeyIsItsUserInTheAccountThatIssuedIt()
    {
        using var root = Iam(new BasicAWSCredentials(Account, "any"));
        await root.CreateUserAsync(new CreateUserRequest("alice"));
        await root.AttachUserPolicyAsync(new AttachUserPolicyRequest { UserName = "alice", PolicyArn = "arn:aws:iam::aws:policy/AdministratorAccess" });
        var key = (await root.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = "alice" })).AccessKey;
        var alice = new BasicAWSCredentials(key.AccessKeyId, key.SecretAccessKey);
        using var sts = Sts(alice);
        using var sqs = new AmazonSQSClient(alice, new AmazonSQSConfig { ServiceURL = _url, MaxErrorRetry = 0 });

        var identity = await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest());
        using var session = Sts((await sts.GetSessionTokenAsync()).Credentials);

        identity.Arn.ShouldBe($"arn:aws:iam::{Account}:user/alice");
        (await session.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account.ShouldBe(Account);
        (await sqs.CreateQueueAsync("orders")).QueueUrl.ShouldBe($"{_url}/{Account}/orders");
    }

    [Test]
    public async Task EveryServiceHoldsAnIssuedKeyToItsPolicies()
    {
        var account = new BasicAWSCredentials(Account, "any");
        using var root = Iam(account);
        using var rootSqs = new AmazonSQSClient(account, new AmazonSQSConfig { ServiceURL = _url, MaxErrorRetry = 0 });
        var url = (await rootSqs.CreateQueueAsync("orders")).QueueUrl;
        await root.CreateUserAsync(new CreateUserRequest("alice"));
        await root.PutUserPolicyAsync(new PutUserPolicyRequest("alice", "send",
            """{"Version":"2012-10-17","Statement":[{"Effect":"Allow","Action":"sqs:SendMessage","Resource":"*"}]}"""));
        var key = (await root.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = "alice" })).AccessKey;
        var alice = new BasicAWSCredentials(key.AccessKeyId, key.SecretAccessKey);
        using var sqs = new AmazonSQSClient(alice, new AmazonSQSConfig { ServiceURL = _url, MaxErrorRetry = 0 });
        using var sns = new AmazonSimpleNotificationServiceClient(alice, new AmazonSimpleNotificationServiceConfig { ServiceURL = _url, MaxErrorRetry = 0 });
        using var events = new AmazonEventBridgeClient(alice, new AmazonEventBridgeConfig { ServiceURL = _url, MaxErrorRetry = 0 });
        using var dynamo = new AmazonDynamoDBClient(alice, new AmazonDynamoDBConfig { ServiceURL = _url, MaxErrorRetry = 0 });
        using var s3 = new AmazonS3Client(alice, new AmazonS3Config { ServiceURL = _url, ForcePathStyle = true, MaxErrorRetry = 0 });

        await sqs.SendMessageAsync(url, "hello");

        var refused = new AmazonServiceException[]
        {
            await Should.ThrowAsync<AmazonSQSException>(() => sqs.ReceiveMessageAsync(url)),
            await Should.ThrowAsync<AmazonSimpleNotificationServiceException>(() => sns.ListTopicsAsync()),
            await Should.ThrowAsync<AmazonEventBridgeException>(() => events.ListRulesAsync(new ListRulesRequest())),
            await Should.ThrowAsync<AmazonDynamoDBException>(() => dynamo.ListTablesAsync()),
            await Should.ThrowAsync<AmazonS3Exception>(() => s3.ListBucketsAsync()),
        };
        refused.Select(error => error.ErrorCode).ShouldBe(
            ["AccessDenied", "AuthorizationError", "AccessDeniedException", "AccessDeniedException", "AccessDenied"]);
    }

    [Test]
    public async Task AnAccountDoesNotSeeAnothersUsers()
    {
        using var one = Iam(new BasicAWSCredentials(Account, "any"));
        using var other = Iam(new BasicAWSCredentials("444455556666", "any"));

        await one.CreateUserAsync(new CreateUserRequest("alice"));

        await Should.ThrowAsync<NoSuchEntityException>(() => other.GetUserAsync(new GetUserRequest { UserName = "alice" }));
    }

    [Test]
    public async Task AnUnsignedRequestIsToldApartByItsVersion()
    {
        using var http = new HttpClient();
        using var form = new FormUrlEncodedContent(new Dictionary<string, string> { ["Action"] = "GetCallerIdentity", ["Version"] = "2011-06-15" });

        using var response = await http.PostAsync(new Uri(_url), form);

        (await response.Content.ReadAsStringAsync()).ShouldContain("<Arn>arn:aws:iam::000000000000:root</Arn>");
        response.Content.Headers.ContentType!.MediaType.ShouldBe("text/xml");
        response.Content.Headers.ContentLength.ShouldNotBeNull();
    }

    private AmazonIdentityManagementServiceClient Iam(AWSCredentials credentials) =>
        new(credentials, new AmazonIdentityManagementServiceConfig { ServiceURL = _url, MaxErrorRetry = 0 });

    private AmazonSecurityTokenServiceClient Sts(AWSCredentials credentials) =>
        new(credentials, new AmazonSecurityTokenServiceConfig { ServiceURL = _url, MaxErrorRetry = 0 });
}
