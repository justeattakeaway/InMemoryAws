// Translated from behavioral/dynamodb__iam__sts/check_table_arn_read_grant_does_not_reach_its_gsi_denied.py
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
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbIamSts;

/// <summary>dynamodb__iam__sts.table-arn-read-grant-does-not-reach-its-gsi-denied</summary>
[Category("AwsEvaluationSuite")]
public sealed class TableArnReadGrantDoesNotReachItsGsiDenied
{
    private static readonly List<string> Reads = ["dynamodb:GetItem", "dynamodb:BatchGetItem", "dynamodb:Query", "dynamodb:Scan"];
    private const string Gsi = "by-colour";
    private const string Policy = "reader";
    private static readonly List<IamTag> Tag = [new IamTag { Key = "sim2real", Value = "table-arn-grant-gsi" }];

    /// <summary>
    /// Read actions granted on a table's ARN alone serve the base table but deny Query and Scan on its
    /// global secondary index; a twin role also granted table/index/* reads the index. Reference:
    /// https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/read-only-permissions-on-table-items.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb__iam__sts.table-arn-read-grant-does-not-reach-its-gsi-denied")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var table = FidelityContext.UniqueName("sim2real-xsvc-gsiacl-");

        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            BillingMode = "PAY_PER_REQUEST",
            AttributeDefinitions = 
            [
                new AttributeDefinition { AttributeName = "id", AttributeType = "S" },
                new AttributeDefinition { AttributeName = "colour", AttributeType = "S" },
            ],
            KeySchema = [new KeySchemaElement { AttributeName = "id", KeyType = "HASH" }],
            GlobalSecondaryIndexes = 
            [
                new GlobalSecondaryIndex
                {
                    IndexName = Gsi,
                    KeySchema = [new KeySchemaElement { AttributeName = "colour", KeyType = "HASH" }],
                    Projection = new Projection { ProjectionType = "ALL" },
                },
            ],
            Tags = DynamoTags(Tag),
        });
        ctx.OnCleanup(() => DropTable(ddb, table));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);
        var tableArn = $"arn:aws:dynamodb:{ctx.Region}:{ctx.Account}:table/{table}";
        var indexArn = $"{tableArn}/index/{Gsi}";
        await ddb.PutItemAsync(new PutItemRequest
        {
            TableName = table,
            Item = new Dictionary<string, AttributeValue> { ["id"] = S("w1"), ["colour"] = S("teal") },
        });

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
        var readers = new Dictionary<string, (AmazonDynamoDBClient, string)>();

        foreach (var (label, resources) in new[]
        {
            ("table-only", new List<string> { tableArn }),
            ("with-index", new List<string> { tableArn, $"{tableArn}/index/*" }),
        })
        {
            var role = FidelityContext.UniqueName($"sim2real-xsvc-gsiacl-{label}-");
            await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = role, AssumeRolePolicyDocument = Dumps(trust), Tags = Tag });
            ctx.OnCleanup(() => DropRole(iam, role));
            JsonNode? doc = new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = ToJson(Reads), ["Resource"] = ToJson(resources) }),
            };
            await iam.PutRolePolicyAsync(new PutRolePolicyRequest { RoleName = role, PolicyName = Policy, PolicyDocument = Dumps(doc) });
            var arn = $"arn:aws:iam::{ctx.Account}:role/{role}";
            var assumed = await FirstSuccess(
                () => sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = arn, RoleSessionName = "gsi-reader" }),
                BudgetS(ctx, 120.0),
                $"AssumeRole on the {label} role");
            var creds = assumed.Credentials;
            readers[label] = (ctx.DynamoClient(credentials: creds), assumed.AssumedRoleUser.Arn);
        }

        var (narrow, principal) = readers["table-only"];
        var (wide, _) = readers["with-index"];
        var onIndex = new QueryRequest
        {
            TableName = table,
            IndexName = Gsi,
            KeyConditionExpression = "colour = :c",
            ExpressionAttributeValues = new Dictionary<string, AttributeValue> { [":c"] = S("teal") },
        };

        var baseValue = await FirstSuccess(
            () => narrow.QueryAsync(new QueryRequest
            {
                TableName = table,
                KeyConditionExpression = "id = :i",
                ExpressionAttributeValues = new Dictionary<string, AttributeValue> { [":i"] = S("w1") },
                ConsistentRead = true,
            }),
            BudgetS(ctx, 150.0),
            "Query on the base table through the table-only role");
        Ensure(
            ((baseValue.Items ?? []).Select(i => i["colour"].S).ToList()).SequenceEqual(["teal"]),
            $"base-table Query through the table-only role returned {Py.Repr((baseValue.Items ?? []))}");

        var deadline = FidelityTime.Monotonic() + BudgetS(ctx, 150.0);
        List<Dictionary<string, AttributeValue>> hits = ((await FirstSuccess(
            () => wide.QueryAsync(onIndex),
            BudgetS(ctx, 150.0),
            "index Query through the role granted table/index/*")).Items ?? []);

        while (hits.Count == 0)
        {
            Ensure(FidelityTime.Monotonic() < deadline, "the index never served the written item");
            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
            hits = ((await wide.QueryAsync(onIndex)).Items ?? []);
        }

        Ensure(
            (hits.Select(i => i["id"].S).ToList()).SequenceEqual(["w1"]),
            $"index Query through the role granted table/index/* returned {Py.Repr(hits)}");

        foreach (var (action, call) in new (string, Func<Task<object>>)[]
        {
            ("Query", async () => await narrow.QueryAsync(onIndex)),
            ("Scan", async () => await narrow.ScanAsync(new ScanRequest { TableName = table, IndexName = Gsi })),
        })
        {
            var (code, msg) = await Refusal(call);
            var masked = Masked(msg, new Dictionary<string, string> { [principal] = "<session>", [indexArn] = "<index>" });
            var want = $"User: <session> is not authorized to perform: dynamodb:{action} on resource: <index> because no identity-based policy allows the dynamodb:{action} action";
            Ensure(
                (code, masked) == ("AccessDeniedException", want),
                $"index {action} through the table-only role gave {code} {Py.Repr(masked)} (session and index ARNs masked), expected AccessDeniedException {Py.Repr(want)}");
        }

        var scanned = ((await narrow.ScanAsync(new ScanRequest { TableName = table, ConsistentRead = true })).Items ?? []);
        Ensure(
            (scanned.Select(i => i["id"].S).ToList()).SequenceEqual(["w1"]),
            $"after the index refusals a base-table Scan through the same role returned {Py.Repr(scanned)}");
    }

    /// <summary>
    /// cap_s, shortened to the runner's remaining time less a margin.
    /// </summary>
    private static double BudgetS(FidelityContext ctx, double capS)
    {
        double? left = ctx.TimeLeftSeconds;
        return left is null ? capS : Math.Max(1.0, Math.Min(capS, left!.Value - 10.0));
    }

    /// <summary>
    /// (code, message) of the ClientError fn raises; a success raises AssertionError.
    /// </summary>
    private static Task<(string Code, string Message)> Refusal<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"the call was expected to be refused but returned {Py.Repr(result)}");

    /// <summary>
    /// msg with each run-specific value replaced by its placeholder, in the order given.
    /// </summary>
    private static string Masked(string msg, Dictionary<string, string> parts)
    {
        foreach (var (value, placeholder) in (parts.Select(x => (x.Key, x.Value))))
        {
            msg = msg.Replace(value, placeholder, StringComparison.Ordinal);
        }

        return msg;
    }

    /// <summary>
    /// fn() retried while a new role propagates: at most 10 tries, backing off.
    /// </summary>
    private static async Task<T> FirstSuccess<T>(Func<Task<T>> fn, double budgetS, string what)
    {
        var deadline = FidelityTime.Monotonic() + budgetS;
        var pause = 1.0;

        foreach (var attempt in Enumerable.Range(0, 10))
        {
            try
            {
                return await fn();
            }
            catch (AmazonServiceException exc)
            {
                var code = exc.ErrorCode;

                if (code is not ("AccessDenied" or "AccessDeniedException") || attempt == 9)
                {
                    throw;
                }

                if (FidelityTime.Monotonic() + pause > deadline)
                {
                    throw Fail($"{what} still refused with {code} after {budgetS:F0}s");
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(pause));
            pause = Math.Min(pause * 2, 30.0);
        }

        throw Fail($"{what} never succeeded");
    }

    private static async Task DropTable(AmazonDynamoDBClient ddb, string name)
    {
        try
        {
            await ddb.DeleteTableAsync(new DeleteTableRequest { TableName = name });
        }
        catch (AmazonServiceException exc)
        {
            if (exc.ErrorCode != "ResourceNotFoundException")
            {
                throw;
            }
        }

        await ddb.WaitForTableNotExists(name, delaySeconds: 2, maxAttempts: 120);
    }

    private static async Task DropRole(AmazonIdentityManagementServiceClient iam, string role)
    {
        foreach (var undo in new Func<Task>[]
        {
            async () => await iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = role, PolicyName = Policy }),
            async () => await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = role }),
        })
        {
            try
            {
                await undo();
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "NoSuchEntity")
                {
                    throw;
                }
            }
        }
    }
}
