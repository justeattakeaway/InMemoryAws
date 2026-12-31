// Translated from behavioral/dynamodb__dynamodbstreams__iam__sts/check_stream_resource_policy_without_get_records_read_denied.py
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
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using AttributeValue = Amazon.DynamoDBv2.Model.AttributeValue;
using IamTag = Amazon.IdentityManagement.Model.Tag;
using KeySchemaElement = Amazon.DynamoDBv2.Model.KeySchemaElement;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbDynamoDbStreamsIamSts;

/// <summary>dynamodb__dynamodbstreams__iam__sts.stream-resource-policy-without-get-records-read-denied</summary>
[Category("AwsEvaluationSuite")]
public sealed class StreamResourcePolicyWithoutGetRecordsReadDenied
{
    private static readonly List<IamTag> Label = [new IamTag { Key = "sim2real", Value = "stream-rbp-get-records-denied" }];
    private static readonly List<string> StreamReads = ["dynamodb:DescribeStream", "dynamodb:GetShardIterator", "dynamodb:GetRecords"];
    private static readonly List<string> NoRecords = ["dynamodb:DescribeStream", "dynamodb:GetShardIterator"];

    /// <summary>
    /// A stream policy granting a role DescribeStream and GetShardIterator but not GetRecords lets it open
    /// a shard iterator yet refuses the read; a twin stream whose policy adds GetRecords serves it.
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/rbac-examples.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb__dynamodbstreams__iam__sts.stream-resource-policy-without-get-records-read-denied")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var partial = await StreamTable(ctx, ddb, FidelityContext.UniqueName("sim2real-xsvc-srbp-gr-"));
        var full = await StreamTable(ctx, ddb, FidelityContext.UniqueName("sim2real-xsvc-srbp-gr-"));
        var item = new Dictionary<string, AttributeValue>
        {
            ["id"] = new AttributeValue { S = "crate-3" },
            ["count"] = new AttributeValue { N = "9" },
        };

        foreach (var desc in new[] { partial, full })
        {
            await ddb.PutItemAsync(new PutItemRequest { TableName = desc.TableName, Item = item });
        }

        var role = FidelityContext.UniqueName("sim2real-xsvc-srbp-gr-role-");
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

        var streams = new[]
        {
            (partial.LatestStreamArn, NoRecords),
            (full.LatestStreamArn, StreamReads),
        };

        foreach (var (arn, actions) in streams)
        {
            JsonNode? doc = new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Principal"] = new JsonObject { ["AWS"] = roleArn },
                    ["Action"] = ToJson(actions),
                    ["Resource"] = arn,
                }),
            };
            ctx.OnCleanup(() => DropStreamPolicy(ddb, arn));
            var put = await OnceValid(
                () => ddb.PutResourcePolicyAsync(new PutResourcePolicyRequest { ResourceArn = arn, Policy = Dumps(doc) }),
                Remaining(ctx, 90.0));
            Ensure(
                await ServedRevision(ddb, arn, Remaining(ctx, 60.0)) == put.RevisionId,
                "GetResourcePolicy serves a revision other than the one the put returned");
        }

        var session = await OnceAllowed(
            () => sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = "iterator-only" }),
            Remaining(ctx, 120.0),
            "AssumeRole on the new role");
        var keys = session.Credentials;
        var reader = ctx.DynamoStreamsClient(credentials: keys);
        var partialArn = partial.LatestStreamArn;
        var fullArn = full.LatestStreamArn;
        var names = new Dictionary<string, string> { [partialArn] = "<stream>", [session.AssumedRoleUser.Arn] = "<session>" };

        foreach (var arn in new[] { partialArn, fullArn })
        {
            await OnceAllowed(
                () => reader.DescribeStreamAsync(new DescribeStreamRequest { StreamArn = arn }),
                Remaining(ctx, 240.0),
                "DescribeStream on a policied stream");
        }

        var got = await NewImages(reader, fullArn);
        Ensure(
            Py.Equal(got, new List<Dictionary<string, AttributeValue>> { item }),
            $"GetRecords on the fully granted twin returned images {Py.Repr(got)}");

        var iterator = (await Iterators(reader, partialArn))[0];
        Ensure(!string.IsNullOrEmpty(iterator), "GetShardIterator on the stream granting it returned no iterator");
        var (code, msg) = await Denial(() => reader.GetRecordsAsync(new GetRecordsRequest { ShardIterator = iterator, Limit = 100 }));
        msg = Scrub(msg, names);
        var want = "User: <session> is not authorized to perform: dynamodb:GetRecords on resource: <stream> because no identity-based policy allows the dynamodb:GetRecords action";
        Ensure(
            (code, msg) == ("AccessDeniedException", want),
            $"GetRecords on the stream whose policy omits it gave {code} {Py.Repr(msg)}; expected AccessDeniedException {Py.Repr(want)}");

        var owner = ctx.DynamoStreams;
        var held = await NewImages(owner, partialArn);
        Ensure(
            Py.Equal(held, new List<Dictionary<string, AttributeValue>> { item }),
            $"the stream the role could not read holds images {Py.Repr(held)}, expected the written item");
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
    /// A TRIM_HORIZON iterator for each shard the stream lists.
    /// </summary>
    private static async Task<List<string>> Iterators(AmazonDynamoDBStreamsClient streams, string streamArn)
    {
        var shards = ((await streams.DescribeStreamAsync(new DescribeStreamRequest { StreamArn = streamArn })).StreamDescription.Shards ?? []);
        Ensure(shards.Count > 0, "the stream lists no shards");

        var found = new List<string>();
        foreach (var sh in shards)
        {
            found.Add((await streams.GetShardIteratorAsync(new GetShardIteratorRequest
            {
                StreamArn = streamArn,
                ShardId = sh.ShardId,
                ShardIteratorType = "TRIM_HORIZON",
            })).ShardIterator);
        }

        return found;
    }

    /// <summary>
    /// The NewImage of every record in the first three pages of each shard.
    /// </summary>
    private static async Task<List<Dictionary<string, Amazon.DynamoDBStreams.Model.AttributeValue>>> NewImages(AmazonDynamoDBStreamsClient streams, string streamArn)
    {
        List<Dictionary<string, Amazon.DynamoDBStreams.Model.AttributeValue>> images = [];

        foreach (var first in await Iterators(streams, streamArn))
        {
            var it = first;

            // an open shard can answer an empty page before its records
            foreach (var _ in Enumerable.Range(0, 3))
            {
                if (string.IsNullOrEmpty(it))
                {
                    break;
                }

                var page = await streams.GetRecordsAsync(new GetRecordsRequest { ShardIterator = it, Limit = 100 });
                images.AddRange((page.Records ?? []).Select(r => r.Dynamodb.NewImage ?? []));
                it = page.NextShardIterator;
            }
        }

        return images;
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
