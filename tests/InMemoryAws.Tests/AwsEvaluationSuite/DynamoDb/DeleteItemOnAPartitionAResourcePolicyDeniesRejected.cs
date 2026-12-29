// Translated from behavioral/dynamodb/check_delete_item_on_a_partition_a_resource_policy_denies_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbBoundedWaits;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.delete-item-on-a-partition-a-resource-policy-denies-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteItemOnAPartitionAResourcePolicyDeniesRejected
{
    private const string Check = "delete-item-on-a-partition-a-resource-policy-denies-rejected";
    private const string Guarded = "guarded";
    private const string Open = "open";

    /// <summary>
    /// A table resource policy denying dynamodb:DeleteItem on one leading key refuses DeleteItem on
    /// that partition with AccessDeniedException and keeps the item, while a delete of another partition
    /// is applied; a transactional Delete of the partition is refused the same way.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/rbac-examples.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.delete-item-on-a-partition-a-resource-policy-denies-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var caller = ctx.CallerArn;
        Ensure(
            Regex.IsMatch(caller, $"^arn:[^:]+:(iam|sts)::{ctx.Account}:.+\\z"),
            $"the caller identity is not an ARN in this account: {Py.Repr(caller.Split(':').Take(5).ToList())}");

        var table = FidelityContext.UniqueName("sim2real-dirbp-");
        var created = (await ddb.CreateKeyedTable(table, "owner", Check)).TableDescription;
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 150));
        var tableArn = created.TableArn;
        Ensure(
            Regex.IsMatch(tableArn, $"^arn:[^:]+:dynamodb:{Regex.Escape(ctx.Region)}:{ctx.Account}:table/{Regex.Escape(table)}\\z"),
            $"CreateTable returned a TableArn of an unexpected form for {Py.Repr(table)}");
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        foreach (var owner in new[] { Guarded, Open })
        {
            await ddb.PutItemAsync(table, Key(owner).With(("payload", S($"{owner}-data"))));
        }

        var policy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Sid"] = "NoDeletesOnGuardedPartition",
                ["Effect"] = "Deny",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:{tableArn.Split(':')[1]}:iam::{ctx.Account}:root" },
                ["Action"] = "dynamodb:DeleteItem",
                ["Resource"] = tableArn,
                ["Condition"] = new JsonObject
                {
                    ["ForAllValues:StringEquals"] = new JsonObject { ["dynamodb:LeadingKeys"] = new JsonArray(Guarded) },
                },
            }),
        };
        var rev = (await ddb.PutResourcePolicyAsync(new PutResourcePolicyRequest
        {
            ResourceArn = tableArn, Policy = ResourcePolicyChecks.Dumps(policy),
        })).RevisionId;
        Ensure(
            rev is { Length: >= 1 and <= 255 },
            $"PutResourcePolicy returned RevisionId {Py.Repr(rev)}, expected a string of 1 to 255 characters");
        await UntilProbe(ctx, ddb, table, "AccessDeniedException", 3);

        var denied = (
            "AccessDeniedException",
            $"User: {caller} is not authorized to perform: dynamodb:DeleteItem on resource: " +
            $"{tableArn} with an explicit deny in a resource-based policy");
        var got = await RefusedWith(() => ddb.DeleteItemAsync(table, Key(Guarded)), Succeeded);
        Ensure(got == denied, $"the delete on the guarded partition was refused with {Py.Repr(got)}");

        // The legal neighbour: a partition the condition does not match is deleted.
        await ddb.DeleteItemAsync(table, Key(Open));
        var opened = await ddb.ConsistentItem(table, Key(Open));
        Ensure(opened is null, $"the open partition's item survived its delete: {Py.Repr(opened)}");

        var kept = await ddb.ConsistentItem(table, Key(Guarded));
        Ensure(
            Py.Equal(kept, Key(Guarded).With(("payload", S($"{Guarded}-data")))),
            $"the guarded item reads {Py.Repr(kept)} after its delete was refused");

        // A Delete inside TransactWriteItems is authorized as dynamodb:DeleteItem too.
        var txn = await RefusedWith(
            () => ddb.TransactWriteItemsAsync(new TransactWriteItemsRequest
            {
                TransactItems = [new TransactWriteItem { Delete = new Delete { TableName = table, Key = Key(Guarded) } }],
            }),
            Succeeded);
        Ensure(txn == denied, $"the transactional delete on the guarded partition was refused with {Py.Repr(txn)}");
        var still = await ddb.ConsistentItem(table, Key(Guarded));
        Ensure(Py.Equal(still, kept), $"the guarded item reads {Py.Repr(still)} after the refused transaction");
    }

    private static Dictionary<string, AttributeValue> Key(string owner) => Item(("owner", S(owner)));

    private static string Succeeded(string result) => $"expected the call to be refused, but it succeeded: {result}";

    /// <summary>A DeleteItem whose condition never holds on the stored item, so it can never remove it.</summary>
    private static Task<(string? Code, string? Message)> GuardProbe(IAmazonDynamoDB ddb, string table) =>
        RefusedWith(
            () => ddb.DeleteItemAsync(new DeleteItemRequest
            {
                TableName = table, Key = Key(Guarded), ConditionExpression = "attribute_not_exists(payload)",
            }),
            Succeeded);

    /// <summary>Poll the guard probe until it answers <paramref name="code"/> <paramref name="streak"/> times in a row (policy propagation).</summary>
    private static async Task UntilProbe(FidelityContext ctx, IAmazonDynamoDB ddb, string table, string code, int streak)
    {
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(Cap(ctx, 180.0, 120.0, 10.0));
        var run = 0;
        var delay = 1.0;
        while (true)
        {
            var last = await GuardProbe(ddb, table);
            run = last.Code == code ? run + 1 : 0;
            if (run >= streak)
            {
                return;
            }

            if (FidelityTime.UtcNow > deadline)
            {
                throw Fail(
                    $"the guard probe never answered {code} {streak} times in a row; " +
                    $"last answer {Py.Repr(last)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(delay));
            delay = Math.Min(delay * 1.5, 2.0);
        }
    }
}
