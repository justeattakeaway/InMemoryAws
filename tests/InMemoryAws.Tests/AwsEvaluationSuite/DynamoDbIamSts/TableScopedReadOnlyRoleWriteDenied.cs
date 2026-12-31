// Translated from behavioral/dynamodb__iam__sts/check_table_scoped_read_only_role_write_denied.py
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

/// <summary>dynamodb__iam__sts.table-scoped-read-only-role-write-denied</summary>
[Category("AwsEvaluationSuite")]
public sealed class TableScopedReadOnlyRoleWriteDenied
{
    private static readonly List<string> ReadActions = ["dynamodb:GetItem", "dynamodb:BatchGetItem", "dynamodb:Query", "dynamodb:Scan"];
    private static readonly List<IamTag> Tag = [new IamTag { Key = "sim2real", Value = "table-scoped-read-only-role" }];

    /// <summary>
    /// A role allowed only GetItem, BatchGetItem, Query and Scan on one table ARN reads that table through
    /// all four, while PutItem, UpdateItem and DeleteItem on it are denied and change nothing. Reference:
    /// https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/read-only-permissions-on-table-items.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb__iam__sts.table-scoped-read-only-role-write-denied")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var table = FidelityContext.UniqueName("sim2real-xsvc-ro-");
        var role = FidelityContext.UniqueName("sim2real-xsvc-ro-role-");
        var policyName = "table-read-only";

        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            BillingMode = "PAY_PER_REQUEST",
            AttributeDefinitions = 
            [
                new AttributeDefinition { AttributeName = "pk", AttributeType = "S" },
                new AttributeDefinition { AttributeName = "sk", AttributeType = "S" },
            ],
            KeySchema = 
            [
                new KeySchemaElement { AttributeName = "pk", KeyType = "HASH" },
                new KeySchemaElement { AttributeName = "sk", KeyType = "RANGE" },
            ],
            Tags = DynamoTags(Tag),
        });
        ctx.OnCleanup(() => DropTable(ddb, table));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);
        var tableArn = $"arn:aws:dynamodb:{ctx.Region}:{ctx.Account}:table/{table}";

        var seeded = new Dictionary<string, string> { ["a"] = "first", ["b"] = "second" };

        foreach (var (sk, note) in (seeded.Select(x => (x.Key, x.Value))))
        {
            await ddb.PutItemAsync(new PutItemRequest
            {
                TableName = table,
                Item = new Dictionary<string, AttributeValue>(K("orders", sk)) { ["note"] = S(note) },
            });
        }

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
        await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = role, AssumeRolePolicyDocument = Dumps(trust), Tags = Tag });
        ctx.OnCleanup(() => DropRole(iam, role, policyName));
        JsonNode? grant = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = ToJson(ReadActions), ["Resource"] = tableArn }),
        };
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest { RoleName = role, PolicyName = policyName, PolicyDocument = Dumps(grant) });

        var roleArn = $"arn:aws:iam::{ctx.Account}:role/{role}";
        var assumed = await UntilGranted(
            () => sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = "read-only-reader" }),
            BudgetS(ctx, 120.0),
            "AssumeRole on the new role");
        var creds = assumed.Credentials;
        var reader = ctx.DynamoClient(credentials: creds);
        var principal = assumed.AssumedRoleUser.Arn;

        var got = await UntilGranted(
            () => reader.GetItemAsync(new GetItemRequest { TableName = table, Key = K("orders", "a"), ConsistentRead = true }),
            BudgetS(ctx, 120.0),
            "GetItem through the read-only role");
        Ensure(
            Py.Equal((got.Item ?? []).GetValueOrDefault("note"), S("first")),
            $"GetItem through the role returned {Py.Repr((got.Item ?? []))}, expected note 'first'");

        var batch = await reader.BatchGetItemAsync(new BatchGetItemRequest
        {
            RequestItems = new Dictionary<string, KeysAndAttributes>
            {
                [table] = new KeysAndAttributes { Keys = [K("orders", "a"), K("orders", "b")], ConsistentRead = true },
            },
        });
        var notes = (((batch.Responses ?? []).GetValueOrDefault(table) ?? []).Select(i => i["note"].S)).Order(StringComparer.Ordinal).ToList();
        Ensure(
            notes.SequenceEqual(["first", "second"]) && (batch.UnprocessedKeys ?? []).Count == 0,
            $"BatchGetItem through the role returned notes {Py.Repr(notes)}, unprocessed {Py.Repr((batch.UnprocessedKeys ?? []))}");

        var q = await reader.QueryAsync(new QueryRequest
        {
            TableName = table,
            KeyConditionExpression = "pk = :p",
            ExpressionAttributeValues = new Dictionary<string, AttributeValue> { [":p"] = S("orders") },
            ConsistentRead = true,
        });
        List<string> qSks = (q.Items ?? []).Select(i => i["sk"].S).ToList();
        Ensure(qSks.SequenceEqual(["a", "b"]), $"Query through the role returned sort keys {Py.Repr(qSks)}");

        var s = await reader.ScanAsync(new ScanRequest { TableName = table, ConsistentRead = true });
        List<string> sSks = ((s.Items ?? []).Select(i => i["sk"].S)).Order(StringComparer.Ordinal).ToList();
        Ensure(sSks.SequenceEqual(["a", "b"]), $"Scan through the role returned sort keys {Py.Repr(sSks)}");

        var writes = new Dictionary<string, Func<Task<Amazon.Runtime.AmazonWebServiceResponse>>>
        {
            ["PutItem"] = async () => await reader.PutItemAsync(new PutItemRequest
            {
                TableName = table,
                Item = new Dictionary<string, AttributeValue>(K("orders", "c")) { ["note"] = S("third") },
            }),
            ["UpdateItem"] = async () => await reader.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = K("orders", "a"),
                UpdateExpression = "SET note = :n",
                ExpressionAttributeValues = new Dictionary<string, AttributeValue> { [":n"] = S("changed") },
            }),
            ["DeleteItem"] = async () => await reader.DeleteItemAsync(new DeleteItemRequest { TableName = table, Key = K("orders", "b") }),
        };

        foreach (var (action, call) in (writes.Select(x => (x.Key, x.Value))))
        {
            var (code, msg) = await Refusal(call);
            var masked = Masked(msg, new Dictionary<string, string> { [principal] = "<session>", [tableArn] = "<table>" });
            var want = $"User: <session> is not authorized to perform: dynamodb:{action} on resource: <table> because no identity-based policy allows the dynamodb:{action} action";
            Ensure(
                (code, masked) == ("AccessDeniedException", want),
                $"{action} through the read-only role gave {code} {Py.Repr(masked)} (session and table ARNs masked), expected AccessDeniedException {Py.Repr(want)}");
        }

        var after = ((await ddb.ScanAsync(new ScanRequest { TableName = table, ConsistentRead = true })).Items ?? []);
        List<(string, string)> state = (after.Select(i => (i["sk"].S, i["note"].S))).OrderBy(x => x.Item1, StringComparer.Ordinal).ThenBy(x => x.Item2, StringComparer.Ordinal).ToList();
        Ensure(
            state.SequenceEqual([("a", "first"), ("b", "second")]),
            $"after the three denied writes the table holds {Py.Repr(state)}, expected the two seeded items");

        await ddb.PutItemAsync(new PutItemRequest
        {
            TableName = table,
            Item = new Dictionary<string, AttributeValue>(K("orders", "c")) { ["note"] = S("third") },
        });
        var seen = await reader.GetItemAsync(new GetItemRequest { TableName = table, Key = K("orders", "c"), ConsistentRead = true });
        Ensure(
            Py.Equal((seen.Item ?? []).GetValueOrDefault("note"), S("third")),
            $"an item written by the table owner reads back through the role as {Py.Repr((seen.Item ?? []))}");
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
    /// fn() retried while the new role's grant propagates: at most 10 tries, backing off.
    /// </summary>
    private static async Task<T> UntilGranted<T>(Func<Task<T>> fn, double budgetS, string what)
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
            pause = Math.Min(pause * 2, 16.0);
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

    private static async Task DropRole(AmazonIdentityManagementServiceClient iam, string role, string policy)
    {
        await (Teardown(() => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = role, PolicyName = policy }), "NoSuchEntity"))();
        await (Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = role }), "NoSuchEntity"))();
    }

    private static Dictionary<string, AttributeValue> K(string pk, string sk)
    {
        return new Dictionary<string, AttributeValue> { ["pk"] = S(pk), ["sk"] = S(sk) };
    }
}
