// Translated from behavioral/dynamodb/check_update_add_number_keeps_exact_decimal_digits.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-add-number-keeps-exact-decimal-digits</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateAddNumberKeepsExactDecimalDigits
{
    private const string Check = "update-add-number-keeps-exact-decimal-digits";

    /// <summary>
    /// ADD on a Number attribute is exact decimal arithmetic: 0.1 + 0.2 stores 0.3, a missing
    /// attribute starts from 0, and a 38-digit value gains 1 without losing a digit.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-add-number-keeps-exact-decimal-digits")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = await OpenTable(ctx, ddb);
        var key = Item(("id", S("account-7")));
        await ddb.PutItemAsync(table, Item(("id", S("account-7")), ("balance", N("0.1"))));

        var afterFirst = await Add(ddb, table, key, "balance", "0.2");
        Ensure(
            Py.Equal(afterFirst, Item(("balance", N("0.3")))),
            $"ADD 0.2 to a stored 0.1 returned {Py.Repr(afterFirst)}, expected exactly 0.3");

        var afterRefund = await Add(ddb, table, key, "balance", "-0.30");
        Ensure(
            Py.Equal(afterRefund, Item(("balance", N("0")))),
            $"ADD -0.30 to a stored 0.3 returned {Py.Repr(afterRefund)}, expected 0");

        var big = new string('9', 37) + "8";
        var seeded = await Add(ddb, table, key, "counter", big);
        Ensure(
            Py.Equal(seeded, Item(("counter", N(big)))),
            $"ADD {big} to an absent attribute returned {Py.Repr(seeded)}, expected it to start from 0");
        var bumped = await Add(ddb, table, key, "counter", "1");
        Ensure(
            Py.Equal(bumped, Item(("counter", N(new string('9', 38))))),
            $"ADD 1 to the 38-digit {big} returned {Py.Repr(bumped)}, expected {new string('9', 38)}");

        await Add(ddb, table, key, "split", "1.50");
        var halves = await Add(ddb, table, key, "split", "1.50");
        Ensure(
            Py.Equal(halves, Item(("split", N("3")))),
            $"ADD 1.50 twice to an absent attribute returned {Py.Repr(halves)}, expected 3");

        var stored = await ddb.ConsistentItem(table, key);
        var expected = Item(
            ("id", S("account-7")),
            ("balance", N("0")),
            ("counter", N(new string('9', 38))),
            ("split", N("3")));
        Ensure(Py.Equal(stored, expected), $"a consistent read returned {Py.Repr(stored)}, expected {Py.Repr(expected)}");
    }

    /// <summary>An on-demand table keyed by a string `id`, ACTIVE, its delete registered.</summary>
    private static async Task<string> OpenTable(FidelityContext ctx, IAmazonDynamoDB ddb)
    {
        var name = FidelityContext.UniqueName("sim2real-ledger-");
        await ddb.CreateKeyedTable(name, "id", Check);
        ctx.OnCleanup(DropTable(ddb, name, waitMaxAttempts: 60));
        await ddb.UntilActive(
            name,
            Math.Max(30.0, Math.Min(240.0, ctx.TimeLeftSeconds - 60.0)),
            status => $"table {name} still {Py.Repr(status)} when its wait ran out");
        return name;
    }

    private static async Task<Dictionary<string, AttributeValue>> Add(
        IAmazonDynamoDB ddb, string table, Dictionary<string, AttributeValue> key, string attr, string amount) =>
        (await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "ADD #a :amt",
            ExpressionAttributeNames = Names(("#a", attr)),
            ExpressionAttributeValues = Item((":amt", N(amount))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        })).Attributes;
}
