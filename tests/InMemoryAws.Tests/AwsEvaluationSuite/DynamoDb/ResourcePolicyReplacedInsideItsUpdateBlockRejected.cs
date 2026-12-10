// Translated from behavioral/dynamodb/check_resource_policy_replaced_inside_its_update_block_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using System.Text.Json.Nodes;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.ResourcePolicyChecks;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.resource-policy-replaced-inside-its-update-block-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ResourcePolicyReplacedInsideItsUpdateBlockRejected
{
    private const string Check = "resource-policy-replaced-inside-its-update-block-rejected";
    private const string Key = "acct";

    /// <summary>
    /// Replacing a table's resource policy right after a successful put is refused and keeps the
    /// first document, and the same replacement goes through once the update block has passed.
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/rbac-considerations.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.resource-policy-replaced-inside-its-update-block-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    [Category(ApplyDefaultCategoryAttribute.TimeBasedCategoryName)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.RealTimeBudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-rbp-block-");
        var created = await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            KeySchema = [new KeySchemaElement(Key, KeyType.HASH)],
            AttributeDefinitions = [new AttributeDefinition(Key, ScalarAttributeType.S)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(() => DropTable(ddb, table));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);
        var arn = created.TableDescription.TableArn;

        var first = Grant(ctx, arn, ["dynamodb:GetItem"]);
        var second = Grant(ctx, arn, ["dynamodb:GetItem", "dynamodb:Query"]);

        var rev1 = (await ddb.PutResourcePolicyAsync(new PutResourcePolicyRequest { ResourceArn = arn, Policy = Dumps(first) })).RevisionId;

        var error = await FidelityContext.CaptureError(() => ddb.PutResourcePolicyAsync(new PutResourcePolicyRequest { ResourceArn = arn, Policy = Dumps(second) }))
            ?? throw Fail("the call was expected to be refused but returned a response");
        var refused = (error.Code, error.Message ?? string.Empty);
        Ensure(
            refused == (
                "ResourceInUseException",
                "Attempt to change a resource which is still in use: " +
                $"Table is pending previous resource-based policy update: {table}"),
            $"a replacement put right after a successful one gave {Py.Repr(refused)}");

        var kept = await Stored(ddb, arn, rev1);
        Ensure(
            Actions(kept.Policy).SequenceEqual(["dynamodb:GetItem"]),
            $"after the refused replacement the table serves actions {Py.Repr(Actions(kept.Policy))}, " +
            "expected the first document's ['dynamodb:GetItem']");

        string? rev2 = null;
        var pause = 2.0;
        for (var attempt = 0; attempt < 10; attempt++)
        {
            try
            {
                rev2 = (await ddb.PutResourcePolicyAsync(new PutResourcePolicyRequest { ResourceArn = arn, Policy = Dumps(second) })).RevisionId;
                break;
            }
            catch (ResourceInUseException) when (attempt != 9)
            {
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(pause));
            pause = Math.Min(pause * 2, 4.0);
        }

        Ensure(
            rev2 is not null && rev2 != rev1,
            $"the replacement after the block minted revision {Py.Repr(rev2)}; expected one other than the first");

        var served = await Stored(ddb, arn, rev2);
        Ensure(
            Actions(served.Policy).SequenceEqual(["dynamodb:GetItem", "dynamodb:Query"]),
            $"after the block the table serves actions {Py.Repr(Actions(served.Policy))}, " +
            "expected the replacement's GetItem and Query");
    }

    /// <summary>Delete the table, waiting out a pending policy update, then wait until it is gone.</summary>
    private static async Task DropTable(IAmazonDynamoDB ddb, string name)
    {
        var pause = 2.0;
        for (var attempt = 0; attempt < 10; attempt++)
        {
            try
            {
                await ddb.DeleteTableAsync(name);
                break;
            }
            catch (ResourceNotFoundException)
            {
                return;
            }
            catch (ResourceInUseException) when (attempt != 9)
            {
                await FidelityTime.Delay(TimeSpan.FromSeconds(pause));
                pause = Math.Min(pause * 2, 8.0);
            }
        }

        await ddb.WaitForTableNotExists(name, delaySeconds: 2, maxAttempts: 90);
    }

    /// <summary>A policy letting this account's root principal run <paramref name="actions"/> on the table.</summary>
    private static JsonObject Grant(FidelityContext ctx, string tableArn, string[] actions) => new()
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject
        {
            ["Sid"] = "OwnAccountReads",
            ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["AWS"] = $"arn:{tableArn.Split(':')[1]}:iam::{ctx.Account}:root" },
            ["Action"] = new JsonArray([.. actions.Select(a => (JsonNode?)JsonValue.Create(a))]),
            ["Resource"] = tableArn,
        }),
    };

    /// <summary>The sorted actions of a stored one-statement policy; AWS may return one action bare.</summary>
    private static List<string> Actions(string policyText)
    {
        var stmt = Loads(policyText)["Statement"]!;
        stmt = stmt is JsonArray list ? list[0]! : stmt;
        var act = stmt["Action"]!;
        var actions = act is JsonArray many ? many.Select(a => a!.GetValue<string>()).ToList() : [act.GetValue<string>()];
        return [.. actions.OrderBy(a => a, StringComparer.Ordinal)];
    }

    /// <summary>GetResourcePolicy once it serves <paramref name="revision"/>; the read is eventually consistent.</summary>
    private static async Task<GetResourcePolicyResponse> Stored(IAmazonDynamoDB ddb, string arn, string? revision, double budgetSeconds = 60.0)
    {
        var clock = FidelityTime.StartNew();
        string? last = null;
        while (true)
        {
            try
            {
                var got = await ddb.GetResourcePolicyAsync(new GetResourcePolicyRequest { ResourceArn = arn });
                last = got.RevisionId;
                if (last == revision)
                {
                    return got;
                }
            }
            catch (PolicyNotFoundException)
            {
                last = "PolicyNotFoundException";
            }

            if (clock.Elapsed.TotalSeconds > budgetSeconds)
            {
                throw Fail($"GetResourcePolicy never served the put revision within {budgetSeconds}s; last saw {Py.Repr(last)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1.0));
        }
    }
}
