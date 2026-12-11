// Translated from behavioral/dynamodb/check_resource_policy_delete_inside_its_update_block_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using System.Text.Json.Nodes;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.ResourcePolicyChecks;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.resource-policy-delete-inside-its-update-block-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ResourcePolicyDeleteInsideItsUpdateBlockRejected
{
    private const string Check = "resource-policy-delete-inside-its-update-block-rejected";

    /// <summary>
    /// Deleting a table's resource policy right after it was put is refused and the policy stays
    /// attached; the same delete succeeds once the update block has passed and the policy is gone.
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/rbac-considerations.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.resource-policy-delete-inside-its-update-block-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    [Category(ApplyDefaultCategoryAttribute.TimeBasedCategoryName)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.RealTimeBudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-rbp-delblock-");
        var desc = (await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            KeySchema = [new KeySchemaElement("doc", KeyType.HASH)],
            AttributeDefinitions = [new AttributeDefinition("doc", ScalarAttributeType.S)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        })).TableDescription;
        ctx.OnCleanup(() => RemoveTable(ddb, table));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);
        var arn = desc.TableArn;

        var partition = arn.Split(':')[1];
        var policy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:{partition}:iam::{ctx.Account}:root" },
                ["Action"] = "dynamodb:DescribeTable",
                ["Resource"] = arn,
            }),
        };
        var revision = (await ddb.PutResourcePolicyAsync(new PutResourcePolicyRequest { ResourceArn = arn, Policy = Dumps(policy) })).RevisionId;

        var error = await FidelityContext.CaptureError(() => ddb.DeleteResourcePolicyAsync(new DeleteResourcePolicyRequest { ResourceArn = arn }))
            ?? throw Fail("expected a refusal, the call returned a response");
        var refused = (error.Code, error.Message ?? string.Empty);
        Ensure(
            refused == (
                "ResourceInUseException",
                "Attempt to change a resource which is still in use: " +
                $"Table is pending previous resource-based policy update: {table}"),
            $"deleting the policy right after its put gave {Py.Repr(refused)}");

        await AwaitState(ddb, arn, revision);

        var backoff = 2.0;
        for (var attempt = 0; attempt < 10; attempt++)
        {
            try
            {
                await ddb.DeleteResourcePolicyAsync(new DeleteResourcePolicyRequest { ResourceArn = arn });
                break;
            }
            catch (ResourceInUseException) when (attempt != 9)
            {
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(backoff));
            backoff = Math.Min(backoff * 2, 4.0);
        }

        await AwaitState(ddb, arn, "PolicyNotFoundException");
    }

    /// <summary>DeleteTable, retried while a policy change is still pending, then wait until it is gone.</summary>
    private static async Task RemoveTable(IAmazonDynamoDB ddb, string name)
    {
        var backoff = 2.0;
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
                await FidelityTime.Delay(TimeSpan.FromSeconds(backoff));
                backoff = Math.Min(backoff * 2, 8.0);
            }
        }

        await ddb.WaitForTableNotExists(name, delaySeconds: 2, maxAttempts: 90);
    }

    /// <summary>The served RevisionId, or the error code GetResourcePolicy answers with.</summary>
    private static async Task<string> PolicyState(IAmazonDynamoDB ddb, string arn)
    {
        try
        {
            return (await ddb.GetResourcePolicyAsync(new GetResourcePolicyRequest { ResourceArn = arn })).RevisionId;
        }
        catch (PolicyNotFoundException ex)
        {
            return ex.ErrorCode;
        }
    }

    /// <summary>Poll GetResourcePolicy until it serves <paramref name="want"/>; the read is eventually consistent.</summary>
    private static async Task AwaitState(IAmazonDynamoDB ddb, string arn, string want, double budgetSeconds = 60.0)
    {
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var seen = await PolicyState(ddb, arn);
            if (seen == want)
            {
                return;
            }

            if (clock.Elapsed.TotalSeconds > budgetSeconds)
            {
                throw Fail($"GetResourcePolicy still answered {Py.Repr(seen)} after {budgetSeconds}s, expected {Py.Repr(want)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1.0));
        }
    }
}
