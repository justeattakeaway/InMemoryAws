// Translated from behavioral/dynamodb__iam__sts/check_xsvc_dynamodb_2_leading_keys_session_policy_other_partition_denied.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using DynamoTag = Amazon.DynamoDBv2.Model.Tag;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbIamSts;

/// <summary>dynamodb__iam__sts.xsvc-dynamodb-2-leading-keys-session-policy-other-partition-denied</summary>
[Category("AwsEvaluationSuite")]
public sealed class XsvcDynamodb2LeadingKeysSessionPolicyOtherPartitionDenied
{
    private const string Check = "xsvc-dynamodb-2-leading-keys-session-policy-other-partition-denied";

    private const string ErrAccessDenied = "AccessDeniedException";
    // With a dynamodb:* identity policy, AWS attributes a LeadingKeys mismatch to the SESSION policy;
    // asserted so a denial raised by some other layer cannot satisfy the leg.
    private const string SessionAttribution = "no session policy allows";

    private const string Allowed = "tenant-allowed";
    private const string Other = "tenant-other";

    private const string Prefix = "sim2real-xsvc-";

    /// <summary>
    /// A LeadingKeys session policy confines one session to one partition across item and PartiQL APIs. The
    /// allowed key's reads and writes succeed and land; the other key, or any batch or transaction that
    /// includes it, is AccessDeniedException and writes nothing.
    /// </summary>
    [Test]
    [DisplayName("dynamodb__iam__sts.xsvc-dynamodb-2-leading-keys-session-policy-other-partition-denied")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var iam = ctx.Iam;
        var caller = await ctx.Sts.GetCallerIdentityAsync(new GetCallerIdentityRequest());
        var partition = caller.Arn.Split(":").ToList()[1];
        var account = caller.Account;

        var table = FidelityContext.UniqueName($"{Prefix}lk-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            KeySchema = 
            [
                new KeySchemaElement { AttributeName = "pk", KeyType = "HASH" },
                new KeySchemaElement { AttributeName = "sk", KeyType = "RANGE" },
            ],
            AttributeDefinitions = 
            [
                new AttributeDefinition { AttributeName = "pk", AttributeType = "S" },
                new AttributeDefinition { AttributeName = "sk", AttributeType = "S" },
            ],
            BillingMode = "PAY_PER_REQUEST",
            Tags = [new DynamoTag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(() => DeleteTable(ddb, table));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 60);
        var tableArn = (await ddb.DescribeTableAsync(new DescribeTableRequest { TableName = table })).Table.TableArn;

        foreach (var pk in new[] { Allowed, Other })
        {
            await ddb.PutItemAsync(new PutItemRequest
            {
                TableName = table,
                Item = new Dictionary<string, AttributeValue>(Key(pk, "seed")) { ["v"] = S($"{pk}-seed") },
            });
        }

        var role = FidelityContext.UniqueName($"{Prefix}lk-");
        JsonNode? trust = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:{partition}:iam::{account}:root" },
                ["Action"] = "sts:AssumeRole",
            }),
        };
        var roleArn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = role,
            AssumeRolePolicyDocument = Dumps(trust),
            Path = "/",
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role.Arn;
        ctx.OnCleanup(() => DeleteRole(iam, role));
        // The identity policy is deliberately BROAD: every narrowing below comes from the session.
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = role,
            PolicyName = "table-all",
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "dynamodb:*", ["Resource"] = tableArn }),
            }),
        });

        // The Null guard closes key-less reads, which ForAllValues alone would allow.
        JsonNode? sessionPolicy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = new JsonArray(
                    "dynamodb:GetItem",
                    "dynamodb:Query",
                    "dynamodb:BatchGetItem",
                    "dynamodb:BatchWriteItem",
                    "dynamodb:PutItem",
                    "dynamodb:TransactWriteItems",
                    "dynamodb:PartiQLSelect",
                    "dynamodb:PartiQLInsert"),
                ["Resource"] = tableArn,
                ["Condition"] = new JsonObject
                {
                    ["ForAllValues:StringEquals"] = new JsonObject { ["dynamodb:LeadingKeys"] = new JsonArray((JsonNode?)Allowed) },
                    ["Null"] = new JsonObject { ["dynamodb:LeadingKeys"] = "false" },
                },
            }),
        };
        var (s, principal) = await SessionClient(ctx, roleArn, sessionPolicy?.DeepClone());

        async Task<Dictionary<string, AttributeValue>?> AdminGet(string pk, string sk)
        {
            return (await ddb.GetItemAsync(new GetItemRequest { TableName = table, Key = Key(pk, sk), ConsistentRead = true })).Item;
        }

        async Task AssertDenied<T>(string op, Func<Task<T>> fn, string action)
        {
            var (code, msg) = await Denied(fn);
            Ensure(
                code == ErrAccessDenied,
                $"{op} on partition {Py.Repr(Other)} expected {Py.Repr(ErrAccessDenied)}, got {Py.Repr(code)} ({Py.Repr(msg)})");
            Ensure(
                msg.Contains(SessionAttribution, StringComparison.Ordinal),
                $"{op} denial should be attributed to the session policy (substring {Py.Repr(SessionAttribution)}), got {Py.Repr(msg)}");
            var expectedMsg = $"User: {principal} is not authorized to perform: dynamodb:{action} on resource: {tableArn} because {SessionAttribution} the dynamodb:{action} action";
            Ensure(msg == expectedMsg, $"{op}: expected {Py.Repr(expectedMsg)}, got {Py.Repr(msg)}");
        }

        // --- GetItem ------------------------------------------------------------------------------
        // Positive control first, with the bounded retry at first use of the role's permissions.
        var got = await RetryDenied(
            () => s.GetItemAsync(new GetItemRequest { TableName = table, Key = Key(Allowed, "seed"), ConsistentRead = true }),
            BudgetS(ctx, 90.0),
            description: "GetItem on the allowed partition");
        Ensure(
            Py.Equal((got.Item ?? []).GetValueOrDefault("v"), S($"{Allowed}-seed")),
            $"GetItem on the allowed partition returned {Py.Repr((got.Item ?? []))}");
        await AssertDenied("GetItem", () => s.GetItemAsync(new GetItemRequest { TableName = table, Key = Key(Other, "seed") }), "GetItem");

        // --- Query --------------------------------------------------------------------------------
        var q = await s.QueryAsync(new QueryRequest
        {
            TableName = table,
            KeyConditionExpression = "pk = :p",
            ExpressionAttributeValues = new Dictionary<string, AttributeValue> { [":p"] = S(Allowed) },
            ConsistentRead = true,
        });
        Ensure(
            ((q.Items ?? []).Select(i => i["pk"].S).ToList()).SequenceEqual([Allowed]),
            $"Query on the allowed partition returned {Py.Repr((q.Items ?? []))}");
        await AssertDenied(
            "Query",
            () => s.QueryAsync(new QueryRequest
            {
                TableName = table,
                KeyConditionExpression = "pk = :p",
                ExpressionAttributeValues = new Dictionary<string, AttributeValue> { [":p"] = S(Other) },
            }),
            "Query");

        // --- BatchGetItem -------------------------------------------------------------------------
        var bg = await s.BatchGetItemAsync(new BatchGetItemRequest
        {
            RequestItems = new Dictionary<string, KeysAndAttributes>
            {
                [table] = new KeysAndAttributes { Keys = [Key(Allowed, "seed")], ConsistentRead = true },
            },
        });
        Ensure(
            (((bg.Responses ?? []).GetValueOrDefault(table) ?? []).Select(i => i["v"].S).ToList()).SequenceEqual([$"{Allowed}-seed"]),
            $"BatchGetItem on the allowed partition returned {Py.Repr((bg.Responses ?? []))}");
        await AssertDenied(
            "BatchGetItem",
            () => s.BatchGetItemAsync(new BatchGetItemRequest
            {
                RequestItems = new Dictionary<string, KeysAndAttributes> { [table] = new KeysAndAttributes { Keys = [Key(Other, "seed")] } },
            }),
            "BatchGetItem");
        // One foreign key in the batch denies the WHOLE request, not just that key.
        await AssertDenied(
            "BatchGetItem(mixed)",
            () => s.BatchGetItemAsync(new BatchGetItemRequest
            {
                RequestItems = new Dictionary<string, KeysAndAttributes>
                {
                    [table] = new KeysAndAttributes { Keys = [Key(Allowed, "seed"), Key(Other, "seed")] },
                },
            }),
            "BatchGetItem");

        // --- BatchWriteItem -----------------------------------------------------------------------
        var bw = await s.BatchWriteItemAsync(new BatchWriteItemRequest
        {
            RequestItems = new Dictionary<string, List<WriteRequest>>
            {
                [table] = 
                [
                    new WriteRequest
                    {
                        PutRequest = new PutRequest { Item = new Dictionary<string, AttributeValue>(Key(Allowed, "bw")) { ["v"] = S("bw") } },
                    },
                ],
            },
        });
        Ensure((bw.UnprocessedItems ?? []).Count == 0, $"BatchWriteItem left {Py.Repr((bw.UnprocessedItems ?? []))}");
        Ensure(
            Py.Equal(await AdminGet(Allowed, "bw"), new Dictionary<string, AttributeValue>(Key(Allowed, "bw")) { ["v"] = S("bw") }),
            $"allowed BatchWriteItem did not land: {Py.Repr(await AdminGet(Allowed, "bw"))}");
        await AssertDenied(
            "BatchWriteItem",
            () => s.BatchWriteItemAsync(new BatchWriteItemRequest
            {
                RequestItems = new Dictionary<string, List<WriteRequest>>
                {
                    [table] = 
                    [
                        new WriteRequest
                        {
                            PutRequest = new PutRequest { Item = new Dictionary<string, AttributeValue>(Key(Other, "bw")) { ["v"] = S("bw") } },
                        },
                    ],
                },
            }),
            "BatchWriteItem");
        Ensure((await AdminGet(Other, "bw")) is null, $"denied BatchWriteItem still wrote {Py.Repr(await AdminGet(Other, "bw"))}");

        // --- TransactWriteItems -------------------------------------------------------------------
        await s.TransactWriteItemsAsync(new TransactWriteItemsRequest
        {
            TransactItems = 
            [
                new TransactWriteItem
                {
                    Put = new Put { TableName = table, Item = new Dictionary<string, AttributeValue>(Key(Allowed, "tx")) { ["v"] = S("tx") } },
                },
            ],
        });
        Ensure(
            Py.Equal(await AdminGet(Allowed, "tx"), new Dictionary<string, AttributeValue>(Key(Allowed, "tx")) { ["v"] = S("tx") }),
            $"allowed TransactWriteItems did not land: {Py.Repr(await AdminGet(Allowed, "tx"))}");
        await AssertDenied(
            "TransactWriteItems",
            () => s.TransactWriteItemsAsync(new TransactWriteItemsRequest
            {
                TransactItems = 
                [
                    new TransactWriteItem
                    {
                        Put = new Put { TableName = table, Item = new Dictionary<string, AttributeValue>(Key(Other, "tx")) { ["v"] = S("tx") } },
                    },
                ],
            }),
            "PutItem");
        Ensure((await AdminGet(Other, "tx")) is null, $"denied TransactWriteItems still wrote {Py.Repr(await AdminGet(Other, "tx"))}");
        // A transaction with one foreign item is refused as a unit: the allowed half must not land.
        await AssertDenied(
            "TransactWriteItems(mixed)",
            () => s.TransactWriteItemsAsync(new TransactWriteItemsRequest
            {
                TransactItems = 
                [
                    new TransactWriteItem
                    {
                        Put = new Put { TableName = table, Item = new Dictionary<string, AttributeValue>(Key(Allowed, "txm")) { ["v"] = S("txm") } },
                    },
                    new TransactWriteItem
                    {
                        Put = new Put { TableName = table, Item = new Dictionary<string, AttributeValue>(Key(Other, "txm")) { ["v"] = S("txm") } },
                    },
                ],
            }),
            "PutItem");
        Ensure((await AdminGet(Allowed, "txm")) is null, $"a denied transaction partially applied: {Py.Repr(await AdminGet(Allowed, "txm"))}");

        // --- ExecuteStatement (PartiQL SELECT and INSERT) -----------------------------------------
        var sel = await s.ExecuteStatementAsync(new ExecuteStatementRequest
        {
            Statement = $"SELECT * FROM \"{table}\" WHERE pk = ?",
            Parameters = [S(Allowed)],
            ConsistentRead = true,
        });
        Ensure(
            ((sel.Items ?? []).Select(i => i["sk"].S)).Order(StringComparer.Ordinal).ToList().SequenceEqual(["bw", "seed", "tx"]),
            $"PartiQL SELECT on the allowed partition returned {Py.Repr((sel.Items ?? []))}");
        Ensure(
            ((sel.Items ?? []).Select(i => i["pk"].S).ToHashSet()).SetEquals([Allowed]),
            $"PartiQL SELECT leaked another partition: {Py.Repr((sel.Items ?? []))}");
        await AssertDenied(
            "ExecuteStatement(SELECT)",
            () => s.ExecuteStatementAsync(new ExecuteStatementRequest
            {
                Statement = $"SELECT * FROM \"{table}\" WHERE pk = ?",
                Parameters = [S(Other)],
            }),
            "PartiQLSelect");
        await s.ExecuteStatementAsync(new ExecuteStatementRequest
        {
            Statement = $"INSERT INTO \"{table}\" VALUE {{'pk': ?, 'sk': 'pq'}}",
            Parameters = [S(Allowed)],
        });
        Ensure(
            Py.Equal(await AdminGet(Allowed, "pq"), Key(Allowed, "pq")),
            $"allowed PartiQL INSERT did not land: {Py.Repr(await AdminGet(Allowed, "pq"))}");
        await AssertDenied(
            "ExecuteStatement(INSERT)",
            () => s.ExecuteStatementAsync(new ExecuteStatementRequest
            {
                Statement = $"INSERT INTO \"{table}\" VALUE {{'pk': ?, 'sk': 'pq'}}",
                Parameters = [S(Other)],
            }),
            "PartiQLInsert");
        Ensure((await AdminGet(Other, "pq")) is null, $"denied PartiQL INSERT still wrote {Py.Repr(await AdminGet(Other, "pq"))}");

        // --- invariant: the foreign partition holds exactly its seed, untouched -------------------
        var otherRows = ((await ddb.QueryAsync(new QueryRequest
        {
            TableName = table,
            KeyConditionExpression = "pk = :p",
            ExpressionAttributeValues = new Dictionary<string, AttributeValue> { [":p"] = S(Other) },
            ConsistentRead = true,
        })).Items ?? []);
        Ensure(
            Py.Equal(
                otherRows,
                new List<Dictionary<string, AttributeValue>>
                {
                    new Dictionary<string, AttributeValue>(Key(Other, "seed")) { ["v"] = S($"{Other}-seed") },
                }),
            $"the denied partition was modified: {Py.Repr(otherRows)}");
    }

    /// <summary>
    /// A poll's timeout: cap_s, bounded by the runner's remaining time less 5 s so the poll fails with its
    /// own message.
    /// </summary>
    private static double BudgetS(FidelityContext ctx, double capS)
    {
        double? left = ctx.TimeLeftSeconds;
        return left is null ? capS : Math.Max(1.0, Math.Min(capS, left!.Value - 5.0));
    }

    /// <summary>
    /// Call fn(); return (code, message) of the ClientError it raises, or raise if it succeeds.
    /// </summary>
    private static Task<(string Code, string Message)> Denied<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"call was expected to be DENIED but succeeded: {Py.Repr(result)}");

    /// <summary>
    /// Retry fn() while it raises AccessDenied* -- IAM role/policy propagation exposes no condition to
    /// poll, so the bounded retry at first use IS the wait.
    /// </summary>
    private static async Task<T> RetryDenied<T>(Func<Task<T>> fn, double timeoutS = 90.0, double intervalS = 3.0, string description = "call")
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;

        while (true)
        {
            try
            {
                return await fn();
            }
            catch (AmazonServiceException exc)
            {
                var code = exc.ErrorCode;

                if (!code.StartsWith("AccessDenied", StringComparison.Ordinal) || FidelityTime.Monotonic() >= deadline)
                {
                    throw new FidelityAssertionException(
                        $"{description} still failing with {Py.Repr(code)} after {timeoutS}s: {Py.Repr(exc.Message)}",
                        exc);
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
        }
    }

    private static async Task DeleteRole(AmazonIdentityManagementServiceClient iam, string roleName)
    {
        try
        {
            foreach (var pname in ((await iam.ListRolePoliciesAsync(new ListRolePoliciesRequest { RoleName = roleName })).PolicyNames ?? []))
            {
                await iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = roleName, PolicyName = pname });
            }
        }
        catch (AmazonServiceException exc)
        {
            if (exc.ErrorCode != "NoSuchEntity")
            {
                throw;
            }
        }

        await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName });
    }

    private static async Task DeleteTable(AmazonDynamoDBClient ddb, string table)
    {
        var deadline = FidelityTime.Monotonic() + 180;

        while (true)
        {
            try
            {
                await ddb.DeleteTableAsync(new DeleteTableRequest { TableName = table });
                return;
            }
            catch (AmazonServiceException exc)
            {
                var code = exc.ErrorCode;

                if (code == "ResourceNotFoundException")
                {
                    return;
                }

                if (code != "ResourceInUseException" || FidelityTime.Monotonic() >= deadline)
                {
                    throw;
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>
    /// A DynamoDB client for a fresh session of `role_arn`, and the session's principal ARN.
    /// </summary>
    private static async Task<(AmazonDynamoDBClient, string)> SessionClient(FidelityContext ctx, string roleArn, JsonNode? sessionPolicy)
    {
        var sts = ctx.Sts;
        var assumed = await RetryDenied(
            () => sts.AssumeRoleAsync(new AssumeRoleRequest
            {
                RoleArn = roleArn,
                RoleSessionName = Py.Head(FidelityContext.UniqueName("sim2real-lk-"), 64),
                Policy = Dumps(sessionPolicy),
                DurationSeconds = 3600,
            }),
            BudgetS(ctx, 90.0),
            description: "sts:AssumeRole on the freshly created role");
        var creds = assumed.Credentials;
        var client = ctx.DynamoClient(credentials: creds);
        return (client, assumed.AssumedRoleUser.Arn);
    }

    private static Dictionary<string, AttributeValue> Key(string pk, string sk)
    {
        return new Dictionary<string, AttributeValue> { ["pk"] = S(pk), ["sk"] = S(sk) };
    }
}
