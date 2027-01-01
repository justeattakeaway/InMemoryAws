using System.Net;
using System.Net.Sockets;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SimpleNotificationService;
using Amazon.SimpleNotificationService.Model;
using Amazon.SQS;
using InMemoryAws.Server;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;
using Shouldly;

namespace InMemoryAws.Tests.Server;

/// <summary>
/// A request signed for one account that names a topic of another. The server's accounts are isolated but for a publish
/// that the topic's policy allows.
/// </summary>
public sealed class CrossAccountTests : IAsyncDisposable
{
    private const string Caller = "111111111111";
    private const string Owner = "222222222222";
    private const string Unknown = "333333333333";

    private WebApplication? _app;
    private CloudRegistry _registry = null!;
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
        _registry = new CloudRegistry("000000000000", "us-east-1", new Uri(_url), IamEnforcement.Strict);
        _app.Map("{**path}", new AwsBridgeMiddleware(_registry).InvokeAsync);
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
    public async Task ATopicThatAdmitsAnAccountDeliversWhatItPublishes()
    {
        var (topic, queue) = await ShareAsync(Allow($"arn:aws:iam::{Caller}:root"));
        using var sns = Sns(Root(Caller));

        await sns.PublishAsync(topic, "one");
        await sns.PublishAsync(new PublishRequest { TargetArn = topic, Message = "two" });
        var batch = await sns.PublishBatchAsync(new PublishBatchRequest { TopicArn = topic, PublishBatchRequestEntries = [new() { Id = "1", Message = "three" }] });

        batch.Successful.ShouldHaveSingleItem();
        (await ReceiveAsync(queue)).ShouldBe(["one", "three", "two"]);
    }

    [Test]
    public async Task AUserActsWithItsOwnAccountsPolicies()
    {
        var (topic, queue) = await ShareAsync(Allow($"arn:aws:iam::{Caller}:root"));
        using var iam = new AmazonIdentityManagementServiceClient(Root(Caller), new AmazonIdentityManagementServiceConfig { ServiceURL = _url, MaxErrorRetry = 0 });
        await iam.CreateUserAsync(new CreateUserRequest("alice"));
        var key = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = "alice" })).AccessKey;
        using var alice = Sns(new BasicAWSCredentials(key.AccessKeyId, key.SecretAccessKey));

        var refused = await Should.ThrowAsync<AuthorizationErrorException>(() => alice.PublishAsync(topic, "refused"));
        await iam.PutUserPolicyAsync(new PutUserPolicyRequest("alice", "publish",
            $$"""{"Version":"2012-10-17","Statement":[{"Effect":"Allow","Action":"sns:Publish","Resource":"{{topic}}"}]}"""));
        await alice.PublishAsync(topic, "allowed");

        refused.Message.ShouldBe(
            $"User: arn:aws:iam::{Caller}:user/alice is not authorized to perform: SNS:Publish on resource: {topic} " +
            "because no identity-based policy allows the SNS:Publish action");
        (await ReceiveAsync(queue)).ShouldBe(["allowed"]);
    }

    [Test]
    public async Task ATopicAdmitsNoOtherAccountUnlessItsPolicySaysSo()
    {
        var (topic, queue) = await ShareAsync(policy: null);
        using var sns = Sns(Root(Caller));

        var refused = await Should.ThrowAsync<AuthorizationErrorException>(() => sns.PublishAsync(topic, "hi"));

        refused.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        refused.Message.ShouldBe(
            $"User: arn:aws:iam::{Caller}:root is not authorized to perform: SNS:Publish on resource: {topic} " +
            "because no resource-based policy allows the SNS:Publish action");
        (await ReceiveAsync(queue)).ShouldBeEmpty();
    }

    [Test]
    public async Task TheTopicsPolicySeesWhereTheRootUserCallsFrom()
    {
        var (topic, _) = await ShareAsync(Allow(Caller, """{"IpAddress":{"aws:SourceIp":"10.0.0.0/8"}}"""));
        using var sns = Sns(Root(Caller));
        await Should.ThrowAsync<AuthorizationErrorException>(() => sns.PublishAsync(topic, "hi"));

        using var owner = Sns(Root(Owner));
        await owner.SetTopicAttributesAsync(topic, "Policy", Allow(Caller, """{"IpAddress":{"aws:SourceIp":["127.0.0.0/8","::1/128"]}}"""));

        await sns.PublishAsync(topic, "hi");
    }

    [Test]
    public async Task TheCallersAccountKeepsTheRecordOfAPublish()
    {
        var (topic, _) = await ShareAsync(policy: null);
        using var sns = Sns(Root(Caller));

        await Should.ThrowAsync<AuthorizationErrorException>(() => sns.PublishAsync(topic, "hi"));

        var caller = _registry.GetOrCreate(Caller);
        var owner = _registry.GetOrCreate(Owner);
        var operation = caller.UsageTracker.Operations.ShouldHaveSingleItem();
        operation.Action.ShouldBe("Publish");
        operation.ResourceArn.ShouldBe(topic);
        operation.Principal.ShouldBe($"arn:aws:iam::{Caller}:root");
        operation.Authorization.ShouldBe(ApiAuthorization.Refused);
        caller.IamAudit.Entries.ShouldHaveSingleItem().Resource.ShouldBe(topic);
        owner.UsageTracker.Operations.ShouldNotContain(o => o.Action == "Publish");
        owner.IamAudit.Entries.ShouldBeEmpty();
    }

    [Test]
    public async Task AnAccountTheServerDoesNotHaveIsNotCreatedForBeingNamed()
    {
        using var sns = Sns(Root(Caller));
        await sns.CreateTopicAsync("shared");

        var refused = await Should.ThrowAsync<AmazonSimpleNotificationServiceException>(() => sns.PublishAsync($"arn:aws:sns:us-east-1:{Unknown}:shared", "hi"));

        refused.ErrorCode.ShouldBe("InvalidClientTokenId");
        refused.Message.ShouldBe("No account found for the given parameters");
        _registry.AccountIds.ShouldBe(["000000000000", Caller]);
    }

    [Test]
    public async Task ATopicTheOtherAccountDoesNotHaveIsNotFoundEvenIfTheCallerHasOneOfItsName()
    {
        await ShareAsync(Allow(Caller));
        using var sns = Sns(Root(Caller));
        await sns.CreateTopicAsync("mine");

        var refused = await Should.ThrowAsync<Amazon.SimpleNotificationService.Model.NotFoundException>(() => sns.PublishAsync($"arn:aws:sns:us-east-1:{Owner}:mine", "hi"));

        refused.Message.ShouldBe("Topic does not exist");
    }

    [Test]
    public async Task OnlyAPublishReachesAnotherAccount()
    {
        var (topic, _) = await ShareAsync("""{"Version":"2012-10-17","Statement":[{"Effect":"Allow","Principal":"*","Action":["sns:GetTopicAttributes","sns:SetTopicAttributes","sns:Subscribe","sns:DeleteTopic"],"Resource":"*"}]}""");
        using var sns = Sns(Root(Caller));

        foreach (var call in new Func<Task>[]
                 {
                     () => sns.GetTopicAttributesAsync(topic),
                     () => sns.SetTopicAttributesAsync(topic, "DisplayName", "theirs"),
                     () => sns.SubscribeAsync(topic, "sqs", $"arn:aws:sqs:us-east-1:{Caller}:q"),
                     () => sns.DeleteTopicAsync(topic),
                 })
        {
            (await Should.ThrowAsync<AmazonSimpleNotificationServiceException>(call)).ErrorCode.ShouldBe("InvalidClientTokenId");
        }

        using var owner = Sns(Root(Owner));
        (await owner.GetTopicAttributesAsync(topic)).Attributes["DisplayName"].ShouldBeEmpty();
    }

    /// <summary>Creates a topic in <see cref="Owner"/> with a queue subscribed to it.</summary>
    private async Task<(string Topic, string Queue)> ShareAsync(string? policy)
    {
        using var sns = Sns(Root(Owner));
        using var sqs = Sqs();
        var topic = (await sns.CreateTopicAsync("shared")).TopicArn;
        if (policy is not null)
        {
            await sns.SetTopicAttributesAsync(topic, "Policy", policy);
        }

        var queue = (await sqs.CreateQueueAsync(new Amazon.SQS.Model.CreateQueueRequest
        {
            QueueName = "inbox",
            Attributes = new() { ["Policy"] = """{"Version":"2012-10-17","Statement":[{"Effect":"Allow","Principal":{"Service":"sns.amazonaws.com"},"Action":"sqs:SendMessage","Resource":"*"}]}""" },
        })).QueueUrl;
        await sns.SubscribeAsync(new SubscribeRequest(topic, "sqs", $"arn:aws:sqs:us-east-1:{Owner}:inbox") { Attributes = new() { ["RawMessageDelivery"] = "true" } });
        return (topic, queue);
    }

    private async Task<string[]> ReceiveAsync(string queue)
    {
        using var sqs = Sqs();
        var received = await sqs.ReceiveMessageAsync(new Amazon.SQS.Model.ReceiveMessageRequest(queue) { MaxNumberOfMessages = 10 });
        return [.. (received.Messages ?? []).Select(message => message.Body).Order(StringComparer.Ordinal)];
    }

    private static string Allow(string principal, string condition = "{}") =>
        $$"""{"Version":"2012-10-17","Statement":[{"Effect":"Allow","Principal":{"AWS":"{{principal}}"},"Action":"sns:Publish","Resource":"arn:aws:sns:us-east-1:{{Owner}}:shared","Condition":{{condition}}}]}""";

    private static BasicAWSCredentials Root(string account) => new(account, "any");

    private AmazonSimpleNotificationServiceClient Sns(AWSCredentials credentials) =>
        new(credentials, new AmazonSimpleNotificationServiceConfig { ServiceURL = _url, MaxErrorRetry = 0 });

    private AmazonSQSClient Sqs() => new(Root(Owner), new AmazonSQSConfig { ServiceURL = _url, MaxErrorRetry = 0 });
}
