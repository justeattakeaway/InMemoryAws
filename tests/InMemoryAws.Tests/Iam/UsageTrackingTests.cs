using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using Amazon.EventBridge.Model;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Amazon.SecurityToken.Model;
using Amazon.SQS;
using Amazon.SQS.Model;
using Shouldly;

namespace InMemoryAws.Tests.Iam;

/// <summary>What <see cref="ApiUsageTracker"/> records of each request: how it ended, who made it, and what IAM was asked.</summary>
public sealed class UsageTrackingTests
{
    private const string Account = "000000000000";
    private const string Root = $"arn:aws:iam::{Account}:root";
    private const string Alice = $"arn:aws:iam::{Account}:user/alice";
    private const string OrdersArn = $"arn:aws:sqs:us-east-1:{Account}:orders";
    private const string RoleArn = $"arn:aws:iam::{Account}:role/worker";

    [Test]
    public async Task ThePolicyOfWhatWasUsedAllowsJustThatUnderStrict()
    {
        var tracked = new InMemoryAwsCloud { UsageTrackingEnabled = true };
        await UseEveryServiceAsync(tracked, new BasicAWSCredentials(Account, "any"));

        var strict = new InMemoryAwsCloud { IamEnforcement = IamEnforcement.Strict };
        var alice = await UserAsync(strict, tracked.UsageTracker.GenerateIamPolicyJson());
        await UseEveryServiceAsync(strict, alice);

        strict.IamAudit.Entries.ShouldBeEmpty();
        using var sqs = strict.CreateSqsClient(alice);
        (await Should.ThrowAsync<AmazonSQSException>(() => sqs.CreateQueueAsync("another"))).ErrorCode.ShouldBe("AccessDenied");
    }

    [Test]
    public async Task TheRootUserAndAUserNeedTheSame()
    {
        var cloud = new InMemoryAwsCloud();
        var alice = await UserAsync(cloud);
        using var root = cloud.CreateSqsClient();
        var url = (await root.CreateQueueAsync("orders")).QueueUrl;
        using var sqs = cloud.CreateSqsClient(alice);
        cloud.UsageTrackingEnabled = true;

        foreach (var client in new[] { root, sqs })
        {
            await client.SendMessageBatchAsync(url, [new SendMessageBatchRequestEntry("1", "hello"), new SendMessageBatchRequestEntry("2", "hello")]);
        }

        var operations = cloud.UsageTracker.Operations;
        operations.Select(operation => operation.Principal).ShouldBe([Root, Alice]);
        operations.ShouldAllBe(operation => operation.Action == "SendMessageBatch" && operation.ResourceArn == OrdersArn);
        foreach (var operation in operations)
        {
            operation.Permissions.ShouldHaveSingleItem().ShouldBe(new ApiPermission { Action = "sqs:SendMessage", Resource = OrdersArn });
        }

        cloud.UsageTracker.GetUsedActions().ShouldBe(["sqs:SendMessage"]);
    }

    [Test]
    [Arguments(IamEnforcement.Audit, ApiAuthorization.WouldBeRefused)]
    [Arguments(IamEnforcement.Strict, ApiAuthorization.Refused)]
    public async Task ARefusalIsRecordedOnTheOperation(IamEnforcement level, ApiAuthorization expected)
    {
        var cloud = new InMemoryAwsCloud { IamEnforcement = level };
        using var root = cloud.CreateSqsClient();
        var url = (await root.CreateQueueAsync("orders")).QueueUrl;
        using var sqs = cloud.CreateSqsClient(await UserAsync(cloud));
        cloud.UsageTrackingEnabled = true;

        await Try(() => sqs.SendMessageAsync(url, "hello"));

        var operation = cloud.UsageTracker.Operations.ShouldHaveSingleItem();
        operation.Authorization.ShouldBe(expected);
        operation.AuthorizationReason.ShouldNotBeNull().ShouldStartWith("because no identity-based policy allows");
        operation.Success.ShouldBe(level == IamEnforcement.Audit);
        operation.ErrorCode.ShouldBe(level == IamEnforcement.Audit ? null : "AccessDenied");
        operation.Principal.ShouldBe(Alice);
        cloud.UsageTracker.GetUsedActions().ShouldBe(["sqs:SendMessage"]);
    }

    [Test]
    [Arguments(IamEnforcement.Audit, ApiAuthorization.WouldBeRefused, Root)]
    [Arguments(IamEnforcement.Strict, ApiAuthorization.Refused, "test")]
    public async Task AnUnknownKeyIsRecordedInEveryService(IamEnforcement level, ApiAuthorization expected, string principal)
    {
        var cloud = new InMemoryAwsCloud { IamEnforcement = level, UsageTrackingEnabled = true };
        var unknown = new BasicAWSCredentials("test", "test");
        using var sqs = cloud.CreateSqsClient(unknown);
        using var sns = cloud.CreateSnsClient(unknown);
        using var events = cloud.CreateEventBridgeClient(unknown);
        using var dynamo = cloud.CreateDynamoDbClient(unknown);
        using var streams = cloud.CreateDynamoDbStreamsClient(unknown);
        using var s3 = cloud.CreateS3Client(unknown);
        using var iam = cloud.CreateIamClient(unknown);
        using var sts = cloud.CreateStsClient(unknown);

        await Try(() => sqs.ListQueuesAsync(string.Empty));
        await Try(() => sns.ListTopicsAsync());
        await Try(() => events.ListRulesAsync(new ListRulesRequest()));
        await Try(() => dynamo.ListTablesAsync());
        await Try(() => streams.ListStreamsAsync(new Amazon.DynamoDBStreams.Model.ListStreamsRequest()));
        await Try(() => s3.ListBucketsAsync());
        await Try(() => iam.ListUsersAsync());
        await Try(() => sts.GetCallerIdentityAsync(new GetCallerIdentityRequest()));

        var operations = cloud.UsageTracker.Operations;
        operations.Select(operation => $"{operation.Service}:{operation.Action}").ShouldBe(
        [
            "sqs:ListQueues", "sns:ListTopics", "events:ListRules", "dynamodb:ListTables", "dynamodb:ListStreams", "s3:ListBuckets", "iam:ListUsers",
            "sts:GetCallerIdentity",
        ]);
        operations.ShouldAllBe(operation => operation.Authorization == expected && operation.Principal == principal && operation.ResourceArn == null);
    }

    [Test]
    public async Task AnExplicitDenyStillRefusesTheRootUser()
    {
        var cloud = new InMemoryAwsCloud { UsageTrackingEnabled = true };
        using var sqs = cloud.CreateSqsClient();
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = "orders",
            Attributes = new()
            {
                ["Policy"] = $$"""{"Version":"2012-10-17","Statement":[{"Effect":"Deny","Principal":"*","Action":"sqs:SendMessage","Resource":"{{OrdersArn}}"}]}""",
            },
        })).QueueUrl;

        await Should.ThrowAsync<AmazonSQSException>(() => sqs.SendMessageAsync(url, "hello"));

        var operation = cloud.UsageTracker.Operations[^1];
        operation.Authorization.ShouldBe(ApiAuthorization.Refused);
        operation.AuthorizationReason.ShouldNotBeNull().ShouldEndWith("with an explicit deny in a resource-based policy");
    }

    [Test]
    public async Task AFailedOperationIsRecordedWithItsError()
    {
        var cloud = new InMemoryAwsCloud { UsageTrackingEnabled = true };
        using var sqs = cloud.CreateSqsClient();
        using var s3 = cloud.CreateS3Client();
        await s3.PutBucketAsync("bucket");

        await Should.ThrowAsync<AmazonSQSException>(() => sqs.GetQueueUrlAsync("missing"));
        await Should.ThrowAsync<AmazonS3Exception>(() => s3.GetObjectAsync("bucket", "missing"));

        var (missingQueue, missingKey) = (cloud.UsageTracker.Operations[1], cloud.UsageTracker.Operations[2]);
        (missingQueue.Action, missingQueue.Success, missingQueue.ErrorCode, missingQueue.ResourceArn)
            .ShouldBe(("GetQueueUrl", false, "QueueDoesNotExist", null));
        (missingKey.Action, missingKey.Success, missingKey.ErrorCode, missingKey.ResourceArn)
            .ShouldBe(("GetObject", false, "NoSuchKey", "arn:aws:s3:::bucket/missing"));
        missingKey.Authorization.ShouldBe(ApiAuthorization.Allowed);

        // Only a caller that may list the bucket is told that the key isn't there.
        missingKey.Permissions.Select(permission => permission.Action).ShouldBe(["s3:GetObject", "s3:ListBucket"]);
    }

    [Test]
    public async Task AReceiveItsCallerGivesUpOnIsRecorded()
    {
        var cloud = new InMemoryAwsCloud();
        using var sqs = cloud.CreateSqsClient();
        var url = (await sqs.CreateQueueAsync("orders")).QueueUrl;
        cloud.UsageTrackingEnabled = true;
        using var stopping = new CancellationTokenSource();

        var receive = sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, WaitTimeSeconds = 20 }, stopping.Token);
        await stopping.CancelAsync();
        await Should.ThrowAsync<OperationCanceledException>(() => receive);

        cloud.UsageTracker.Operations.ShouldHaveSingleItem().Action.ShouldBe("ReceiveMessage");
        cloud.UsageTracker.GetUsedActions().ShouldBe(["sqs:ReceiveMessage"]);
    }

    [Test]
    public async Task AStatementAllowsAnActionOnlyOnWhatItWasUsedOn()
    {
        var cloud = new InMemoryAwsCloud { UsageTrackingEnabled = true };
        using var sqs = cloud.CreateSqsClient();
        using var s3 = cloud.CreateS3Client();
        var orders = (await sqs.CreateQueueAsync("orders")).QueueUrl;
        await sqs.CreateQueueAsync("refunds");
        await sqs.SendMessageAsync(orders, "hello");
        await sqs.ListQueuesAsync(string.Empty);
        await s3.PutBucketAsync("bucket");
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = "bucket", Key = "a", ContentBody = "x" });
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = "bucket", Key = "b/c", ContentBody = "x" });

        cloud.UsageTracker.GenerateIamStatements().Select(statement => $"{string.Join(",", statement.Actions)} on {string.Join(",", statement.Resources)}").ShouldBe(
        [
            "s3:CreateBucket on arn:aws:s3:::bucket",
            "s3:PutObject on arn:aws:s3:::bucket/*",
            $"sqs:CreateQueue on {OrdersArn},arn:aws:sqs:us-east-1:{Account}:refunds",
            $"sqs:ListQueues on arn:aws:sqs:us-east-1:{Account}:*",
            $"sqs:SendMessage on {OrdersArn}",
        ]);
        cloud.UsageTracker.GetAccessedResourcesForService("s3").ShouldBe(["arn:aws:s3:::bucket", "arn:aws:s3:::bucket/a", "arn:aws:s3:::bucket/b/c"]);
    }

    [Test]
    public async Task OnlyTheLatestOperationsAreKeptWhenThereIsAMost()
    {
        var cloud = new InMemoryAwsCloud { UsageTrackingEnabled = true };
        cloud.UsageTracker.MaxOperations.ShouldBeNull();
        using var sqs = cloud.CreateSqsClient();
        foreach (var name in new[] { "a", "b", "c", "d" })
        {
            await sqs.CreateQueueAsync(name);
        }

        cloud.UsageTracker.MaxOperations = 2;
        Names().ShouldBe(["c", "d"]);
        await sqs.CreateQueueAsync("e");
        Names().ShouldBe(["d", "e"]);
        Should.Throw<ArgumentOutOfRangeException>(() => cloud.UsageTracker.MaxOperations = -1);

        IEnumerable<string> Names() => cloud.UsageTracker.Operations.Select(operation => operation.ResourceArn!.Split(':')[^1]);
    }

    private static async Task Try(Func<Task> request)
    {
        try
        {
            await request();
        }
        catch (AmazonServiceException)
        {
            // Refused, under Strict.
        }
    }

    /// <summary>What an application might do. Its own role is there already.</summary>
    private static async Task UseEveryServiceAsync(InMemoryAwsCloud cloud, AWSCredentials credentials)
    {
        using (var admin = cloud.CreateIamClient())
        {
            await admin.CreateRoleAsync(new CreateRoleRequest
            {
                RoleName = "worker",
                AssumeRolePolicyDocument = $$"""{"Version":"2012-10-17","Statement":[{"Effect":"Allow","Principal":{"AWS":"{{Root}}"},"Action":"sts:AssumeRole"},{"Effect":"Allow","Principal":{"Service":"events.amazonaws.com"},"Action":"sts:AssumeRole"}]}""",
            });
        }

        using var sqs = cloud.CreateSqsClient(credentials);
        using var sns = cloud.CreateSnsClient(credentials);
        using var events = cloud.CreateEventBridgeClient(credentials);
        using var dynamo = cloud.CreateDynamoDbClient(credentials);
        using var s3 = cloud.CreateS3Client(credentials);
        using var iam = cloud.CreateIamClient(credentials);

        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = "orders", Tags = new() { ["team"] = "shop" } })).QueueUrl;
        await sqs.SendMessageBatchAsync(url, [new SendMessageBatchRequestEntry("1", "hello")]);
        var received = (await sqs.ReceiveMessageAsync(url)).Messages[0];
        await sqs.ChangeMessageVisibilityBatchAsync(url, [new ChangeMessageVisibilityBatchRequestEntry("1", received.ReceiptHandle) { VisibilityTimeout = 30 }]);
        await sqs.DeleteMessageBatchAsync(url, [new DeleteMessageBatchRequestEntry("1", received.ReceiptHandle)]);
        await sqs.ListQueuesAsync(string.Empty);

        var topic = (await sns.CreateTopicAsync("news")).TopicArn;
        await sns.PublishBatchAsync(new Amazon.SimpleNotificationService.Model.PublishBatchRequest
        {
            TopicArn = topic,
            PublishBatchRequestEntries = [new() { Id = "1", Message = "hello" }],
        });
        await sns.ListTopicsAsync();

        await events.PutRuleAsync(new PutRuleRequest { Name = "daily", ScheduleExpression = "rate(1 day)", RoleArn = RoleArn });
        await events.PutEventsAsync(new PutEventsRequest { Entries = [new PutEventsRequestEntry { Source = "shop", DetailType = "order", Detail = "{}" }] });

        await dynamo.CreateTableAsync(new CreateTableRequest
        {
            TableName = "items",
            KeySchema = [new KeySchemaElement("id", KeyType.HASH)],
            AttributeDefinitions = [new AttributeDefinition("id", ScalarAttributeType.S)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
        });
        Dictionary<string, AttributeValue> item = new() { ["id"] = new("a") };
        await dynamo.TransactWriteItemsAsync(new TransactWriteItemsRequest { TransactItems = [new() { Put = new() { TableName = "items", Item = item } }] });
        await dynamo.BatchGetItemAsync(new BatchGetItemRequest { RequestItems = new() { ["items"] = new() { Keys = [item] } } });
        await dynamo.ExecuteStatementAsync(new ExecuteStatementRequest { Statement = "SELECT * FROM items" });
        await dynamo.ListTablesAsync();

        await s3.PutBucketAsync("bucket");
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = "bucket", Key = "a", ContentBody = "x", TagSet = [new() { Key = "team", Value = "shop" }] });
        await s3.CopyObjectAsync("bucket", "a", "bucket", "b/c");
        await s3.DeleteObjectsAsync(new DeleteObjectsRequest { BucketName = "bucket", Objects = [new() { Key = "a" }] });
        (await Should.ThrowAsync<AmazonS3Exception>(() => s3.GetObjectAsync("bucket", "a"))).ErrorCode.ShouldBe("NoSuchKey");
        await s3.ListBucketsAsync();

        await iam.GetRoleAsync(new GetRoleRequest { RoleName = "worker" });
        await iam.ListUsersAsync();
    }

    private static async Task<BasicAWSCredentials> UserAsync(InMemoryAwsCloud cloud, string? policy = null)
    {
        using var iam = cloud.CreateIamClient();
        await iam.CreateUserAsync(new CreateUserRequest("alice"));
        if (policy is not null)
        {
            var created = await iam.CreatePolicyAsync(new CreatePolicyRequest { PolicyName = "used", PolicyDocument = policy });
            await iam.AttachUserPolicyAsync(new AttachUserPolicyRequest { UserName = "alice", PolicyArn = created.Policy.Arn });
        }

        var key = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = "alice" })).AccessKey;
        return new BasicAWSCredentials(key.AccessKeyId, key.SecretAccessKey);
    }
}
