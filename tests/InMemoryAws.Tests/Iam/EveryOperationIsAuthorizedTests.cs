using System.Collections;
using System.Net;
using System.Reflection;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using Amazon.EventBridge.Model;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.Runtime.Internal;
using Amazon.S3.Model;
using Microsoft.Extensions.Time.Testing;
using Shouldly;
using Tag = Amazon.S3.Model.Tag;

namespace InMemoryAws.Tests.Iam;

/// <summary>
/// Calls every operation an SDK client has as a user no policy allows anything, to find one that forgets to ask
/// what its caller may do. A request gets a value for each member its model requires; <see cref="Requests"/> holds
/// those of the operations that need more to get past their own validation.
/// </summary>
public sealed class EveryOperationIsAuthorizedTests
{
    private const string Events = "arn:aws:events:us-east-1:000000000000";
    private const string Topic = "arn:aws:sns:us-east-1:000000000000:news";
    private const string Backup = "arn:aws:dynamodb:us-east-1:000000000000:table/items/backup/01700000000000-0123abcd";
    private const string Partner = "aws.partner/example.com/orders";
    private const string Bucket = "a-bucket";

    /// <summary>One time for every cloud, as a stream's ARN holds the time it was made.</summary>
    private static readonly FakeTimeProvider Clock = new(DateTimeOffset.UtcNow);

    private readonly InMemoryAwsCloud _cloud = new() { IamEnforcement = IamEnforcement.Strict, UsageTrackingEnabled = true, TimeProvider = Clock };
    private string _streamArn = string.Empty;
    private string _subscriptionArn = string.Empty;

    [Test]
    public async Task Sqs() => await RefusesAllBut(credentials => _cloud.CreateSqsClient(credentials),
    [
        // The task's handle, which names the queue, isn't one.
        "CancelMessageMoveTask: ResourceNotFoundException",
        // A queue the caller may not ask for looks like one that isn't there.
        "GetQueueUrl: AWS.SimpleQueueService.NonExistentQueue",
    ]);

    [Test]
    public async Task Sns() => await RefusesAllBut(credentials => _cloud.CreateSnsClient(credentials),
    [
        "GetDataProtectionPolicy: InternalFailure",
        "PutDataProtectionPolicy: InternalFailure",
    ]);

    [Test]
    public async Task EventBridge() => await RefusesAllBut(credentials => _cloud.CreateEventBridgeClient(credentials), []);

    [Test]
    public async Task DynamoDb() => await RefusesAllBut(credentials => _cloud.CreateDynamoDbClient(credentials),
    [
        // Each statement is refused in its own place.
        "BatchExecuteStatement: succeeded",
        "CancelBulkOperation: ValidationException",
        "DescribeBulkOperation: ValidationException",
        "DisableKinesisStreamingDestination: UnknownOperationException",
        "EnableKinesisStreamingDestination: UnknownOperationException",
        "ExportTableToPointInTime: UnknownOperationException",
        "ImportTable: UnknownOperationException",
        "ListBulkOperations: UnknownOperationException",
        "StartBulkPutItems: ValidationException",
        "UpdateKinesisStreamingDestination: UnknownOperationException",
    ]);

    [Test]
    public async Task DynamoDbStreams() => await RefusesAllBut(credentials => _cloud.CreateDynamoDbStreamsClient(credentials),
    [
        // The iterator, which names the stream, isn't one.
        "GetRecords: ValidationException",
    ]);

    [Test]
    public async Task S3() => await RefusesAllBut(credentials => _cloud.CreateS3Client(credentials),
    [
        // Each key is refused in its own place.
        "DeleteObjects: ",
        // The SDK doesn't send it to a service URL.
        "ListDirectoryBuckets: ",
        "UpdateObjectEncryption: NotImplemented",
        "WriteGetObjectResponse: MethodNotAllowed",
    ]);

    [Test]
    public async Task SqsAsksTheSameOfTheRootUser() => await AsksTheSameOfTheRootUser((cloud, credentials) => cloud.CreateSqsClient(credentials));

    [Test]
    public async Task SnsAsksTheSameOfTheRootUser() => await AsksTheSameOfTheRootUser((cloud, credentials) => cloud.CreateSnsClient(credentials));

    [Test]
    public async Task EventBridgeAsksTheSameOfTheRootUser() => await AsksTheSameOfTheRootUser((cloud, credentials) => cloud.CreateEventBridgeClient(credentials));

    [Test]
    public async Task DynamoDbAsksTheSameOfTheRootUser() => await AsksTheSameOfTheRootUser((cloud, credentials) => cloud.CreateDynamoDbClient(credentials));

    [Test]
    public async Task DynamoDbStreamsAsksTheSameOfTheRootUser() => await AsksTheSameOfTheRootUser((cloud, credentials) => cloud.CreateDynamoDbStreamsClient(credentials));

    [Test]
    public async Task S3AsksTheSameOfTheRootUser() => await AsksTheSameOfTheRootUser((cloud, credentials) => cloud.CreateS3Client(credentials));

    [Test]
    public async Task IamAsksTheSameOfTheRootUser() => await AsksTheSameOfTheRootUser((cloud, credentials) => cloud.CreateIamClient(credentials),
    [
        // They act on the user that calls them when they name none, and the root user isn't one.
        "CreateAccessKeyAsync", "GetUserAsync", "ListAccessKeysAsync",
    ]);

    /// <summary>
    /// What usage tracking records that an operation needs is what a user is refused it for, though nothing is
    /// refused to the root user, but for <paramref name="others"/>. Each request gets a cloud of its own, as the root user's change it.
    /// </summary>
    private static async Task AsksTheSameOfTheRootUser<T>(Func<InMemoryAwsCloud, AWSCredentials, T> create, string[]? others = null)
        where T : AmazonServiceClient
    {
        var differences = new List<string>();
        foreach (var operation in Operations(typeof(T)).Where(operation => others?.Contains(operation.Name) != true))
        {
            var ofUser = await NeededAsync(asRoot: false);
            var ofRoot = await NeededAsync(asRoot: true);
            if (ofUser != ofRoot)
            {
                differences.Add($"{operation.Name}: {ofUser}, but of the root user {ofRoot}");
            }

            async Task<string> NeededAsync(bool asRoot)
            {
                var test = new EveryOperationIsAuthorizedTests();
                var alice = await test.PowerlessUserAsync();
                using var client = create(test._cloud, asRoot ? new BasicAWSCredentials(test._cloud.CurrentAccountId, "any") : alice);
                test._cloud.UsageTracker.Clear();
                await test.AnswerAsync(client, operation);
                return string.Join(", ", test._cloud.UsageTracker.Operations.Select(made => $"{made.Action} takes {(made.Permissions is [var first, ..] ? first : null)}"));
            }
        }

        differences.ShouldBeEmpty();
    }

    /// <summary>Every operation refuses the caller, but for <paramref name="others"/>, which answer something else.</summary>
    private async Task RefusesAllBut<T>(Func<AWSCredentials, T> create, string[] others)
        where T : AmazonServiceClient
    {
        using var client = create(await PowerlessUserAsync());
        var answers = new List<string>();
        var details = new List<string>();
        foreach (var operation in Operations(client.GetType()))
        {
            if (await AnswerAsync(client, operation) is var (code, message))
            {
                answers.Add($"{operation.Name.Replace("Async", string.Empty, StringComparison.Ordinal)}: {code}");
                details.Add($"{operation.Name}: {message}");
            }
        }

        answers.ShouldBe(others, ignoreOrder: false, customMessage: string.Join("\n", details));
    }

    private static IEnumerable<MethodInfo> Operations(Type client) => client.GetMethods()
        .Where(method => method.GetParameters() is [var request, var token]
            && typeof(AmazonWebServiceRequest).IsAssignableFrom(request.ParameterType)
            && token.ParameterType == typeof(CancellationToken))
        .OrderBy(method => method.Name, StringComparer.Ordinal);

    /// <summary>How an operation answered; null when it refused the caller.</summary>
    private async Task<(string Code, string Message)?> AnswerAsync(AmazonServiceClient client, MethodInfo operation)
    {
        var type = operation.GetParameters()[0].ParameterType;
        var request = Requests().FirstOrDefault(known => known.GetType() == type) ?? Filled(type, depth: 0);
        try
        {
            await (Task)operation.Invoke(client, [request, CancellationToken.None])!;
            return ("succeeded", string.Empty);
        }
        catch (AmazonServiceException refused) when (refused.ErrorCode is "AccessDenied" or "AccessDeniedException" or "AuthorizationError"
            || refused.StatusCode == HttpStatusCode.Forbidden)
        {
            return null;
        }
        catch (AmazonServiceException other)
        {
            return (other.ErrorCode, other.Message);
        }
    }

    private AmazonWebServiceRequest[] Requests() =>
    [
        new CreateArchiveRequest { ArchiveName = "a", EventSourceArn = $"{Events}:event-bus/default" },
        new CreateApiDestinationRequest { Name = "a", ConnectionArn = $"{Events}:connection/a/0", InvocationEndpoint = "https://example.com", HttpMethod = "POST" },
        new CreateEndpointRequest
        {
            Name = "a",
            EventBuses = [new() { EventBusArn = $"{Events}:event-bus/a" }, new() { EventBusArn = "arn:aws:events:eu-west-1:000000000000:event-bus/a" }],
            RoutingConfig = new()
            {
                FailoverConfig = new() { Primary = new() { HealthCheck = "arn:aws:route53:::healthcheck/a" }, Secondary = new() { Route = "eu-west-1" } },
            },
        },
        new CreatePartnerEventSourceRequest { Name = Partner, Account = "111122223333" },
        new DeletePartnerEventSourceRequest { Name = Partner, Account = "111122223333" },
        new ActivateEventSourceRequest { Name = Partner },
        new DeactivateEventSourceRequest { Name = Partner },
        new DescribeEventSourceRequest { Name = Partner },
        new DescribePartnerEventSourceRequest { Name = Partner },
        new ListPartnerEventSourceAccountsRequest { EventSourceName = Partner },
        new ListPartnerEventSourcesRequest { NamePrefix = Partner },
        new StartReplayRequest
        {
            ReplayName = "a",
            EventSourceArn = $"{Events}:archive/a",
            EventStartTime = DateTime.UnixEpoch,
            EventEndTime = DateTime.UnixEpoch.AddDays(1),
            Destination = new() { Arn = $"{Events}:event-bus/default" },
        },
        new BatchGetItemRequest { RequestItems = new() { ["items"] = new() { Keys = [Item] } } },
        new BatchWriteItemRequest { RequestItems = new() { ["items"] = [new WriteRequest(new PutRequest(Item))] } },
        new CreateTableRequest("more", [new KeySchemaElement("id", KeyType.HASH)])
        {
            AttributeDefinitions = [new AttributeDefinition("id", ScalarAttributeType.S)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
        },
        new DeleteBackupRequest { BackupArn = Backup },
        new DescribeBackupRequest { BackupArn = Backup },
        new DescribeExportRequest { ExportArn = "arn:aws:dynamodb:us-east-1:000000000000:table/items/export/01700000000000-0123abcd" },
        new DescribeImportRequest { ImportArn = "arn:aws:dynamodb:us-east-1:000000000000:table/items/import/01700000000000-0123abcd" },
        new ExecuteStatementRequest { Statement = "SELECT * FROM items" },
        new ExecuteTransactionRequest { TransactStatements = [new() { Statement = "INSERT INTO items VALUE {'id': 'a'}" }] },
        new QueryRequest { TableName = "items", KeyConditionExpression = "id = :id", ExpressionAttributeValues = new() { [":id"] = new("a") } },
        new RestoreTableFromBackupRequest { BackupArn = Backup, TargetTableName = "more" },
        new RestoreTableToPointInTimeRequest { SourceTableName = "items", TargetTableName = "more", UseLatestRestorableTime = true },
        new SearchVectorsRequest { TableName = "items", IndexName = "vectors", SearchVector = [new() { N = "1" }], TopK = 1 },
        new TransactWriteItemsRequest { TransactItems = [new() { Put = new() { TableName = "items", Item = Item } }] },
        new Amazon.DynamoDBStreams.Model.GetShardIteratorRequest { StreamArn = _streamArn, ShardId = "shardId-00000000000000000000-00000000", ShardIteratorType = Amazon.DynamoDBStreams.ShardIteratorType.LATEST },
        new DeleteObjectsRequest { BucketName = Bucket, Objects = [new() { Key = "a-key" }] },
        new PutBucketAccelerateConfigurationRequest { BucketName = Bucket, AccelerateConfiguration = new() { Status = Amazon.S3.BucketAccelerateStatus.Enabled } },
        new PutBucketRequestPaymentRequest { BucketName = Bucket, RequestPaymentConfiguration = new() { Payer = "Requester" } },
        new PutBucketTaggingRequest { BucketName = Bucket, TagSet = [new Tag { Key = "a", Value = "b" }] },
        new PutBucketVersioningRequest { BucketName = Bucket, VersioningConfig = new() { Status = Amazon.S3.VersionStatus.Enabled } },
        new PutBucketAbacRequest { BucketName = Bucket, AbacStatus = new() { Status = Amazon.S3.BucketAbacStatus.Enabled } },
        new PutBucketIntelligentTieringConfigurationRequest
        {
            BucketName = Bucket,
            IntelligentTieringId = "a",
            IntelligentTieringConfiguration = new()
            {
                IntelligentTieringId = "a",
                Status = Amazon.S3.IntelligentTieringStatus.Enabled,
                Tierings = [new() { Days = 90, AccessTier = Amazon.S3.IntelligentTieringAccessTier.ARCHIVE_ACCESS }],
            },
        },
        new PutCORSConfigurationRequest { BucketName = Bucket, Configuration = new() { Rules = [new() { AllowedMethods = ["GET"], AllowedOrigins = ["*"] }] } },
        new PutObjectLockConfigurationRequest { BucketName = Bucket, ObjectLockConfiguration = new() { ObjectLockEnabled = Amazon.S3.ObjectLockEnabled.Enabled } },
        new PutObjectLegalHoldRequest { BucketName = Bucket, Key = "a-key", LegalHold = new() { Status = Amazon.S3.ObjectLockLegalHoldStatus.On } },
        new RestoreObjectRequest { BucketName = Bucket, Key = "a-key", Days = 1 },
        new UploadPartRequest { BucketName = Bucket, Key = "a-key", UploadId = "a", PartNumber = 1, InputStream = new MemoryStream([1]) },
        new SelectObjectContentRequest
        {
            BucketName = Bucket,
            Key = "a-key",
            Expression = "SELECT * FROM S3Object",
            ExpressionType = Amazon.S3.ExpressionType.SQL,
            InputSerialization = new() { JSON = new() { JsonType = Amazon.S3.JsonType.Lines } },
            OutputSerialization = new() { JSON = new() },
        },
    ];

    private static Dictionary<string, AttributeValue> Item => new() { ["id"] = new("a") };

    /// <summary>A request, or a part of one, with the members its model requires.</summary>
    private object Filled(Type type, int depth)
    {
        var value = Activator.CreateInstance(type)!;
        foreach (var property in type.GetProperties().Where(property => property.SetMethod is { IsPublic: true } && property.GetIndexParameters().Length == 0))
        {
            if ((property.PropertyType == typeof(string) && Named(property.Name, type) is not null)
                || property.GetCustomAttribute<AWSPropertyAttribute>()?.Required == true)
            {
                property.SetValue(value, Sample(property.PropertyType, property.Name, type, depth));
            }
        }

        return value;
    }

    private object? Sample(Type type, string name, Type owner, int depth)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (type == typeof(string))
        {
            return Named(name, owner) ?? "sample";
        }

        if (type == typeof(AttributeValue))
        {
            return new AttributeValue("a");
        }

        if (typeof(ConstantClass).IsAssignableFrom(type))
        {
            return type.GetFields(BindingFlags.Public | BindingFlags.Static).First(field => field.FieldType == type).GetValue(null);
        }

        if (type.IsGenericType && Activator.CreateInstance(type) is IList list)
        {
            list.Add(Sample(type.GetGenericArguments()[0], name, owner, depth + 1));
            return list;
        }

        if (type.IsGenericType && Activator.CreateInstance(type) is IDictionary map)
        {
            map.Add("id", Sample(type.GetGenericArguments()[1], name, owner, depth + 1));
            return map;
        }

        return type == typeof(int) ? 1
            : type == typeof(MemoryStream) || type == typeof(Stream) ? new MemoryStream([1])
            : type.IsValueType ? Activator.CreateInstance(type)
            : depth < 5 ? Filled(type, depth + 1)
            : null;
    }

    /// <summary>What a member of this name holds, for one that names something that exists.</summary>
    private string? Named(string name, Type owner) => name switch
    {
        "QueueUrl" => "https://sqs.us-east-1.amazonaws.com/000000000000/orders",
        "QueueName" => "orders",
        "SourceArn" => "arn:aws:sqs:us-east-1:000000000000:orders",
        "TopicArn" => Topic,
        "SubscriptionArn" => _subscriptionArn,
        "ResourceArn" => owner.Namespace!.Contains("DynamoDB", StringComparison.Ordinal) ? _streamArn.Split("/stream/")[0] : Topic,
        "ResourceARN" => $"{Events}:event-bus/default",
        "TableName" or "GlobalTableName" => "items",
        "StreamArn" => _streamArn,
        "BucketName" or "SourceBucket" or "DestinationBucket" => Bucket,
        "Key" or "SourceKey" or "DestinationKey" => "a-key",
        _ => null,
    };

    /// <summary>The credentials of a user without a policy, once there is something in each service to act on.</summary>
    private async Task<AWSCredentials> PowerlessUserAsync()
    {
        using var sqs = _cloud.CreateSqsClient();
        using var sns = _cloud.CreateSnsClient();
        using var dynamo = _cloud.CreateDynamoDbClient();
        using var s3 = _cloud.CreateS3Client();
        using var iam = _cloud.CreateIamClient();
        await sqs.CreateQueueAsync("orders");
        await sns.CreateTopicAsync("news");
        _subscriptionArn = (await sns.SubscribeAsync(Topic, "sqs", "arn:aws:sqs:us-east-1:000000000000:orders")).SubscriptionArn;
        _streamArn = (await dynamo.CreateTableAsync(new CreateTableRequest
        {
            TableName = "items",
            KeySchema = [new KeySchemaElement("id", KeyType.HASH)],
            AttributeDefinitions = [new AttributeDefinition("id", ScalarAttributeType.S)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            StreamSpecification = new StreamSpecification { StreamEnabled = true, StreamViewType = StreamViewType.KEYS_ONLY },
        })).TableDescription.LatestStreamArn;
        await s3.PutBucketAsync(Bucket);
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = Bucket, Key = "a-key", ContentBody = "x" });

        await iam.CreateUserAsync(new CreateUserRequest("alice"));
        var key = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = "alice" })).AccessKey;
        return new BasicAWSCredentials(key.AccessKeyId, key.SecretAccessKey);
    }
}
