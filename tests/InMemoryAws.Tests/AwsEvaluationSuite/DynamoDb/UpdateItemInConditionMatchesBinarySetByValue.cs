// Translated from behavioral/dynamodb/check_update_item_in_condition_matches_binary_set_by_value.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-in-condition-matches-binary-set-by-value</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemInConditionMatchesBinarySetByValue
{
    private const string Check = "update-item-in-condition-matches-binary-set-by-value";

    /// <summary>
    /// IN compares a Binary Set attribute with each listed set by value, whatever the member
    /// order: a list holding an equal set lets the update apply; one holding only a subset fails it.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-in-condition-matches-binary-set-by-value")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-inbs-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(() => DropTable(
            ddb, table, waitMaxAttempts: Math.Max(5, (int)(Math.Max(30.0, Math.Min(180.0, ctx.TimeLeftSeconds - 10)) / 2)))());
        await ddb.UntilActive(
            table,
            Math.Max(30.0, Math.Min(240.0, ctx.TimeLeftSeconds - 60)),
            status => $"table never became ACTIVE; last status {Py.Repr(status)}");

        var key = Item(("id", S("digest-1")));
        var storedMembers = SortedBytes(new byte[][] { [0x00, 0xff], [0x10, 0x20, 0x30] });
        await ddb.PutItemAsync(table, Item(
            ("id", S("digest-1")),
            ("hashes", BS([0x00, 0xff], [0x10, 0x20, 0x30])),
            ("seen", N("0"))));

        // Only a subset and a disjoint set are listed: no candidate equals the stored set.
        var got = (await Refusal(
            () => ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                UpdateExpression = "SET seen = seen + :one",
                ConditionExpression = "hashes IN (:disjoint, :subset)",
                ExpressionAttributeValues = Item(
                    (":disjoint", BS([0x7f])),
                    (":subset", BS([0x00, 0xff])),
                    (":one", N("1"))),
            }),
            answer => $"the update was expected to be refused but returned {answer}")).CodeAndMessage();
        Ensure(
            Py.Equal(got, ConditionFailed),
            $"hashes IN (disjoint, subset) answered {Py.Repr(got)}");

        var before = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(before["seen"], N("0")) && Py.Equal(SortedBytes(before["hashes"].BS), storedMembers),
            $"after the failed IN condition the item is {Py.Repr(before)}");

        // The equal set is listed second, with its members in the opposite order.
        var hit = (await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET seen = seen + :one",
            ConditionExpression = "hashes IN (:disjoint, :same)",
            ExpressionAttributeValues = Item(
                (":disjoint", BS([0x7f])),
                (":same", BS([0x10, 0x20, 0x30], [0x00, 0xff])),
                (":one", N("1"))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        })).Attributes;
        Ensure(Py.Equal(hit, Item(("seen", N("1")))), $"hashes IN (disjoint, equal set) returned {Py.Repr(hit)}");

        var after = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(after["seen"], N("1")) && Py.Equal(SortedBytes(after["hashes"].BS), storedMembers),
            $"after the matching IN condition the item is {Py.Repr(after)}");
    }
}
