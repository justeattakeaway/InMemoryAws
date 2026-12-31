using Amazon.DynamoDBv2;
using Amazon.EventBridge;
using Amazon.EventBridge.Model;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.SecurityToken;
using Amazon.SecurityToken.Model;
using Amazon.SimpleNotificationService;
using Amazon.SQS;
using Amazon.SQS.Model;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace InMemoryAws.Tests.Iam;

/// <summary>What each <see cref="IamEnforcement"/> level refuses, lets through and records.</summary>
public sealed class IamEnforcementTests
{
    private const string Account = "000000000000";
    private const string MadeUpRole = $"arn:aws:iam::{Account}:role/made-up";
    private const string OrdersArn = $"arn:aws:sqs:us-east-1:{Account}:orders";

    private static readonly BasicAWSCredentials Unknown = new("test", "test");

    [Test]
    public void ACloudOnlyAuditsUnlessTold()
    {
        var cloud = new InMemoryAwsCloud();

        cloud.IamEnforcement.ShouldBe(IamEnforcement.Audit);
        cloud.IamAudit.Entries.ShouldBeEmpty();
    }

    [Test]
    public async Task AUserIsNamedButNotHeldToItsPolicies()
    {
        var cloud = new InMemoryAwsCloud();
        var alice = await UserAsync(cloud, "alice");
        using var sts = cloud.CreateStsClient(alice);
        using var sqs = cloud.CreateSqsClient(alice);
        using var iam = cloud.CreateIamClient(alice);

        await sqs.CreateQueueAsync("orders");
        await iam.CreateUserAsync(new CreateUserRequest("bob"));

        (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Arn.ShouldBe($"arn:aws:iam::{Account}:user/alice");
    }

    [Test]
    [Arguments(IamEnforcement.Audit)]
    [Arguments(IamEnforcement.Strict)]
    public async Task AnExplicitDenyInAResourcePolicyIsAlwaysEnforced(IamEnforcement level)
    {
        var cloud = new InMemoryAwsCloud { IamEnforcement = level };
        using var root = cloud.CreateSqsClient();
        var url = await QueueAsync(cloud, "orders", Statement("Deny", """{"AWS":"*"}""", "sqs:SendMessage", OrdersArn));
        using var alice = cloud.CreateSqsClient(await UserAsync(cloud, "alice", """{"Version":"2012-10-17","Statement":[{"Effect":"Allow","Action":"*","Resource":"*"}]}"""));

        foreach (var client in new[] { root, alice })
        {
            (await Should.ThrowAsync<AmazonSQSException>(() => client.SendMessageAsync(url, "hello"))).ErrorCode.ShouldBe("AccessDenied");
        }

        cloud.IamAudit.Entries.ShouldBeEmpty();
    }

    [Test]
    [Arguments(IamEnforcement.Audit)]
    [Arguments(IamEnforcement.Strict)]
    public async Task IssuedCredentialsMustAlwaysBeRight(IamEnforcement level)
    {
        var cloud = new InMemoryAwsCloud { IamEnforcement = level };
        var alice = await UserAsync(cloud, "alice");
        using var forged = cloud.CreateSqsClient(new BasicAWSCredentials((await alice.GetCredentialsAsync()).AccessKey, "not-the-secret"));

        (await Should.ThrowAsync<AmazonSQSException>(() => forged.ListQueuesAsync(string.Empty))).ErrorCode.ShouldBe("SignatureDoesNotMatch");
    }

    [Test]
    public async Task AKeyTheCloudDidNotIssueIsTheRootUser()
    {
        var cloud = new InMemoryAwsCloud();
        await UserAsync(cloud, "alice");
        using var sts = cloud.CreateStsClient(Unknown);
        using var sqs = cloud.CreateSqsClient(Unknown);

        await sqs.CreateQueueAsync("orders");

        (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Arn.ShouldBe($"arn:aws:iam::{Account}:root");
    }

    [Test]
    public async Task StrictRefusesAKeyTheCloudDidNotIssueInEveryService()
    {
        var cloud = new InMemoryAwsCloud { IamEnforcement = IamEnforcement.Strict };
        using var sqs = cloud.CreateSqsClient(Unknown);
        using var sns = cloud.CreateSnsClient(Unknown);
        using var events = cloud.CreateEventBridgeClient(Unknown);
        using var dynamo = cloud.CreateDynamoDbClient(Unknown);
        using var streams = cloud.CreateDynamoDbStreamsClient(Unknown);
        using var s3 = cloud.CreateS3Client(Unknown);
        using var iam = cloud.CreateIamClient(Unknown);
        using var sts = cloud.CreateStsClient(Unknown);

        var refused = new AmazonServiceException[]
        {
            await Should.ThrowAsync<AmazonSQSException>(() => sqs.ListQueuesAsync(string.Empty)),
            await Should.ThrowAsync<AmazonSimpleNotificationServiceException>(() => sns.ListTopicsAsync()),
            await Should.ThrowAsync<AmazonEventBridgeException>(() => events.ListRulesAsync(new ListRulesRequest())),
            await Should.ThrowAsync<AmazonDynamoDBException>(() => dynamo.ListTablesAsync()),
            await Should.ThrowAsync<AmazonServiceException>(() => streams.ListStreamsAsync(new())),
            await Should.ThrowAsync<AmazonS3Exception>(() => s3.ListBucketsAsync()),
            await Should.ThrowAsync<AmazonIdentityManagementServiceException>(() => iam.ListUsersAsync()),
            await Should.ThrowAsync<AmazonSecurityTokenServiceException>(() => sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())),
        };

        refused.Select(error => error.ErrorCode).ShouldBe(
        [
            "InvalidClientTokenId", "InvalidClientTokenId", "UnrecognizedClientException", "UnrecognizedClientException", "UnrecognizedClientException",
            "InvalidAccessKeyId", "InvalidClientTokenId", "InvalidClientTokenId",
        ]);
    }

    [Test]
    public async Task StrictTakesClientsWithoutCredentialsAndTheAccountsOwnKeysAsTheRootUser()
    {
        var cloud = new InMemoryAwsCloud
        {
            IamEnforcement = IamEnforcement.Strict,
            SecretAccessKeys = new Dictionary<string, string> { ["mine"] = "secret" },
        };
        using var sqs = cloud.CreateSqsClient();
        using var sns = cloud.CreateSnsClient();
        using var events = cloud.CreateEventBridgeClient();
        using var dynamo = cloud.CreateDynamoDbClient();
        using var streams = cloud.CreateDynamoDbStreamsClient();
        using var s3 = cloud.CreateS3Client();
        using var iam = cloud.CreateIamClient();
        using var mine = cloud.CreateSqsClient(new BasicAWSCredentials("mine", "secret"));
        using var account = cloud.CreateSqsClient(new BasicAWSCredentials(Account, "any"));

        await sqs.ListQueuesAsync(string.Empty);
        await sns.ListTopicsAsync();
        await events.ListRulesAsync(new ListRulesRequest());
        await dynamo.ListTablesAsync();
        await streams.ListStreamsAsync(new());
        await s3.ListBucketsAsync();
        await iam.ListUsersAsync();
        await mine.ListQueuesAsync(string.Empty);
        await account.ListQueuesAsync(string.Empty);
    }

    [Test]
    [Arguments(IamEnforcement.Audit, true)]
    [Arguments(IamEnforcement.Strict, false)]
    public async Task AQueueWithoutAPolicyReceivesFromServicesUnlessStrict(IamEnforcement level, bool receives)
    {
        var cloud = new InMemoryAwsCloud { IamEnforcement = level };
        using var sqs = cloud.CreateSqsClient();
        var url = await QueueAsync(cloud, "orders");

        await PublishAsync(cloud);
        await PutEventAsync(cloud);

        ((await ReceiveAsync(sqs, url)).Count == 2).ShouldBe(receives);
        var entries = cloud.IamAudit.Entries;
        entries.Select(entry => entry.Principal).ShouldBe(["sns.amazonaws.com", "events.amazonaws.com"]);
        entries.ShouldAllBe(entry => entry.Action == "sqs:SendMessage" && entry.Resource == OrdersArn);
    }

    [Test]
    [Arguments(IamEnforcement.Audit)]
    [Arguments(IamEnforcement.Strict)]
    public async Task AQueueWhosePolicyAllowsTheServicesReceivesAndNothingIsRecorded(IamEnforcement level)
    {
        var cloud = new InMemoryAwsCloud { IamEnforcement = level };
        using var sqs = cloud.CreateSqsClient();
        var url = await QueueAsync(
            cloud, "orders", Statement("Allow", """{"Service":["sns.amazonaws.com","events.amazonaws.com"]}""", "sqs:SendMessage", OrdersArn));

        await PublishAsync(cloud);
        await PutEventAsync(cloud);

        (await ReceiveAsync(sqs, url)).Count.ShouldBe(2);
        cloud.IamAudit.Entries.ShouldBeEmpty();
    }

    [Test]
    [Arguments(IamEnforcement.Audit)]
    [Arguments(IamEnforcement.Strict)]
    public async Task OnlyStrictRefusesPrincipalsAndRolesThatDoNotExist(IamEnforcement level)
    {
        var cloud = new InMemoryAwsCloud { IamEnforcement = level };
        using var events = cloud.CreateEventBridgeClient();
        var nobody = $"arn:aws:iam::{Account}:user/nobody";

        var policy = () => QueueAsync(cloud, "orders", Statement("Allow", $$"""{"AWS":"{{nobody}}"}""", "sqs:SendMessage", OrdersArn));
        var rule = () => events.PutRuleAsync(new PutRuleRequest { Name = "daily", ScheduleExpression = "rate(1 day)", RoleArn = MadeUpRole });

        if (level == IamEnforcement.Strict)
        {
            await Should.ThrowAsync<AmazonSQSException>(policy);
            await Should.ThrowAsync<AmazonEventBridgeException>(rule);
        }
        else
        {
            await policy();
            await rule();
        }

        cloud.IamAudit.Entries.Select(entry => entry.ToString()).ShouldBe(
        [
            $"{nobody} is refused on resource: {OrdersArn} because the resource's policy names it and there is no such user or role",
            $"events.amazonaws.com is not authorized to perform: sts:AssumeRole on resource: {MadeUpRole} because there is no such role",
        ]);
    }

    [Test]
    public async Task StrictRecordsWhatItRefuses()
    {
        var cloud = new InMemoryAwsCloud { IamEnforcement = IamEnforcement.Strict };
        var url = await QueueAsync(cloud, "orders");
        using var alice = cloud.CreateSqsClient(await UserAsync(cloud, "alice"));

        await Should.ThrowAsync<AmazonSQSException>(() => alice.SendMessageAsync(url, "one"));

        var entry = cloud.IamAudit.Entries.ShouldHaveSingleItem();
        entry.Principal.ShouldBe($"arn:aws:iam::{Account}:user/alice");
        entry.Resource.ShouldBe(OrdersArn);
    }

    [Test]
    public void AFullAuditCountsWhatItCannotHold()
    {
        var cloud = new InMemoryAwsCloud();
        for (var i = 0; i < IamAuditLog.MaxEntries + 5; i++)
        {
            cloud.Refuses("alice", "s3:PutObject", $"arn:aws:s3:::bucket/{i}", "because");
        }

        cloud.Refuses("alice", "s3:PutObject", "arn:aws:s3:::bucket/0", "because");

        cloud.IamAudit.Entries.Count.ShouldBe(IamAuditLog.MaxEntries);
        cloud.IamAudit.Entries[0].Count.ShouldBe(2);
        cloud.IamAudit.DroppedCount.ShouldBe(5);

        cloud.IamAudit.Clear();
        cloud.IamAudit.DroppedCount.ShouldBe(0);
        cloud.Refuses("alice", "s3:PutObject", "arn:aws:s3:::bucket/again", "because");
        cloud.IamAudit.Entries.ShouldHaveSingleItem();
    }

    [Test]
    public async Task AuditCountsWhatStrictWouldRefuse()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var cloud = new InMemoryAwsCloud { IamEnforcement = IamEnforcement.Audit, TimeProvider = clock };
        var url = await QueueAsync(cloud, "orders");
        using var alice = cloud.CreateSqsClient(await UserAsync(
            cloud, "alice", """{"Version":"2012-10-17","Statement":[{"Effect":"Allow","Action":"sqs:ReceiveMessage","Resource":"*"}]}"""));

        await alice.SendMessageAsync(url, "one");
        clock.Advance(TimeSpan.FromMinutes(1));
        await alice.SendMessageAsync(url, "two");
        await alice.ReceiveMessageAsync(url);

        var entry = cloud.IamAudit.Entries.ShouldHaveSingleItem();
        entry.Principal.ShouldBe($"arn:aws:iam::{Account}:user/alice");
        entry.Action.ShouldBe("sqs:sendmessage", StringCompareShould.IgnoreCase);
        entry.Resource.ShouldBe(OrdersArn);
        entry.Count.ShouldBe(2);
        (entry.LastSeen - entry.FirstSeen).ShouldBe(TimeSpan.FromMinutes(1));
        entry.ToString().ShouldStartWith($"arn:aws:iam::{Account}:user/alice is not authorized to perform: sqs:");

        cloud.IamAudit.Clear();
        cloud.IamAudit.Entries.ShouldBeEmpty();
    }

    [Test]
    public async Task AuditRecordsAnUnknownKeyOncePerRequest()
    {
        var cloud = new InMemoryAwsCloud { IamEnforcement = IamEnforcement.Audit };
        using var sqs = cloud.CreateSqsClient(Unknown);
        using var sns = cloud.CreateSnsClient(Unknown);
        using var events = cloud.CreateEventBridgeClient(Unknown);
        using var dynamo = cloud.CreateDynamoDbClient(Unknown);
        using var s3 = cloud.CreateS3Client(Unknown);
        using var iam = cloud.CreateIamClient(Unknown);
        using var sts = cloud.CreateStsClient(Unknown);

        await sqs.ListQueuesAsync(string.Empty);
        await sns.ListTopicsAsync();
        await events.ListRulesAsync(new ListRulesRequest());
        await dynamo.ListTablesAsync();
        await s3.ListBucketsAsync();
        await iam.ListUsersAsync();
        await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest());

        var entry = cloud.IamAudit.Entries.ShouldHaveSingleItem();
        entry.ToString().ShouldBe("test is refused because the cloud issued no such access key");
        entry.Count.ShouldBe(7);
    }

    private static async Task<BasicAWSCredentials> UserAsync(InMemoryAwsCloud cloud, string name, string? policy = null)
    {
        using var iam = cloud.CreateIamClient();
        await iam.CreateUserAsync(new CreateUserRequest(name));
        if (policy is not null)
        {
            await iam.PutUserPolicyAsync(new PutUserPolicyRequest(name, "inline", policy));
        }

        var key = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = name })).AccessKey;
        return new BasicAWSCredentials(key.AccessKeyId, key.SecretAccessKey);
    }

    private static string Statement(string effect, string principal, string action, string resource) =>
        $$"""{"Version":"2012-10-17","Statement":[{"Effect":"{{effect}}","Principal":{{principal}},"Action":"{{action}}","Resource":"{{resource}}"}]}""";

    private static async Task<string> QueueAsync(InMemoryAwsCloud cloud, string name, string? policy = null)
    {
        using var sqs = cloud.CreateSqsClient();
        return (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = name, Attributes = policy is null ? [] : new() { ["Policy"] = policy } })).QueueUrl;
    }

    private static async Task PublishAsync(InMemoryAwsCloud cloud)
    {
        using var sns = cloud.CreateSnsClient();
        var topic = (await sns.CreateTopicAsync("news")).TopicArn;
        await sns.SubscribeAsync(topic, "sqs", OrdersArn);
        await sns.PublishAsync(topic, "hello");
    }

    private static async Task PutEventAsync(InMemoryAwsCloud cloud)
    {
        using var events = cloud.CreateEventBridgeClient();
        await events.PutRuleAsync(new PutRuleRequest { Name = "all", EventPattern = """{"source":["shop"]}""" });
        await events.PutTargetsAsync(new PutTargetsRequest { Rule = "all", Targets = [new Target { Id = "orders", Arn = OrdersArn }] });
        await events.PutEventsAsync(new PutEventsRequest { Entries = [new PutEventsRequestEntry { Source = "shop", DetailType = "order", Detail = "{}" }] });
    }

    private static async Task<List<Message>> ReceiveAsync(AmazonSQSClient sqs, string url) =>
        (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10 })).Messages ?? [];
}
