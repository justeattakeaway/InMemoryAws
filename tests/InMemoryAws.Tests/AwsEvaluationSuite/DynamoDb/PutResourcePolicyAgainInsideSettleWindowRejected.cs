// Translated from behavioral/dynamodb/check_put_resource_policy_again_inside_settle_window_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using System.Text.Json.Nodes;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.ResourcePolicyChecks;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.put-resource-policy-again-inside-settle-window-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutResourcePolicyAgainInsideSettleWindowRejected
{
    private const string Check = "put-resource-policy-again-inside-settle-window-rejected";

    /// <summary>
    /// The guide holds a table's next policy write for 15 s after a successful one; the waits below
    /// allow several times that before giving up.
    /// </summary>
    private const double SettleSeconds = 120;

    /// <summary>
    /// A second PutResourcePolicy sent right after a successful one on the same table is refused and
    /// leaves the first policy in force; once the table settles the identical second put applies.
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Constraints.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.put-resource-policy-again-inside-settle-window-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    [Category(ApplyDefaultCategoryAttribute.TimeBasedCategoryName)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.RealTimeBudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-rbp-window-");
        var arn = (await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            KeySchema = [new KeySchemaElement("pk", KeyType.HASH)],
            AttributeDefinitions = [new AttributeDefinition("pk", ScalarAttributeType.S)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        })).TableDescription.TableArn;
        ctx.OnCleanup(() => Drop(ddb, table));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var first = Policy(ctx, arn, ["dynamodb:GetItem"]);
        var second = Policy(ctx, arn, ["dynamodb:GetItem", "dynamodb:Query"]);

        var rev1 = (await ddb.PutResourcePolicyAsync(new PutResourcePolicyRequest { ResourceArn = arn, Policy = first })).RevisionId;
        var error = await FidelityContext.CaptureError(() => ddb.PutResourcePolicyAsync(new PutResourcePolicyRequest { ResourceArn = arn, Policy = second }))
            ?? throw Fail("the call was expected to be refused but returned a response");
        var (code, message) = (error.Code, error.Message ?? string.Empty);
        Ensure(
            (code, message) == (
                "ResourceInUseException",
                "Attempt to change a resource which is still in use: Table is pending previous " +
                $"resource-based policy update: {table}"),
            $"a policy put right after another gave {Py.Repr(code)} {Py.Repr(message)}");

        var held = await Served(ddb, arn, rev1, FidelityTime.UtcNow + TimeSpan.FromSeconds(SettleSeconds));
        Ensure(Actions(held.Policy).SequenceEqual(["dynamodb:GetItem"]), $"the refused put changed the stored policy: {Py.Repr(held.Policy)}");

        var rev2 = await PutWhenFree(ddb, arn, second, FidelityTime.UtcNow + TimeSpan.FromSeconds(SettleSeconds));
        Ensure(rev2 != rev1, $"the applied second policy kept the first revision {Py.Repr(rev1)}");
        var now = await Served(ddb, arn, rev2, FidelityTime.UtcNow + TimeSpan.FromSeconds(SettleSeconds));
        Ensure(
            Actions(now.Policy).SequenceEqual(["dynamodb:GetItem", "dynamodb:Query"]),
            $"after the table settled GetResourcePolicy serves {Py.Repr(now.Policy)}");
    }

    private static string Policy(FidelityContext ctx, string arn, string[] actions) => Dumps(new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject
        {
            ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["AWS"] = $"arn:{arn.Split(':')[1]}:iam::{ctx.Account}:root" },
            ["Action"] = new JsonArray([.. actions.Select(a => (JsonNode?)JsonValue.Create(a))]),
            ["Resource"] = arn,
        }),
    });

    private static List<string> Actions(string doc)
    {
        var stmt = Loads(doc)["Statement"]!;
        stmt = stmt is JsonArray list ? list[0]! : stmt;
        var act = stmt["Action"]!;
        return act is JsonArray many
            ? [.. many.Select(a => a!.GetValue<string>()).OrderBy(a => a, StringComparer.Ordinal)]
            : [act.GetValue<string>()];
    }

    /// <summary>Poll GetResourcePolicy until it serves <paramref name="revision"/>; raise at the deadline.</summary>
    private static async Task<GetResourcePolicyResponse> Served(IAmazonDynamoDB ddb, string arn, string revision, DateTimeOffset deadline)
    {
        string? last;
        while (true)
        {
            var (got, error) = await FidelityContext.Capture(() => ddb.GetResourcePolicyAsync(new GetResourcePolicyRequest { ResourceArn = arn }));
            if (error is null)
            {
                if (got!.RevisionId == revision)
                {
                    return got;
                }

                last = Py.Repr(new Dictionary<string, object?> { ["Policy"] = got.Policy, ["RevisionId"] = got.RevisionId });
            }
            else if (error.Code != "PolicyNotFoundException")
            {
                throw error.Exception;
            }
            else
            {
                last = Py.Repr(new Dictionary<string, object?> { ["Message"] = error.Message, ["Code"] = error.Code });
            }

            if (FidelityTime.UtcNow > deadline)
            {
                throw Fail($"GetResourcePolicy never served revision {Py.Repr(revision)}; last {last}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>PutResourcePolicy, resent while the table answers ResourceInUseException (at most 30 tries).</summary>
    private static async Task<string> PutWhenFree(IAmazonDynamoDB ddb, string arn, string doc, DateTimeOffset deadline)
    {
        for (var i = 0; i < 30; i++)
        {
            try
            {
                return (await ddb.PutResourcePolicyAsync(new PutResourcePolicyRequest { ResourceArn = arn, Policy = doc })).RevisionId;
            }
            catch (ResourceInUseException) when (FidelityTime.UtcNow <= deadline)
            {
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        throw Fail("PutResourcePolicy stayed refused for 30 attempts");
    }

    /// <summary>Delete the table, waiting out a policy write still in progress, then wait until it is gone.</summary>
    private static async Task Drop(IAmazonDynamoDB ddb, string table)
    {
        for (var attempt = 0; attempt < 10; attempt++)
        {
            try
            {
                await ddb.DeleteTableAsync(table);
                break;
            }
            catch (ResourceNotFoundException)
            {
                return;
            }
            catch (ResourceInUseException) when (attempt != 9)
            {
                await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(10.0, Math.Pow(2, attempt))));
            }
        }

        await ddb.WaitForTableNotExists(table, delaySeconds: 2, maxAttempts: 120);
    }
}
