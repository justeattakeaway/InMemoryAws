// Translated from behavioral/dynamodb__iam__sts/check_xsvc_dynamodb_2_attributes_select_specific_full_item_read_denied.py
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

/// <summary>dynamodb__iam__sts.xsvc-dynamodb-2-attributes-select-specific-full-item-read-denied</summary>
[Category("AwsEvaluationSuite")]
public sealed class XsvcDynamodb2AttributesSelectSpecificFullItemReadDenied
{
    private const string Check = "xsvc-dynamodb-2-attributes-select-specific-full-item-read-denied";

    private const string ErrAccessDenied = "AccessDeniedException";
    private const string SessionAttribution = "no session policy allows";

    private const string Allowed = "tenant-allowed";
    private const string Other = "tenant-other";
    private static readonly List<string> Visible = ["pk", "sk", "pub"];

    private const string Prefix = "sim2real-xsvc-";

    /// <summary>
    /// A session policy on dynamodb:Attributes and Select=SPECIFIC_ATTRIBUTES allows only projections.
    /// Projected GetItem, Query and BatchGetItem succeed; full reads, a hidden-attribute projection and
    /// Select=ALL_ATTRIBUTES are AccessDeniedException, and the stored item is unchanged.
    /// </summary>
    [Test]
    [DisplayName("dynamodb__iam__sts.xsvc-dynamodb-2-attributes-select-specific-full-item-read-denied")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var iam = ctx.Iam;
        var caller = await ctx.Sts.GetCallerIdentityAsync(new GetCallerIdentityRequest());
        var partition = caller.Arn.Split(":").ToList()[1];
        var account = caller.Account;

        var table = FidelityContext.UniqueName($"{Prefix}attr-");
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
        var fullItem = new Dictionary<string, AttributeValue>(Key(Allowed, "1")) { ["pub"] = S("public-value"), ["secret"] = S("hidden-value") };
        await ddb.PutItemAsync(new PutItemRequest { TableName = table, Item = fullItem });
        await ddb.PutItemAsync(new PutItemRequest
        {
            TableName = table,
            Item = new Dictionary<string, AttributeValue>(Key(Other, "1")) { ["pub"] = S("p"), ["secret"] = S("s") },
        });

        var role = FidelityContext.UniqueName($"{Prefix}attr-");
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

        // A ProjectionExpression with no Select satisfies StringEquals on dynamodb:Select: AWS derives
        // the Select and Attributes condition keys from the request itself.
        JsonNode? sessionPolicy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = new JsonArray("dynamodb:GetItem", "dynamodb:Query", "dynamodb:BatchGetItem"),
                ["Resource"] = tableArn,
                ["Condition"] = new JsonObject
                {
                    ["ForAllValues:StringEquals"] = new JsonObject
                    {
                        ["dynamodb:LeadingKeys"] = new JsonArray((JsonNode?)Allowed),
                        ["dynamodb:Attributes"] = ToJson(Visible),
                    },
                    ["StringEquals"] = new JsonObject { ["dynamodb:Select"] = "SPECIFIC_ATTRIBUTES" },
                },
            }),
        };
        var (s, principal) = await SessionClient(ctx, roleArn, sessionPolicy?.DeepClone());
        var proj = "pk, sk, pub";
        Dictionary<string, AttributeValue> visibleItem = (fullItem.Select(x => (x.Key, x.Value))).Where(pair => Visible.Contains(pair.Item1)).ToDictionary(pair => pair.Item1, pair => pair.Item2);

        async Task AssertDenied<T>(string op, Func<Task<T>> fn, string action)
        {
            var (code, msg) = await Denied(fn);
            Ensure(code == ErrAccessDenied, $"{op}: expected {Py.Repr(ErrAccessDenied)}, got {Py.Repr(code)} ({Py.Repr(msg)})");
            Ensure(
                msg.Contains(SessionAttribution, StringComparison.Ordinal),
                $"{op}: denial should be attributed to the session policy, got {Py.Repr(msg)}");
            var expectedMsg = $"User: {principal} is not authorized to perform: dynamodb:{action} on resource: {tableArn} because {SessionAttribution} the dynamodb:{action} action";
            Ensure(msg == expectedMsg, $"{op}: expected {Py.Repr(expectedMsg)}, got {Py.Repr(msg)}");
        }

        // --- GetItem: projected read allowed (positive control), full read denied ----------------
        var got = await RetryDenied(
            () => s.GetItemAsync(new GetItemRequest
            {
                TableName = table,
                Key = Key(Allowed, "1"),
                ProjectionExpression = proj,
                ConsistentRead = true,
            }),
            BudgetS(ctx, 90.0),
            description: "projected GetItem on the allowed partition");
        Ensure(
            Py.Equal((got.Item ?? []), visibleItem),
            $"projected GetItem returned {Py.Repr((got.Item ?? []))}, expected exactly {Py.Repr(visibleItem)}");
        await AssertDenied("GetItem(full item)", () => s.GetItemAsync(new GetItemRequest { TableName = table, Key = Key(Allowed, "1") }), "GetItem");
        await AssertDenied(
            "GetItem(projects hidden attribute)",
            () => s.GetItemAsync(new GetItemRequest { TableName = table, Key = Key(Allowed, "1"), ProjectionExpression = "pk, secret" }),
            "GetItem");
        await AssertDenied(
            "GetItem(projected, other partition)",
            () => s.GetItemAsync(new GetItemRequest { TableName = table, Key = Key(Other, "1"), ProjectionExpression = proj }),
            "GetItem");

        // --- Query: Select=SPECIFIC_ATTRIBUTES allowed, ALL_ATTRIBUTES / default denied ----------
        var q = await s.QueryAsync(new QueryRequest
        {
            TableName = table,
            KeyConditionExpression = "pk = :p",
            ExpressionAttributeValues = new Dictionary<string, AttributeValue> { [":p"] = S(Allowed) },
            Select = "SPECIFIC_ATTRIBUTES",
            ProjectionExpression = "pk, pub",
            ConsistentRead = true,
        });
        Ensure(
            Py.Equal(
                (q.Items ?? []),
                new List<Dictionary<string, AttributeValue>>
                {
                    new Dictionary<string, AttributeValue> { ["pk"] = S(Allowed), ["pub"] = S("public-value") },
                }),
            $"projected Query returned {Py.Repr((q.Items ?? []))}");
        await AssertDenied(
            "Query(Select=ALL_ATTRIBUTES)",
            () => s.QueryAsync(new QueryRequest
            {
                TableName = table,
                KeyConditionExpression = "pk = :p",
                ExpressionAttributeValues = new Dictionary<string, AttributeValue> { [":p"] = S(Allowed) },
                Select = "ALL_ATTRIBUTES",
            }),
            "Query");
        await AssertDenied(
            "Query(no projection)",
            () => s.QueryAsync(new QueryRequest
            {
                TableName = table,
                KeyConditionExpression = "pk = :p",
                ExpressionAttributeValues = new Dictionary<string, AttributeValue> { [":p"] = S(Allowed) },
            }),
            "Query");

        // --- BatchGetItem: projected allowed, full denied ----------------------------------------
        var bg = await s.BatchGetItemAsync(new BatchGetItemRequest
        {
            RequestItems = new Dictionary<string, KeysAndAttributes>
            {
                [table] = new KeysAndAttributes { Keys = [Key(Allowed, "1")], ProjectionExpression = proj, ConsistentRead = true },
            },
        });
        Ensure(
            Py.Equal((bg.Responses ?? []).GetValueOrDefault(table), new List<Dictionary<string, AttributeValue>> { visibleItem }),
            $"projected BatchGetItem returned {Py.Repr((bg.Responses ?? []))}");
        await AssertDenied(
            "BatchGetItem(full item)",
            () => s.BatchGetItemAsync(new BatchGetItemRequest
            {
                RequestItems = new Dictionary<string, KeysAndAttributes> { [table] = new KeysAndAttributes { Keys = [Key(Allowed, "1")] } },
            }),
            "BatchGetItem");

        // --- invariant: the hidden attribute was never removed, only hidden ----------------------
        var stored = ((await ddb.GetItemAsync(new GetItemRequest { TableName = table, Key = Key(Allowed, "1"), ConsistentRead = true })).Item ?? []);
        Ensure(Py.Equal(stored, fullItem), $"the stored item changed: {Py.Repr(stored)}");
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
