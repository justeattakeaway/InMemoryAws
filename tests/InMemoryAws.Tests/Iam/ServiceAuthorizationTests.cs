using System.Net;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using Amazon.EventBridge;
using Amazon.EventBridge.Model;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Amazon.SecurityToken;
using Amazon.SecurityToken.Model;
using Amazon.SimpleNotificationService;
using Amazon.SQS;
using Amazon.SQS.Model;
using Shouldly;

namespace InMemoryAws.Tests.Iam;

/// <summary>What the services the cloud emulates let a caller do whose credentials the cloud issued.</summary>
public sealed class ServiceAuthorizationTests : IDisposable
{
    private const string Account = "000000000000";

    private readonly InMemoryAwsCloud _cloud = new();
    private readonly AmazonIdentityManagementServiceClient _iam;
    private readonly AmazonSQSClient _sqs;
    private readonly AmazonS3Client _s3;

    public ServiceAuthorizationTests()
    {
        _iam = _cloud.CreateIamClient();
        _sqs = _cloud.CreateSqsClient();
        _s3 = _cloud.CreateS3Client();
    }

    public void Dispose()
    {
        _iam.Dispose();
        _sqs.Dispose();
        _s3.Dispose();
    }

    [Test]
    public async Task SqsHoldsAUserToItsPolicies()
    {
        var url = (await _sqs.CreateQueueAsync("orders")).QueueUrl;
        using var alice = _cloud.CreateSqsClient(await UserAsync("alice", Allow("sqs:SendMessage", $"arn:aws:sqs:*:{Account}:orders")));

        await alice.SendMessageAsync(url, "hello");
        var refused = await Should.ThrowAsync<AmazonSQSException>(() => alice.ReceiveMessageAsync(url));

        refused.ErrorCode.ShouldBe("AccessDenied");
        refused.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        refused.Message.ShouldBe(
            $"User: arn:aws:iam::{Account}:user/alice is not authorized to perform: sqs:receivemessage on resource: arn:aws:sqs:us-east-1:{Account}:orders " +
            "because no identity-based policy allows the sqs:receivemessage action");
    }

    [Test]
    public async Task SnsHoldsAUserToItsPolicies()
    {
        using var root = _cloud.CreateSnsClient();
        var topic = (await root.CreateTopicAsync("news")).TopicArn;
        using var alice = _cloud.CreateSnsClient(await UserAsync("alice", Allow("sns:Publish", topic)));

        await alice.PublishAsync(topic, "hello");

        (await Should.ThrowAsync<AmazonSimpleNotificationServiceException>(() => alice.DeleteTopicAsync(topic))).ErrorCode.ShouldBe("AuthorizationError");
    }

    [Test]
    public async Task EventBridgeHoldsAUserToItsPolicies()
    {
        using var alice = _cloud.CreateEventBridgeClient(await UserAsync("alice", Allow("events:PutEvents")));

        var put = await alice.PutEventsAsync(new PutEventsRequest { Entries = [new() { Source = "shop", DetailType = "sold", Detail = "{}" }] });

        put.FailedEntryCount.ShouldBe(0);
        (await Should.ThrowAsync<AmazonEventBridgeException>(() => alice.ListRulesAsync(new ListRulesRequest()))).ErrorCode.ShouldBe("AccessDeniedException");
    }

    [Test]
    public async Task DynamoDbHoldsAUserToItsPolicies()
    {
        await CreateTableAsync();
        using var alice = _cloud.CreateDynamoDbClient(await UserAsync("alice", """
            {"Version":"2012-10-17","Statement":[{"Effect":"Allow","Action":"dynamodb:GetItem","Resource":"*",
            "Condition":{"ForAllValues:StringEquals":{"dynamodb:LeadingKeys":"${aws:username}"}}}]}
            """));

        (await alice.GetItemAsync("items", new() { ["id"] = new("alice") })).IsItemSet.ShouldBeFalse();

        (await Should.ThrowAsync<AmazonDynamoDBException>(() => alice.GetItemAsync("items", new() { ["id"] = new("bob") })))
            .ErrorCode.ShouldBe("AccessDeniedException");
    }

    [Test]
    public async Task S3HoldsAUserToItsPolicies()
    {
        await _s3.PutBucketAsync("a-bucket");
        await _s3.PutObjectAsync(new PutObjectRequest { BucketName = "a-bucket", Key = "open/1", ContentBody = "x" });
        await _s3.PutObjectAsync(new PutObjectRequest { BucketName = "a-bucket", Key = "closed/1", ContentBody = "x" });
        using var alice = _cloud.CreateS3Client(await UserAsync("alice", Allow("s3:GetObject", "arn:aws:s3:::a-bucket/open/*")));

        using var read = await alice.GetObjectAsync("a-bucket", "open/1");

        read.HttpStatusCode.ShouldBe(HttpStatusCode.OK);
        (await Should.ThrowAsync<AmazonS3Exception>(() => alice.GetObjectAsync("a-bucket", "closed/1"))).ErrorCode.ShouldBe("AccessDenied");
    }

    [Test]
    public async Task ABatchRefusesEachPartInItsPlace()
    {
        await CreateTableAsync();
        await _s3.PutBucketAsync("a-bucket");
        await _s3.PutObjectAsync(new PutObjectRequest { BucketName = "a-bucket", Key = "a", ContentBody = "x" });
        var credentials = await UserAsync("alice");
        using var dynamo = _cloud.CreateDynamoDbClient(credentials);
        using var s3 = _cloud.CreateS3Client(credentials);

        var statements = await dynamo.BatchExecuteStatementAsync(new BatchExecuteStatementRequest { Statements = [new() { Statement = "SELECT * FROM items WHERE id = 'a'" }] });
        var deletes = await Should.ThrowAsync<DeleteObjectsException>(() =>
            s3.DeleteObjectsAsync(new DeleteObjectsRequest { BucketName = "a-bucket", Objects = [new() { Key = "a" }] }));

        statements.Responses.ShouldHaveSingleItem().Error.Code.ShouldBe(BatchStatementErrorCodeEnum.AccessDenied);
        deletes.Response.DeleteErrors.ShouldHaveSingleItem().Code.ShouldBe("AccessDenied");
    }

    [Test]
    public async Task AnAssumedRoleMayDoWhatTheRoleMay()
    {
        var url = (await _sqs.CreateQueueAsync("orders")).QueueUrl;
        var role = await RoleAsync("consumer", $$"""{"AWS":"arn:aws:iam::{{Account}}:root"}""", Allow("sqs:ReceiveMessage"));
        using var sts = _cloud.CreateStsClient();
        var session = (await sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = role, RoleSessionName = "worker" })).Credentials;
        using var consumer = _cloud.CreateSqsClient(session);

        await consumer.ReceiveMessageAsync(url);

        (await Should.ThrowAsync<AmazonSQSException>(() => consumer.SendMessageAsync(url, "no"))).Message.ShouldContain($"arn:aws:sts::{Account}:assumed-role/consumer/worker");
    }

    [Test]
    public async Task AResourcePolicyCanAllowAUserItsOwnPoliciesDoNot()
    {
        var url = (await _sqs.CreateQueueAsync("orders")).QueueUrl;
        using var alice = _cloud.CreateSqsClient(await UserAsync("alice"));
        await Should.ThrowAsync<AmazonSQSException>(() => alice.SendMessageAsync(url, "too soon"));

        await _sqs.SetQueueAttributesAsync(url, new()
        {
            ["Policy"] = $$"""
                {"Version":"2012-10-17","Statement":[{"Effect":"Allow","Principal":{"AWS":"arn:aws:iam::{{Account}}:user/alice"},
                "Action":"sqs:SendMessage","Resource":"arn:aws:sqs:us-east-1:{{Account}}:orders"}]}
                """,
        });

        await alice.SendMessageAsync(url, "hello");
    }

    [Test]
    public async Task AKeyTheCloudDidNotIssueActsAsTheRootUser()
    {
        await UserAsync("alice");
        using var test = _cloud.CreateSqsClient(new BasicAWSCredentials("test", "test"));

        var url = (await test.CreateQueueAsync("orders")).QueueUrl;

        await test.SendMessageAsync(url, "hello");
    }

    [Test]
    public async Task AWrongSecretIsRefusedByEveryService()
    {
        var alice = await UserAsync("alice", Allow("*"));
        var forged = new BasicAWSCredentials((await alice.GetCredentialsAsync()).AccessKey, "not-the-secret");
        using var sqs = _cloud.CreateSqsClient(forged);
        using var sns = _cloud.CreateSnsClient(forged);
        using var events = _cloud.CreateEventBridgeClient(forged);
        using var dynamo = _cloud.CreateDynamoDbClient(forged);
        using var s3 = _cloud.CreateS3Client(forged);

        var refused = new AmazonServiceException[]
        {
            await Should.ThrowAsync<AmazonSQSException>(() => sqs.ListQueuesAsync(string.Empty)),
            await Should.ThrowAsync<AmazonSimpleNotificationServiceException>(() => sns.ListTopicsAsync()),
            await Should.ThrowAsync<AmazonEventBridgeException>(() => events.ListRulesAsync(new ListRulesRequest())),
            await Should.ThrowAsync<AmazonDynamoDBException>(() => dynamo.ListTablesAsync()),
            await Should.ThrowAsync<AmazonS3Exception>(() => s3.ListBucketsAsync()),
        };

        refused.Select(error => error.ErrorCode).ShouldBe(
            ["SignatureDoesNotMatch", "SignatureDoesNotMatch", "InvalidSignatureException", "InvalidSignatureException", "SignatureDoesNotMatch"]);
    }

    [Test]
    public async Task S3ReplicatesOnlyWhatTheReplicationRoleMay()
    {
        await VersionedBucketAsync("source");
        await VersionedBucketAsync("replica");
        var role = await RoleAsync("replication", """{"Service":"s3.amazonaws.com"}""", Allow("s3:*"));
        await _s3.PutBucketReplicationAsync(new PutBucketReplicationRequest
        {
            BucketName = "source",
            Configuration = new() { Role = role, Rules = [new() { Status = ReplicationRuleStatus.Enabled, Destination = new() { BucketArn = "arn:aws:s3:::replica" } }] },
        });

        await _s3.PutObjectAsync(new PutObjectRequest { BucketName = "source", Key = "allowed", ContentBody = "x" });
        await _iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = "replication", PolicyName = "inline" });
        await _s3.PutObjectAsync(new PutObjectRequest { BucketName = "source", Key = "refused", ContentBody = "x" });

        (await _s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = "replica" })).S3Objects.Select(found => found.Key).ShouldBe(["allowed"]);
    }

    [Test]
    public async Task ARuleRefusesARoleEventBridgeCannotAssume()
    {
        using var events = _cloud.CreateEventBridgeClient();
        var trusted = await RoleAsync("trusted", """{"Service":"events.amazonaws.com"}""");
        var other = await RoleAsync("other", """{"Service":"lambda.amazonaws.com"}""");

        await events.PutRuleAsync(new PutRuleRequest { Name = "a", ScheduleExpression = "rate(1 day)", RoleArn = trusted });

        (await Should.ThrowAsync<AmazonEventBridgeException>(() =>
            events.PutRuleAsync(new PutRuleRequest { Name = "b", ScheduleExpression = "rate(1 day)", RoleArn = other }))).ErrorCode.ShouldBe("ValidationException");
    }

    [Test]
    public async Task ACloudWithoutUsersOrRolesTakesAnyRoleItIsTold()
    {
        using var events = _cloud.CreateEventBridgeClient();

        await events.PutRuleAsync(new PutRuleRequest { Name = "a", ScheduleExpression = "rate(1 day)", RoleArn = $"arn:aws:iam::{Account}:role/made-up" });
    }

    [Test]
    public async Task ATopicTakesAFeedbackRoleOnlyFromACallerWhoMayPassIt()
    {
        var role = $"arn:aws:iam::{Account}:role/logs";
        using var alice = _cloud.CreateSnsClient(await UserAsync("alice", Allow("sns:*")));
        using var root = _cloud.CreateSnsClient();
        var topic = (await alice.CreateTopicAsync("news")).TopicArn;

        var refused = await Should.ThrowAsync<AmazonSimpleNotificationServiceException>(() => alice.SetTopicAttributesAsync(topic, "SQSSuccessFeedbackRoleArn", role));
        await root.SetTopicAttributesAsync(topic, "SQSSuccessFeedbackRoleArn", role);

        refused.Message.ShouldContain("is not authorized to perform: iam:PassRole");
    }

    [Test]
    public async Task ASessionOfADeletedRoleIsRefusedAtOnceButStsNamesItForAMoment()
    {
        var clock = new Microsoft.Extensions.Time.Testing.FakeTimeProvider(DateTimeOffset.UtcNow);
        var cloud = new InMemoryAwsCloud { TimeProvider = clock };
        using var iam = cloud.CreateIamClient();
        using var root = cloud.CreateStsClient();
        var role = (await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = "gone", AssumeRolePolicyDocument = Trust("""{"AWS":"*"}""") })).Role.Arn;
        var session = (await root.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = role, RoleSessionName = "session" })).Credentials;
        using var sts = cloud.CreateStsClient(session);
        using var sqs = cloud.CreateSqsClient(session);

        await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = "gone" });

        (await Should.ThrowAsync<AmazonSQSException>(() => sqs.ListQueuesAsync(string.Empty))).ErrorCode.ShouldBe("InvalidClientTokenId");
        (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Arn.ShouldEndWith(":assumed-role/gone/session");
        clock.Advance(TimeSpan.FromMinutes(1));
        (await Should.ThrowAsync<AmazonSecurityTokenServiceException>(() => sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())))
            .ErrorCode.ShouldBe("InvalidClientTokenId");
    }

    [Test]
    public async Task AConditionWithoutASetOperatorNeverMatchesAMultivaluedKey()
    {
        var url = (await _sqs.CreateQueueAsync("orders")).QueueUrl;
        using var alice = _cloud.CreateSqsClient(await UserAsync("alice", TagWhen("StringEquals")));
        using var bob = _cloud.CreateSqsClient(await UserAsync("bob", TagWhen("ForAnyValue:StringEquals")));

        await bob.TagQueueAsync(new TagQueueRequest { QueueUrl = url, Tags = new() { ["team"] = "a" } });

        await Should.ThrowAsync<AmazonSQSException>(() => alice.TagQueueAsync(new TagQueueRequest { QueueUrl = url, Tags = new() { ["team"] = "a" } }));

        static string TagWhen(string op) =>
            """{"Version":"2012-10-17","Statement":[{"Effect":"Allow","Action":"sqs:TagQueue","Resource":"*","Condition":{"@":{"aws:TagKeys":"team"}}}]}"""
                .Replace("@", op, StringComparison.Ordinal);
    }

    private static string Allow(string action, string resource = "*") =>
        $$"""{"Version":"2012-10-17","Statement":[{"Effect":"Allow","Action":"{{action}}","Resource":"{{resource}}"}]}""";

    private static string Trust(string principal) =>
        $$"""{"Version":"2012-10-17","Statement":[{"Effect":"Allow","Principal":{{principal}},"Action":"sts:AssumeRole"}]}""";

    private async Task<BasicAWSCredentials> UserAsync(string name, string? policy = null)
    {
        await _iam.CreateUserAsync(new CreateUserRequest(name));
        if (policy is not null)
        {
            await _iam.PutUserPolicyAsync(new PutUserPolicyRequest(name, "inline", policy));
        }

        var key = (await _iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = name })).AccessKey;
        return new BasicAWSCredentials(key.AccessKeyId, key.SecretAccessKey);
    }

    private async Task<string> RoleAsync(string name, string principal, string? policy = null)
    {
        var role = await _iam.CreateRoleAsync(new CreateRoleRequest { RoleName = name, AssumeRolePolicyDocument = Trust(principal) });
        if (policy is not null)
        {
            await _iam.PutRolePolicyAsync(new PutRolePolicyRequest { RoleName = name, PolicyName = "inline", PolicyDocument = policy });
        }

        return role.Role.Arn;
    }

    private async Task VersionedBucketAsync(string name)
    {
        await _s3.PutBucketAsync(name);
        await _s3.PutBucketVersioningAsync(new PutBucketVersioningRequest { BucketName = name, VersioningConfig = new() { Status = VersionStatus.Enabled } });
    }

    private async Task CreateTableAsync()
    {
        using var dynamo = _cloud.CreateDynamoDbClient();
        await dynamo.CreateTableAsync(new CreateTableRequest("items", [new KeySchemaElement("id", KeyType.HASH)])
        {
            AttributeDefinitions = [new AttributeDefinition("id", ScalarAttributeType.S)],
            BillingMode = Amazon.DynamoDBv2.BillingMode.PAY_PER_REQUEST,
        });
    }
}
