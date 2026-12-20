// Translated from behavioral/dynamodb/check_update_set_source_path_through_stored_binary_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-set-source-path-through-stored-binary-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateSetSourcePathThroughStoredBinaryRejected
{
    private const string Check = "update-set-source-path-through-stored-binary-rejected";

    /// <summary>
    /// A SET whose right-hand operand dereferences a member or element of a stored Binary does not
    /// resolve, so the update is refused and nothing changes; the same operand under a Map is copied_val.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.UpdateExpressions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-set-source-path-through-stored-binary-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-binsrc-");
        var budgetS = BudgetSeconds(ctx);
        await ddb.CreateKeyedTable(table, "rec", Check);
        ctx.OnCleanup(DropTableWithin(ddb, table, budgetS));
        await ddb.UntilActiveWithin(table, budgetS);

        const string unresolved = "The provided expression refers to an attribute that does not exist in the item";
        var key = Item(("rec", S("sensor-frame_bin")));
        var stored = Item(
            ("rec", S("sensor-frame_bin")),
            ("frame_bin", B([0x00, 0x01, 0x02, 0xfe])),
            ("label_map", M(("part_tag", S("left")))));
        await ddb.PutItemAsync(table, stored);

        foreach (var expr in new[] { "SET copied_val = frame_bin.part_tag", "SET copied_val = frame_bin[0]" })
        {
            var got = await RefusedWith(
                () => ddb.UpdateItemAsync(new UpdateItemRequest { TableName = table, Key = key, UpdateExpression = expr }),
                answer => $"UpdateItem was expected to be refused but returned {answer}");
            Ensure(
                Py.Equal(got, ("ValidationException", unresolved)),
                $"{Py.Repr(expr)} with frame_bin stored as B answered {Py.Repr(got)}, expected " +
                $"('ValidationException', {Py.Repr(unresolved)})");
        }

        var item = await ddb.ConsistentItem(table, key);
        Ensure(Py.Equal(item, stored), $"item after the refused updates is {Py.Repr(item)}, expected {Py.Repr(stored)}");

        // Legal neighbour: the same dotted source path under a stored Map resolves and is copied_val.
        await ddb.UpdateItemAsync(new UpdateItemRequest { TableName = table, Key = key, UpdateExpression = "SET copied_val = label_map.part_tag" });
        var final = await ddb.ConsistentItem(table, key);
        Ensure(
            Py.Equal(final, new Dictionary<string, AttributeValue>(stored) { ["copied_val"] = S("left") }),
            $"item after 'SET copied_val = label_map.part_tag' is {Py.Repr(final)}, expected copied_val={{'S': 'left'}}");
    }
}
