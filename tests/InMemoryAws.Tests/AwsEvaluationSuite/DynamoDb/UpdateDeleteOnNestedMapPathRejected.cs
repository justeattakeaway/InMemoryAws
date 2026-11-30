// Translated from behavioral/dynamodb/check_update_delete_on_nested_map_path_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-delete-on-nested-map-path-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateDeleteOnNestedMapPathRejected
{
    private const string Check = "update-delete-on-nested-map-path-rejected";

    /// <summary>
    /// DELETE refuses a Map reached through a nested document path, even when the subset names
    /// one of its keys, and leaves the item as it was; DELETE on a nested String Set removes members.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.UpdateExpressions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-delete-on-nested-map-path-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-del-nested-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(() => DropTable(ctx, ddb, table));
        await ddb.UntilActive(
            table,
            Math.Max(30.0, ctx.TimeLeftSeconds - 60.0),
            status => $"table never became ACTIVE; last status {Py.Repr(status)}");

        var key = Item(("id", S("profile-1")));
        var flags = M(("beta", Bool(true)), ("dark", Bool(false)));
        var stored = Item(
            ("id", S("profile-1")),
            ("profile", M(("flags", flags), ("labels", SS("blue", "green", "red")))));
        await ddb.PutItemAsync(table, stored);

        // The subset names a key of the nested map; DELETE still only operates on sets.
        var (code, msg) = (await Refusal(
            () => ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                UpdateExpression = "DELETE #p.#f :gone",
                ExpressionAttributeNames = Names(("#p", "profile"), ("#f", "flags")),
                ExpressionAttributeValues = Item((":gone", SS("beta"))),
            }),
            answer => $"the update was expected to be refused but succeeded: {answer}")).CodeAndMessage();
        Ensure(
            Py.Equal((code, msg), ("ValidationException", IncorrectOperandType)),
            $"DELETE profile.flags with profile.flags stored as M answered {Py.Repr((code, msg))}, " +
            $"expected {Py.Repr(("ValidationException", IncorrectOperandType))}");
        var unchanged = await ddb.ConsistentItem(table, key);
        Ensure(
            Py.Equal(unchanged, stored),
            $"the refused DELETE changed the item: {Py.Repr(unchanged)}, expected {Py.Repr(stored)}");

        // Legal neighbour: the same nested DELETE on the String Set sibling.
        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "DELETE #p.#l :gone",
            ExpressionAttributeNames = Names(("#p", "profile"), ("#l", "labels")),
            ExpressionAttributeValues = Item((":gone", SS("green", "purple"))),
        });
        var final = (await ddb.ConsistentItem(table, key))!;
        var profile = final.GetValueOrDefault("profile")?.M ?? [];
        var labels = profile.GetValueOrDefault("labels")?.SS;
        Ensure(
            labels is not null && Py.Equal(Sorted(labels), new[] { "blue", "red" }),
            $"after DELETE of green and purple, profile.labels reads {Py.Repr(profile.GetValueOrDefault("labels"))}, " +
            "expected the String Set {blue, red}");
        Ensure(
            Py.Equal(profile.GetValueOrDefault("flags"), flags),
            $"profile.flags changed to {Py.Repr(profile.GetValueOrDefault("flags"))} after the set DELETE");
    }

    /// <summary>Delete the table and poll until DescribeTable no longer finds it.</summary>
    private static async Task DropTable(FidelityContext ctx, IAmazonDynamoDB ddb, string name)
    {
        try
        {
            await ddb.DeleteTableAsync(name);
        }
        catch (ResourceNotFoundException)
        {
        }

        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(Math.Max(30.0, Math.Min(120.0, ctx.TimeLeftSeconds)));
        while (FidelityTime.UtcNow < deadline)
        {
            try
            {
                await ddb.DescribeTableAsync(name);
            }
            catch (ResourceNotFoundException)
            {
                return;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        throw Fail("table still present after its delete; deadline passed");
    }
}
