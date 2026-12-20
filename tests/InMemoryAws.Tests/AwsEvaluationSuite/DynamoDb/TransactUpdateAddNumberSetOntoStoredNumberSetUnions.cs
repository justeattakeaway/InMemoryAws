// Translated from behavioral/dynamodb/check_transact_update_add_number_set_onto_stored_number_set_unions.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Globalization;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbTransactChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.transact-update-add-number-set-onto-stored-number-set-unions</summary>
[Category("AwsEvaluationSuite")]
public sealed class TransactUpdateAddNumberSetOntoStoredNumberSetUnions
{
    private const string Check = "transact-update-add-number-set-onto-stored-number-set-unions";
    private const string BadOperand = "An operand in the update expression has an incorrect data type";

    private static readonly (string?, string?) Cancelled = (
        "TransactionCanceledException",
        "Transaction cancelled, please refer cancellation reasons for specific reasons " +
        "[ValidationError]");

    /// <summary>
    /// A TransactWriteItems Update with ADD of a Number Set onto a stored Number Set commits the
    /// union by numeric value (1.50 merges with 1.5); a String Set operand there cancels instead.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.transact-update-add-number-set-onto-stored-number-set-unions")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-txns-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table));
        await ddb.UntilActive(table, Math.Max(30.0, ctx.TimeLeftSeconds - 40.0), _ => "the table did not reach ACTIVE");

        var key = Item(("pk", S("lanes")));
        await ddb.PutItemAsync(table, Item(("pk", S("lanes")), ("open", NS("1.5", "3")), ("zone", S("north"))));

        TransactWriteItemsRequest Add(AttributeValue operand) => new()
        {
            TransactItems =
            [
                new TransactWriteItem
                {
                    Update = new Update
                    {
                        TableName = table,
                        Key = key,
                        UpdateExpression = "ADD #o :more",
                        ExpressionAttributeNames = Names(("#o", "open")),
                        ExpressionAttributeValues = Item((":more", operand)),
                    },
                },
            ],
        };

        var resp = await Refusal(
            () => ddb.TransactWriteItemsAsync(Add(SS("7"))),
            answer => $"ADD of a String Set onto a Number Set committed: {answer}");
        var got = resp.CodeAndMessage();
        Ensure(got == Cancelled, $"the String Set operand answered {Py.Repr(got)}, expected {Py.Repr(Cancelled)}");
        var reasons = resp.BotoReasons();
        Ensure(Py.Equal(reasons, new List<Dictionary<string, object?>> { Reason("ValidationError", BadOperand) }), $"reasons {Py.Repr(reasons)}");
        var held = (await ddb.ConsistentItem(table, key))!;
        Ensure(Numeric(held["open"]).SequenceEqual([1.5m, 3m]), $"open became {Py.Repr(held["open"])}");

        await ddb.TransactWriteItemsAsync(Add(NS("5", "1.50", "2")));
        var item = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Numeric(item["open"]).SequenceEqual([1.5m, 2m, 3m, 5m]),
            $"the committed ADD left open as {Py.Repr(item["open"])}, expected the set 1.5, 2, 3, 5");
        Ensure(Py.Equal(item["zone"], S("north")), $"a sibling attribute changed to {Py.Repr(item["zone"])}");
    }

    private static List<decimal> Numeric(AttributeValue attr) =>
        [.. attr.NS.Select(v => decimal.Parse(v, NumberStyles.Float, CultureInfo.InvariantCulture)).Order()];
}
