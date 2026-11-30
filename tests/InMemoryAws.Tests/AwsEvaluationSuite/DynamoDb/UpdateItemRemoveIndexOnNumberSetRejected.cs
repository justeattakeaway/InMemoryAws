// Translated from behavioral/dynamodb/check_update_item_remove_index_on_number_set_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-remove-index-on-number-set-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemRemoveIndexOnNumberSetRejected
{
    private const string Check = "update-item-remove-index-on-number-set-rejected";

    /// <summary>
    /// UpdateItem refuses `REMOVE path[n]` when the attribute is a Number Set, since a set has no
    /// positions, and leaves the item intact; the same action on a List removes that element.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.UpdateExpressions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-remove-index-on-number-set-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-nsidx-");
        await ddb.CreateKeyedTable(table, "acct", Check);
        ctx.OnCleanup(DropTable(ddb, table));
        var allowance = Math.Max(20.0, ctx.TimeLeftSeconds - 40.0);
        await ddb.UntilActive(table, allowance, phase => $"table remained {Py.Repr(phase)} for {allowance:F0}s");

        var key = Item(("acct", S("ledger")));
        await ddb.PutItemAsync(table, Item(
            ("acct", S("ledger")),
            ("codes", NS("11", "22", "33")),
            ("queue", L(N("11"), N("22"), N("33")))));

        async Task<Dictionary<string, AttributeValue>> Current() => (await ddb.ConsistentItem(table, key))!;

        Task<UpdateItemResponse> Strip(string path) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = $"REMOVE {path}",
        });

        // Legal neighbour: the same index form on a List attribute removes the element and shifts.
        await Strip("queue[0]");
        var shifted = await Current();
        Ensure(
            Py.Equal(shifted.GetValueOrDefault("queue"), L(N("22"), N("33"))),
            $"REMOVE queue[0] on a list left {Py.Repr(shifted.GetValueOrDefault("queue"))}");

        var got = (await Refusal(
            () => Strip("codes[0]"),
            reply => $"REMOVE of an index into a number set was accepted: {reply}")).CodeAndMessage();
        Ensure(
            Py.Equal(got, ("ValidationException", "The document path provided in the update expression is invalid for update")),
            $"REMOVE codes[0] on a number set answered {Py.Repr(got)}");

        var after = await Current();
        Ensure(
            Py.Equal(NumericallySorted(after["codes"].NS), new[] { "11", "22", "33" }),
            $"the refused REMOVE altered the number set to {Py.Repr(after.GetValueOrDefault("codes"))}");
        Ensure(
            Py.Equal(after.GetValueOrDefault("queue"), L(N("22"), N("33"))),
            $"the refused update changed the list to {Py.Repr(after.GetValueOrDefault("queue"))}");

        // The set's own removal action, DELETE, takes the element out by value.
        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "DELETE codes :gone",
            ExpressionAttributeValues = Item((":gone", NS("11"))),
        });
        var trimmed = await Current();
        Ensure(
            Py.Equal(NumericallySorted(trimmed["codes"].NS), new[] { "22", "33" }),
            $"DELETE of 11 from the number set left {Py.Repr(trimmed.GetValueOrDefault("codes"))}");
    }

    /// <summary><c>sorted(members, key=int)</c>.</summary>
    private static List<string> NumericallySorted(IEnumerable<string> members) =>
        [.. members.OrderBy(m => decimal.Parse(m, CultureInfo.InvariantCulture))];
}
