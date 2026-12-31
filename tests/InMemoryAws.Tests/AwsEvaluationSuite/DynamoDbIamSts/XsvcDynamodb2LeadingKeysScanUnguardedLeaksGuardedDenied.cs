// Translated from behavioral/dynamodb__iam__sts/check_xsvc_dynamodb_2_leading_keys_scan_unguarded_leaks_guarded_denied.py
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

/// <summary>dynamodb__iam__sts.xsvc-dynamodb-2-leading-keys-scan-unguarded-leaks-guarded-denied</summary>
[Category("AwsEvaluationSuite")]
public sealed class XsvcDynamodb2LeadingKeysScanUnguardedLeaksGuardedDenied
{
    private const string Check = "xsvc-dynamodb-2-leading-keys-scan-unguarded-leaks-guarded-denied";

    private const string ErrAccessDenied = "AccessDeniedException";
    private const string SessionAttribution = "no session policy allows";

    private const string Allowed = "tenant-allowed";
    private const string Other = "tenant-other";

    private const string Prefix = "sim2real-xsvc-";

    /// <summary>
    /// Scan and key-less PartiQL SELECT carry no LeadingKeys, so ForAllValues alone lets them read all.
    /// That session is still denied GetItem on the other partition; adding a Null guard in the next session
    /// denies Scan and the SELECT while keyed reads on the allowed partition keep working.
    /// </summary>
    [Test]
    [DisplayName("dynamodb__iam__sts.xsvc-dynamodb-2-leading-keys-scan-unguarded-leaks-guarded-denied")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var iam = ctx.Iam;
        var caller = await ctx.Sts.GetCallerIdentityAsync(new GetCallerIdentityRequest());
        var partition = caller.Arn.Split(":").ToList()[1];
        var account = caller.Account;

        var table = FidelityContext.UniqueName($"{Prefix}lks-");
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

        var role = FidelityContext.UniqueName($"{Prefix}lks-");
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

        List<string> actions = ["dynamodb:GetItem", "dynamodb:Query", "dynamodb:Scan", "dynamodb:PartiQLSelect"];
        JsonNode? unguarded = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = ToJson(actions),
                ["Resource"] = tableArn,
                ["Condition"] = new JsonObject
                {
                    ["ForAllValues:StringEquals"] = new JsonObject { ["dynamodb:LeadingKeys"] = new JsonArray((JsonNode?)Allowed) },
                },
            }),
        };
        JsonNode? guarded = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = ToJson(actions),
                ["Resource"] = tableArn,
                ["Condition"] = new JsonObject
                {
                    ["ForAllValues:StringEquals"] = new JsonObject { ["dynamodb:LeadingKeys"] = new JsonArray((JsonNode?)Allowed) },
                    ["Null"] = new JsonObject { ["dynamodb:LeadingKeys"] = "false" },
                },
            }),
        };

        async Task<List<string>> ScanPks(AmazonDynamoDBClient client)
        {
            List<string> pks = [];
            var kw = new ScanRequest();

            while (true)
            {
                var page = await client.ScanAsync(
                    With(kw, r =>
                    {
                        r.TableName = table;
                        r.ConsistentRead = true;
                    }));
                pks.AddRange((page.Items ?? []).Select(i => i["pk"].S).ToList());

                if (page.LastEvaluatedKey is null)
                {
                    return pks.Order(StringComparer.Ordinal).ToList();
                }

                kw = new ScanRequest { ExclusiveStartKey = (page.LastEvaluatedKey ?? []) };
            }
        }

        async Task AssertDenied<T>(string op, Func<Task<T>> fn, string principal, string action)
        {
            var (code, msg) = await Denied(fn);
            Ensure(code == ErrAccessDenied, $"{op}: expected {Py.Repr(ErrAccessDenied)}, got {Py.Repr(code)} ({Py.Repr(msg)})");
            Ensure(
                msg.Contains(SessionAttribution, StringComparison.Ordinal),
                $"{op}: denial should be attributed to the session policy, got {Py.Repr(msg)}");
            var expectedMsg = $"User: {principal} is not authorized to perform: dynamodb:{action} on resource: {tableArn} because {SessionAttribution} the dynamodb:{action} action";
            Ensure(msg == expectedMsg, $"{op}: expected {Py.Repr(expectedMsg)}, got {Py.Repr(msg)}");
        }

        // --- Session 1: ForAllValues only ---------------------------------------------------------
        var (u, uPrincipal) = await SessionClient(ctx, roleArn, unguarded?.DeepClone());
        var got = await RetryDenied(
            () => u.GetItemAsync(new GetItemRequest { TableName = table, Key = Key(Allowed, "seed"), ConsistentRead = true }),
            BudgetS(ctx, 90.0),
            description: "GetItem on the allowed partition (unguarded session)");
        Ensure(Py.Equal((got.Item ?? []).GetValueOrDefault("v"), S($"{Allowed}-seed")), $"got {Py.Repr((got.Item ?? []))}");
        // The LeadingKeys condition is live in this session ...
        await AssertDenied(
            "GetItem(other, unguarded)",
            () => u.GetItemAsync(new GetItemRequest { TableName = table, Key = Key(Other, "seed") }),
            uPrincipal,
            "GetItem");
        // ... and yet a Scan, which carries no LeadingKeys, sees both partitions: ForAllValues over
        // an absent key evaluates TRUE.
        var leaked = await ScanPks(u);
        Ensure(
            leaked.SequenceEqual([Allowed, Other]),
            $"an unguarded ForAllValues LeadingKeys session should Scan every partition (empty-set semantics), got pks {Py.Repr(leaked)}");
        var full = await u.ExecuteStatementAsync(new ExecuteStatementRequest { Statement = $"SELECT * FROM \"{table}\"", ConsistentRead = true });
        Ensure(
            ((full.Items ?? []).Select(i => i["pk"].S)).Order(StringComparer.Ordinal).ToList().SequenceEqual([Allowed, Other]),
            $"an unguarded key-less PartiQL SELECT should return every partition, got {Py.Repr((full.Items ?? []))}");

        // --- Session 2: same role, ForAllValues + Null guard --------------------------------------
        var (g, gPrincipal) = await SessionClient(ctx, roleArn, guarded?.DeepClone());
        got = await g.GetItemAsync(new GetItemRequest { TableName = table, Key = Key(Allowed, "seed"), ConsistentRead = true });
        Ensure(
            Py.Equal((got.Item ?? []).GetValueOrDefault("v"), S($"{Allowed}-seed")),
            $"guarded session lost the allowed partition: {Py.Repr((got.Item ?? []))}");
        var q = await g.QueryAsync(new QueryRequest
        {
            TableName = table,
            KeyConditionExpression = "pk = :p",
            ExpressionAttributeValues = new Dictionary<string, AttributeValue> { [":p"] = S(Allowed) },
            ConsistentRead = true,
        });
        Ensure(((q.Items ?? []).Select(i => i["pk"].S).ToList()).SequenceEqual([Allowed]), $"guarded Query returned {Py.Repr((q.Items ?? []))}");
        await AssertDenied("Scan(guarded)", () => g.ScanAsync(new ScanRequest { TableName = table }), gPrincipal, "Scan");
        await AssertDenied(
            "ExecuteStatement(key-less SELECT, guarded)",
            () => g.ExecuteStatementAsync(new ExecuteStatementRequest { Statement = $"SELECT * FROM \"{table}\"" }),
            gPrincipal,
            "PartiQLSelect");
        await AssertDenied(
            "GetItem(other, guarded)",
            () => g.GetItemAsync(new GetItemRequest { TableName = table, Key = Key(Other, "seed") }),
            gPrincipal,
            "GetItem");

        // --- invariant: the table really holds both partitions (the leak was real data) -----------
        Ensure((await ScanPks(ddb)).SequenceEqual([Allowed, Other]), $"table contents changed: {Py.Repr(await ScanPks(ddb))}");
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
