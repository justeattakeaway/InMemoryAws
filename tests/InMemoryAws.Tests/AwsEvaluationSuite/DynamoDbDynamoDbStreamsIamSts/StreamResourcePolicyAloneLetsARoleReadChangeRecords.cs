// Translated from behavioral/dynamodb__dynamodbstreams__iam__sts/check_stream_resource_policy_alone_lets_a_role_read_change_records.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.DynamoDBStreams;
using Amazon.DynamoDBStreams.Model;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using AttributeValue = Amazon.DynamoDBv2.Model.AttributeValue;
using IamTag = Amazon.IdentityManagement.Model.Tag;
using KeySchemaElement = Amazon.DynamoDBv2.Model.KeySchemaElement;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbDynamoDbStreamsIamSts;

/// <summary>dynamodb__dynamodbstreams__iam__sts.stream-resource-policy-alone-lets-a-role-read-change-records</summary>
[Category("AwsEvaluationSuite")]
public sealed class StreamResourcePolicyAloneLetsARoleReadChangeRecords
{
    private static readonly List<IamTag> Label = [new IamTag { Key = "sim2real", Value = "stream-rbp-grants-reads" }];
    private static readonly List<string> StreamReads = ["dynamodb:DescribeStream", "dynamodb:GetShardIterator", "dynamodb:GetRecords"];

    /// <summary>
    /// A resource policy on a stream ARN alone lets a role with no identity policy read that stream's
    /// change records, while a sibling stream without one and the parent table stay denied. Reference:
    /// https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/rbac-examples.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb__dynamodbstreams__iam__sts.stream-resource-policy-alone-lets-a-role-read-change-records")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var granted = await StreamTable(ctx, ddb, FidelityContext.UniqueName("sim2real-xsvc-srbp-"));
        var sibling = await StreamTable(ctx, ddb, FidelityContext.UniqueName("sim2real-xsvc-srbp-"));
        var tableArn = granted.TableArn;
        var streamArn = granted.LatestStreamArn;
        var otherStream = sibling.LatestStreamArn;

        foreach (var desc in new[] { granted, sibling })
        {
            await ddb.PutItemAsync(new PutItemRequest
            {
                TableName = desc.TableName,
                Item = new Dictionary<string, AttributeValue> { ["id"] = S("parcel-7"), ["weight"] = N("42") },
            });
        }

        var role = FidelityContext.UniqueName("sim2real-xsvc-srbp-reader-");
        JsonNode? trust = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{ctx.Account}:root" },
                ["Action"] = "sts:AssumeRole",
            }),
        };
        var roleArn = (await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = role, AssumeRolePolicyDocument = Dumps(trust), Tags = Label })).Role.Arn;
        ctx.OnCleanup(() => DropRole(iam, role));

        JsonNode? policy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Sid"] = "ReaderRole",
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = roleArn },
                ["Action"] = ToJson(StreamReads),
                ["Resource"] = streamArn,
            }),
        };
        ctx.OnCleanup(() => DropStreamPolicy(ddb, streamArn));
        var put = await OnceValid(
            () => ddb.PutResourcePolicyAsync(new PutResourcePolicyRequest { ResourceArn = streamArn, Policy = Dumps(policy) }),
            Remaining(ctx, 90.0));
        var served = await ServedRevision(ddb, streamArn, Remaining(ctx, 60.0));
        Ensure(served == put.RevisionId, "GetResourcePolicy on the stream serves a revision other than the one the put returned");

        var session = await OnceAllowed(
            () => sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = "stream-reader" }),
            Remaining(ctx, 120.0),
            "AssumeRole on the new reader role");
        var keys = session.Credentials;
        var creds = keys;
        var readerStreams = ctx.DynamoStreamsClient(credentials: creds);
        var readerDdb = ctx.DynamoClient(credentials: creds);
        var names = new Dictionary<string, string>
        {
            [streamArn] = "<stream>",
            [otherStream] = "<sibling-stream>",
            [tableArn] = "<table>",
            [session.AssumedRoleUser.Arn] = "<session>",
        };

        await OnceAllowed(
            () => readerStreams.DescribeStreamAsync(new DescribeStreamRequest { StreamArn = streamArn }),
            Remaining(ctx, 240.0),
            "DescribeStream on the policied stream");
        var records = await ChangeRecords(readerStreams, streamArn);
        var images = records.Select(r => (r.Dynamodb.NewImage ?? [])).ToList();
        Ensure(
            Py.Equal(
                images,
                new List<Dictionary<string, AttributeValue>>
                {
                    new Dictionary<string, AttributeValue>
                    {
                        ["id"] = new AttributeValue { S = "parcel-7" },
                        ["weight"] = new AttributeValue { N = "42" },
                    },
                }),
            $"the role read new images {Py.Repr(images)} from the stream; expected the one written item");
        Ensure(
            (records.Select(r => r.EventName.Value).ToList()).SequenceEqual(["INSERT"]),
            $"stream event names were {Py.Repr(records.Select(r => r.EventName.Value).ToList())}, expected ['INSERT']");

        var (code, msg) = await Denial(() => readerStreams.DescribeStreamAsync(new DescribeStreamRequest { StreamArn = otherStream }));
        msg = Scrub(msg, names);
        var want = "User: <session> is not authorized to perform: dynamodb:DescribeStream on resource: <sibling-stream> because no identity-based policy allows the dynamodb:DescribeStream action";
        Ensure(
            (code, msg) == ("AccessDeniedException", want),
            $"DescribeStream on the stream with no policy gave {code} {Py.Repr(msg)}; expected AccessDeniedException {Py.Repr(want)}");

        (code, msg) = await Denial(() => readerDdb.GetItemAsync(new GetItemRequest
        {
            TableName = granted.TableName,
            Key = new Dictionary<string, AttributeValue> { ["id"] = S("parcel-7") },
            ConsistentRead = true,
        }));
        msg = Scrub(msg, names);
        want = "User: <session> is not authorized to perform: dynamodb:GetItem on resource: <table> because no identity-based policy allows the dynamodb:GetItem action";
        Ensure(
            (code, msg) == ("AccessDeniedException", want),
            $"GetItem on the parent table as the role gave {code} {Py.Repr(msg)}; a stream policy must not reach the table, expected AccessDeniedException {Py.Repr(want)}");

        JsonNode? held = JsonNode.Parse(
            (await ddb.GetResourcePolicyAsync(new GetResourcePolicyRequest { ResourceArn = streamArn })).Policy)!["Statement"]![0];
        Ensure(
            (held!["Action"]!.AsArray().Select(x => x!.GetValue<string>()).Order(StringComparer.Ordinal).ToList()).SequenceEqual(StreamReads.Order(StringComparer.Ordinal).ToList()),
            $"the stream policy serves actions {Py.Repr(held!["Action"])}, expected {Py.Repr(StreamReads)}");
    }

    /// <summary>
    /// cap_s, or less when the runner has less time left (keeping a margin).
    /// </summary>
    private static double Remaining(FidelityContext ctx, double capS)
    {
        double? left = ctx.TimeLeftSeconds;
        return left is null ? capS : Math.Max(1.0, Math.Min(capS, left!.Value - 15.0));
    }

    /// <summary>
    /// (code, message) of the error call() raises; succeeding is an assertion failure.
    /// </summary>
    private static Task<(string Code, string Message)> Denial<T>(Func<Task<T>> call) =>
        IamFidelity.Error(call, outValue => $"expected an access denial, but the call returned {Py.Repr(outValue)}");

    /// <summary>
    /// text with each run-specific name swapped for its placeholder, in insertion order.
    /// </summary>
    private static string Scrub(string text, Dictionary<string, string> names)
    {
        foreach (var (value, mark) in (names.Select(x => (x.Key, x.Value))))
        {
            text = text.Replace(value, mark, StringComparison.Ordinal);
        }

        return text;
    }

    /// <summary>
    /// call() retried through AccessDenied while a new grant propagates (10 tries at most).
    /// </summary>
    private static async Task<T> OnceAllowed<T>(Func<Task<T>> call, double budgetS, string label)
    {
        var stop = FidelityTime.Monotonic() + budgetS;
        var wait = 1.0;

        foreach (var attempt in Enumerable.Range(0, 10))
        {
            try
            {
                return await call();
            }
            catch (AmazonServiceException exc)
            {
                var code = exc.ErrorCode;

                if (code is not ("AccessDenied" or "AccessDeniedException") || attempt == 9)
                {
                    throw;
                }

                if (FidelityTime.Monotonic() + wait > stop)
                {
                    throw Fail($"{label} was still denied ({code}) after {budgetS:F0}s");
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(wait));
            wait = Math.Min(wait * 2, 30.0);
        }

        throw Fail($"{label} never became allowed");
    }

    /// <summary>
    /// call() retried while IAM does not yet resolve a just-created role named as principal.
    /// </summary>
    private static async Task<PutResourcePolicyResponse> OnceValid(Func<Task<PutResourcePolicyResponse>> call, double budgetS)
    {
        var stop = FidelityTime.Monotonic() + budgetS;
        var wait = 2.0;

        foreach (var attempt in Enumerable.Range(0, 10))
        {
            try
            {
                return await call();
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "ValidationException" || attempt == 9)
                {
                    throw;
                }

                if (FidelityTime.Monotonic() + wait > stop)
                {
                    throw;
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(wait));
            wait = Math.Min(wait * 2, 16.0);
        }

        throw Fail("PutResourcePolicy never accepted the new role as principal");
    }

    /// <summary>
    /// The RevisionId GetResourcePolicy serves once the policy put has applied.
    /// </summary>
    private static async Task<string> ServedRevision(AmazonDynamoDBClient ddb, string arn, double budgetS)
    {
        var stop = FidelityTime.Monotonic() + budgetS;

        while (true)
        {
            try
            {
                return (await ddb.GetResourcePolicyAsync(new GetResourcePolicyRequest { ResourceArn = arn })).RevisionId;
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "PolicyNotFoundException")
                {
                    throw;
                }
            }

            if (FidelityTime.Monotonic() > stop)
            {
                throw Fail($"the stream policy was not served within {budgetS:F0}s");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2.0));
        }
    }

    /// <summary>
    /// Delete the table, waiting out a policy change still pending on its stream.
    /// </summary>
    private static async Task DropTable(AmazonDynamoDBClient ddb, string name)
    {
        var wait = 2.0;

        foreach (var attempt in Enumerable.Range(0, 10))
        {
            try
            {
                await ddb.DeleteTableAsync(new DeleteTableRequest { TableName = name });
                break;
            }
            catch (AmazonServiceException exc)
            {
                var code = exc.ErrorCode;

                if (code == "ResourceNotFoundException")
                {
                    return;
                }

                if (code != "ResourceInUseException" || attempt == 9)
                {
                    throw;
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(wait));
            wait = Math.Min(wait * 2, 15.0);
        }

        await ddb.WaitForTableNotExists(name, delaySeconds: 2, maxAttempts: 120);
    }

    /// <summary>
    /// Remove the stream's policy; a put moments earlier holds the resource in use briefly.
    /// </summary>
    private static async Task DropStreamPolicy(AmazonDynamoDBClient ddb, string arn)
    {
        var wait = 2.0;

        foreach (var attempt in Enumerable.Range(0, 8))
        {
            try
            {
                await ddb.DeleteResourcePolicyAsync(new DeleteResourcePolicyRequest { ResourceArn = arn });
                return;
            }
            catch (AmazonServiceException exc)
            {
                var code = exc.ErrorCode;

                if (code is "PolicyNotFoundException" or "ResourceNotFoundException")
                {
                    return;
                }

                if (code != "ResourceInUseException" || attempt == 7)
                {
                    throw;
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(wait));
            wait = Math.Min(wait * 2, 10.0);
        }
    }

    private static async Task DropRole(AmazonIdentityManagementServiceClient iam, string name)
    {
        await (Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = name }), "NoSuchEntity"))();
    }

    /// <summary>
    /// Every record currently readable from the stream, walking each shard from its start.
    /// </summary>
    private static async Task<List<Record>> ChangeRecords(AmazonDynamoDBStreamsClient streams, string streamArn)
    {
        var shards = ((await streams.DescribeStreamAsync(new DescribeStreamRequest { StreamArn = streamArn })).StreamDescription.Shards ?? []);
        List<Record> found = [];

        foreach (var shard in shards)
        {
            var it = (await streams.GetShardIteratorAsync(new GetShardIteratorRequest
            {
                StreamArn = streamArn,
                ShardId = shard.ShardId,
                ShardIteratorType = "TRIM_HORIZON",
            })).ShardIterator;
            // an open shard can answer an empty page before its records
            foreach (var _ in Enumerable.Range(0, 3))
            {
                if (string.IsNullOrEmpty(it))
                {
                    break;
                }

                var page = await streams.GetRecordsAsync(new GetRecordsRequest { ShardIterator = it, Limit = 100 });
                found.AddRange((page.Records ?? []));
                it = page.NextShardIterator;
            }
        }

        return found;
    }

    /// <summary>
    /// A NEW_IMAGE-streamed on-demand table, deleted at cleanup; returns its description.
    /// </summary>
    private static async Task<TableDescription> StreamTable(FidelityContext ctx, AmazonDynamoDBClient ddb, string name)
    {
        var desc = (await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = name,
            BillingMode = "PAY_PER_REQUEST",
            AttributeDefinitions = [new AttributeDefinition { AttributeName = "id", AttributeType = "S" }],
            KeySchema = [new KeySchemaElement { AttributeName = "id", KeyType = "HASH" }],
            StreamSpecification = new StreamSpecification { StreamEnabled = true, StreamViewType = "NEW_IMAGE" },
            Tags = DynamoTags(Label),
        })).TableDescription;
        ctx.OnCleanup(() => DropTable(ddb, name));
        await ddb.WaitForTableExists(name, delaySeconds: 2, maxAttempts: 90);
        return desc;
    }
}
