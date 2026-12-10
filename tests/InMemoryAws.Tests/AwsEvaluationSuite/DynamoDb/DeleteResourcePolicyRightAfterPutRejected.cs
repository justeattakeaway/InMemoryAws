// Translated from behavioral/dynamodb/check_delete_resource_policy_right_after_put_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using System.Text.Json.Nodes;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.ResourcePolicyChecks;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.delete-resource-policy-right-after-put-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteResourcePolicyRightAfterPutRejected
{
    private const string Check = "delete-resource-policy-right-after-put-rejected";

    /// <summary>Bound on each wait for the policy write to settle, several times the 15 s the guide states.</summary>
    private const double WaitSeconds = 120;

    /// <summary>
    /// DeleteResourcePolicy sent right after a successful PutResourcePolicy on the table is refused
    /// and the policy stays served; after the table settles the delete succeeds and the policy is gone.
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Constraints.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.delete-resource-policy-right-after-put-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    [Category(ApplyDefaultCategoryAttribute.TimeBasedCategoryName)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.RealTimeBudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-rbp-delwin-");
        var created = await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            KeySchema = [new KeySchemaElement("id", KeyType.HASH)],
            AttributeDefinitions = [new AttributeDefinition("id", ScalarAttributeType.S)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        var arn = created.TableDescription.TableArn;
        ctx.OnCleanup(() => RemoveTable(ddb, table));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var doc = Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:{arn.Split(':')[1]}:iam::{ctx.Account}:root" },
                ["Action"] = new JsonArray("dynamodb:GetItem", "dynamodb:PutItem"),
                ["Resource"] = arn,
            }),
        });
        var revision = (await ddb.PutResourcePolicyAsync(new PutResourcePolicyRequest { ResourceArn = arn, Policy = doc })).RevisionId;

        var error = await FidelityContext.CaptureError(() => ddb.DeleteResourcePolicyAsync(new DeleteResourcePolicyRequest { ResourceArn = arn }))
            ?? throw Fail("expected a refusal, the call returned a response");
        var got = (error.Code, error.Message ?? string.Empty);
        Ensure(
            got == (
                "ResourceInUseException",
                "Attempt to change a resource which is still in use: Table is pending previous " +
                $"resource-based policy update: {table}"),
            $"deleting the policy right after its put gave {Py.Repr(got)}");

        await Until(() => ReadRevision(ddb, arn), revision, "the policy the refused delete targeted must still be served");

        await DeleteOnceFree(ddb, arn);
        await Until(() => ReadRevision(ddb, arn), null, "after the settled delete GetResourcePolicy must answer PolicyNotFoundException");
    }

    /// <summary>The served RevisionId, or null while GetResourcePolicy answers PolicyNotFoundException.</summary>
    private static async Task<string?> ReadRevision(IAmazonDynamoDB ddb, string arn)
    {
        try
        {
            return (await ddb.GetResourcePolicyAsync(new GetResourcePolicyRequest { ResourceArn = arn })).RevisionId;
        }
        catch (PolicyNotFoundException)
        {
            return null;
        }
    }

    /// <summary>Poll <paramref name="probe"/> every 2 s until it equals <paramref name="want"/>; raise after the wait bound.</summary>
    private static async Task Until(Func<Task<string?>> probe, string? want, string what)
    {
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var seen = await probe();
            if (seen == want)
            {
                return;
            }

            if (clock.Elapsed.TotalSeconds > WaitSeconds)
            {
                throw Fail($"{what}: last read {Py.Repr(seen)}, wanted {Py.Repr(want)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>DeleteResourcePolicy, resent every 2 s while the table is still busy, at most 30 times.</summary>
    private static async Task DeleteOnceFree(IAmazonDynamoDB ddb, string arn)
    {
        var clock = FidelityTime.StartNew();
        for (var i = 0; i < 30; i++)
        {
            try
            {
                await ddb.DeleteResourcePolicyAsync(new DeleteResourcePolicyRequest { ResourceArn = arn });
                return;
            }
            catch (ResourceInUseException) when (clock.Elapsed.TotalSeconds <= WaitSeconds)
            {
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        throw Fail("DeleteResourcePolicy stayed refused for 30 attempts");
    }

    /// <summary>Delete the table, backing off while a policy change is pending, and wait for it to go.</summary>
    private static async Task RemoveTable(IAmazonDynamoDB ddb, string table)
    {
        for (var n = 0; n < 10; n++)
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
            catch (ResourceInUseException) when (n != 9)
            {
                await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(10.0, Math.Pow(2, n))));
            }
        }

        await ddb.WaitForTableNotExists(table, delaySeconds: 2, maxAttempts: 120);
    }
}
