// Translated from behavioral/dynamodb__iam__sts/check_batch_get_spanning_an_ungranted_table_denied_whole.py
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

/// <summary>dynamodb__iam__sts.batch-get-spanning-an-ungranted-table-denied-whole</summary>
[Category("AwsEvaluationSuite")]
public sealed class BatchGetSpanningAnUngrantedTableDeniedWhole
{
    private static readonly List<string> Reads = ["dynamodb:GetItem", "dynamodb:BatchGetItem", "dynamodb:Query", "dynamodb:Scan"];
    private const string Policy = "batch-reader";
    private static readonly List<IamTag> Tag = [new IamTag { Key = "sim2real", Value = "batch-get-ungranted-table" }];

    /// <summary>
    /// A BatchGetItem naming a granted table and a table the role's policy omits is denied as a whole,
    /// while a twin role whose policy names both tables reads both in that same call. Reference:
    /// https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/read-only-permissions-on-table-items.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb__iam__sts.batch-get-spanning-an-ungranted-table-denied-whole")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var granted = FidelityContext.UniqueName("sim2real-xsvc-bg-in-");
        var other = FidelityContext.UniqueName("sim2real-xsvc-bg-out-");

        var grantedArn = await NewTable(ctx, ddb, granted);
        ctx.OnCleanup(() => DropTable(ddb, granted));
        var otherArn = await NewTable(ctx, ddb, other);
        ctx.OnCleanup(() => DropTable(ddb, other));

        string name = "";
        foreach (var nameItem in new[] { granted, other })
        {
            name = nameItem;
            await ddb.WaitForTableExists(name, delaySeconds: 2, maxAttempts: 90);
            await ddb.PutItemAsync(new PutItemRequest
            {
                TableName = name,
                Item = new Dictionary<string, AttributeValue> { ["id"] = S("k1"), ["src"] = S(name) },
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
        var roles = new Dictionary<string, string>();

        foreach (var (label, resources) in new[] { ("narrow", new List<string> { grantedArn }), ("wide", new List<string> { grantedArn, otherArn }) })
        {
            name = FidelityContext.UniqueName($"sim2real-xsvc-bg-{label}-");
            await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = name, AssumeRolePolicyDocument = Dumps(trust), Tags = Tag });
            ctx.OnCleanup(() => DropRole(iam, name, Policy));
            JsonNode? doc = new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = ToJson(Reads), ["Resource"] = ToJson(resources) }),
            };
            await iam.PutRolePolicyAsync(new PutRolePolicyRequest { RoleName = name, PolicyName = Policy, PolicyDocument = Dumps(doc) });
            roles[label] = $"arn:aws:iam::{ctx.Account}:role/{name}";
        }

        async Task<(AmazonDynamoDBClient, string)> Session(string label)
        {
            var assumed = await WhileDenied(
                () => sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roles[label], RoleSessionName = $"batch-{label}" }),
                BudgetS(ctx, 120.0),
                $"AssumeRole on the {label} role");
            var creds = assumed.Credentials;
            var client = ctx.DynamoClient(credentials: creds);
            return (client, assumed.AssumedRoleUser.Arn);
        }

        var (narrow, principal) = await Session("narrow");
        var (wide, _) = await Session("wide");
        List<Dictionary<string, AttributeValue>> key = [new Dictionary<string, AttributeValue> { ["id"] = S("k1") }];
        var both = new Dictionary<string, KeysAndAttributes>
        {
            [granted] = new KeysAndAttributes { Keys = key, ConsistentRead = true },
            [other] = new KeysAndAttributes { Keys = key, ConsistentRead = true },
        };

        var alone = await WhileDenied(
            () => narrow.BatchGetItemAsync(new BatchGetItemRequest
            {
                RequestItems = new Dictionary<string, KeysAndAttributes> { [granted] = new KeysAndAttributes { Keys = key, ConsistentRead = true } },
            }),
            BudgetS(ctx, 150.0),
            "BatchGetItem on the granted table");
        var srcs = ((alone.Responses ?? []).GetValueOrDefault(granted) ?? []).Select(i => i["src"].S).ToList();
        Ensure(srcs.SequenceEqual([granted]), $"BatchGetItem on the granted table alone returned {Py.Repr(srcs)}");

        var widened = await WhileDenied(
            () => wide.BatchGetItemAsync(new BatchGetItemRequest { RequestItems = both }),
            BudgetS(ctx, 150.0),
            "BatchGetItem across both tables through the role granted both");
        Dictionary<string, List<string>> got = ((widened.Responses ?? []).Select(x => (x.Key, x.Value))).ToDictionary(pair => pair.Item1, pair => (pair.Item2.Select(i => i["src"].S)).Order(StringComparer.Ordinal).ToList());
        Ensure(
            Py.Equal(
                got,
                new Dictionary<string, List<string>> { [granted] = [granted], [other] = [other] }) && (widened.UnprocessedKeys ?? []).Count == 0,
            $"BatchGetItem across both tables through the role granted both returned {Py.Repr(got)}, unprocessed {Py.Repr((widened.UnprocessedKeys ?? []))}");

        var (code, msg) = await Refusal(() => narrow.BatchGetItemAsync(new BatchGetItemRequest { RequestItems = both }));
        var ids = new Dictionary<string, string> { [principal] = "<session>", [otherArn] = "<ungranted table>" };
        var masked = Masked(msg, ids);
        var want = "User: <session> is not authorized to perform: dynamodb:BatchGetItem on resource: <ungranted table> because no identity-based policy allows the dynamodb:BatchGetItem action";
        Ensure(
            (code, masked) == ("AccessDeniedException", want),
            $"BatchGetItem spanning the ungranted table gave {code} {Py.Repr(masked)} (session and table ARNs masked), expected AccessDeniedException {Py.Repr(want)}");

        (code, msg) = await Refusal(() => narrow.GetItemAsync(new GetItemRequest { TableName = other, Key = key[0], ConsistentRead = true }));
        masked = Masked(msg, ids);
        var wantGet = "User: <session> is not authorized to perform: dynamodb:GetItem on resource: <ungranted table> because no identity-based policy allows the dynamodb:GetItem action";
        Ensure(
            (code, masked) == ("AccessDeniedException", wantGet),
            $"GetItem on the ungranted table gave {code} {Py.Repr(masked)} (session and table ARNs masked), expected AccessDeniedException {Py.Repr(wantGet)}");

        var again = await narrow.BatchGetItemAsync(new BatchGetItemRequest
        {
            RequestItems = new Dictionary<string, KeysAndAttributes> { [granted] = new KeysAndAttributes { Keys = key, ConsistentRead = true } },
        });
        srcs = ((again.Responses ?? []).GetValueOrDefault(granted) ?? []).Select(i => i["src"].S).ToList();
        Ensure(srcs.SequenceEqual([granted]), $"after the refused batch, the granted table alone still reads back as {Py.Repr(srcs)}");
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
    /// fn() retried while an IAM change propagates: at most 10 tries, backing off.
    /// </summary>
    private static async Task<T> WhileDenied<T>(Func<Task<T>> fn, double budgetS, string what)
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

    private static async Task<string> NewTable(FidelityContext ctx, AmazonDynamoDBClient ddb, string name)
    {
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = name,
            BillingMode = "PAY_PER_REQUEST",
            AttributeDefinitions = [new AttributeDefinition { AttributeName = "id", AttributeType = "S" }],
            KeySchema = [new KeySchemaElement { AttributeName = "id", KeyType = "HASH" }],
            Tags = DynamoTags(Tag),
        });
        return $"arn:aws:dynamodb:{ctx.Region}:{ctx.Account}:table/{name}";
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
        foreach (var undo in new Func<Task>[]
        {
            async () => await iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = role, PolicyName = policy }),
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
