// Translated from behavioral/dynamodb/check_delete_table_with_pending_policy_update_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.ResourcePolicyChecks;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.delete-table-with-pending-policy-update-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed partial class DeleteTableWithPendingPolicyUpdateRejected
{
    private const string Check = "delete-table-with-pending-policy-update-rejected";
    private const string BlockedHead = "Attempt to change a resource which is still in use: Table: ";
    private const string BlockedTail = " has a pending resource-based policy update.";
    private const string MissingHead = "Requested resource not found: Table: ";
    private const string MissingTail = " not found";

    [GeneratedRegex("^[0-9]{1,255}$")]
    private static partial Regex RevisionShape();

    /// <summary>
    /// DeleteTable sent while a just-put resource policy is still pending is refused as in use;
    /// the table stays ACTIVE and serves reads, and once the update settles the delete goes through.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.delete-table-with-pending-policy-update-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = FidelityContext.UniqueName("sim2real-dtpend-");

        var created = (await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = name,
            AttributeDefinitions = [new AttributeDefinition("id", ScalarAttributeType.S)],
            KeySchema = [new KeySchemaElement("id", KeyType.HASH)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        })).TableDescription;
        ctx.OnCleanup(() => Remove(ddb, name));
        var tableArn = created.TableArn;
        var arnShape = new Regex($"^arn:aws[a-z-]*:dynamodb:{Regex.Escape(ctx.Region)}:{ctx.Account}:table/{Regex.Escape(name)}$");
        Ensure(arnShape.IsMatch(tableArn), $"CreateTable returned TableArn {Py.Repr(tableArn)}");
        await ddb.WaitForTableExists(name, delaySeconds: 2, maxAttempts: 150);
        await ddb.PutItemAsync(name, Item(("id", S("kept")), ("n", N("7"))));

        var policy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Sid"] = "OwnerQuery",
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{ctx.Account}:root" },
                ["Action"] = "dynamodb:Query",
                ["Resource"] = tableArn,
            }),
        };
        var revision = (await ddb.PutResourcePolicyAsync(new PutResourcePolicyRequest { ResourceArn = tableArn, Policy = Dumps(policy) })).RevisionId;
        Ensure(RevisionShape().IsMatch(revision), $"PutResourcePolicy returned RevisionId {Py.Repr(revision)}");

        var (code, message) = await CodeAndMessage(() => ddb.DeleteTableAsync(name));
        Ensure(
            code == "ResourceInUseException"
            && message.StartsWith(BlockedHead, StringComparison.Ordinal)
            && message.EndsWith(BlockedTail, StringComparison.Ordinal),
            $"DeleteTable right after PutResourcePolicy answered {Py.Repr((code, message))}");

        var status = (await ddb.DescribeTableAsync(name)).Table.TableStatus?.Value;
        Ensure(status == "ACTIVE", $"after the refused delete the table is {Py.Repr(status)}, not ACTIVE");
        var item = (await ddb.GetItemAsync(new GetItemRequest { TableName = name, Key = Item(("id", S("kept"))), ConsistentRead = true })).Item;
        Ensure(Py.Equal(item, Item(("id", S("kept")), ("n", N("7")))), $"after the refused delete the item reads back as {Py.Repr(item)}");

        await Remove(ddb, name);
        (code, message) = await CodeAndMessage(() => ddb.DescribeTableAsync(name));
        Ensure(
            code == "ResourceNotFoundException"
            && message.StartsWith(MissingHead, StringComparison.Ordinal)
            && message.EndsWith(MissingTail, StringComparison.Ordinal),
            $"DescribeTable after the settled delete answered {Py.Repr((code, message))}");
    }

    /// <summary>The error the call raises as (code, message); raises if the call succeeds instead.</summary>
    private static async Task<(string?, string)> CodeAndMessage<T>(Func<Task<T>> call)
        where T : class
    {
        var (answer, error) = await FidelityContext.Capture(call);
        if (error is null)
        {
            throw Fail($"the call was expected to fail but returned {Py.Repr(answer)}");
        }

        return (error.Code, error.Message ?? string.Empty);
    }

    /// <summary>Delete the table, backing off while its policy update is pending, then wait it out.</summary>
    private static async Task Remove(IAmazonDynamoDB ddb, string name)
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
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(pause));
            pause = Math.Min(pause * 1.5, 8.0);
        }

        await ddb.WaitForTableNotExists(name, delaySeconds: 2, maxAttempts: 150);
    }
}
