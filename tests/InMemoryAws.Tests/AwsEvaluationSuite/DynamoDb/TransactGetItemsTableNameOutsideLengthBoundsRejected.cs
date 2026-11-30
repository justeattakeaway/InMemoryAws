// Translated from behavioral/dynamodb/check_transact_get_items_table_name_outside_length_bounds_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.transact-get-items-table-name-outside-length-bounds-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class TransactGetItemsTableNameOutsideLengthBoundsRejected
{
    private const string Check = "transact-get-items-table-name-outside-length-bounds-rejected";

    // A field, so the SDK's analyzers don't refuse the empty literal.
    private static readonly string EmptyName = string.Empty;

    /// <summary>
    /// A TransactGetItems Get whose TableName is empty, over 1024 characters, or a plain name over
    /// 255 refuses the whole read naming that action; a name or ARN within the bounds is served.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.transact-get-items-table-name-outside-length-bounds-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        // Config(parameter_validation=False): the .NET SDK doesn't validate client-side.
        var raw = ddb;
        var table = FidelityContext.UniqueName("sim2real-txget-len-");

        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 150));
        await ddb.UntilActive(table, 240, status => $"table never reached ACTIVE; last status {Py.Repr(status)}");

        var key = Item(("pk", S("order-17")));
        var other = Item(("pk", S("order-18")));
        await ddb.PutItemAsync(table, Item(("pk", S("order-17")), ("qty", N("4"))));
        await ddb.PutItemAsync(table, Item(("pk", S("order-18")), ("qty", N("9"))));

        TransactGetItem Get(string tableName, Dictionary<string, AttributeValue> k) => new() { Get = new Get { TableName = tableName, Key = k } };
        static string Accepted(string output) => $"the transaction was expected to be refused but returned {output}";

        var served = await ddb.TransactGetItemsAsync(new TransactGetItemsRequest { TransactItems = [Get(table, key)] });
        var items = served.Responses.Select(r => r.Item).ToList();
        Ensure(
            Py.Equal(items, new[] { Item(("pk", S("order-17")), ("qty", N("4"))) }),
            $"the valid single-Get transaction returned {Py.Repr(items)}, expected the stored item");

        var over = new string('t', 1025);
        var got = (await Refusal(
            () => ddb.TransactGetItemsAsync(new TransactGetItemsRequest { TransactItems = [Get(table, key), Get(over, other)] }),
            Accepted)).CodeAndMessage();
        var want = ("ValidationException", LengthMessage(1, "less than or equal to 1024"));
        Ensure(got == want, $"a 1025-character TableName at position 2 gave {Py.Repr(got)}, expected {Py.Repr(want)}");

        // At 1024 characters the member bound holds, and a value that is not an ARN is then held
        // to the 255-character table-name bound, reported with the value and a one-based index.
        var atLimit = new string('t', 1024);
        got = (await Refusal(
            () => ddb.TransactGetItemsAsync(new TransactGetItemsRequest { TransactItems = [Get(table, key), Get(atLimit, other)] }),
            Accepted)).CodeAndMessage();
        want = (
            "ValidationException",
            $"1 validation error detected: Value '{atLimit}' at " +
            "'transactItems.2.member.get.tableName' failed to satisfy constraint: " +
            "Member must have length less than or equal to 255");
        Ensure(got == want, $"a 1024-character TableName gave {Py.Repr(got)}, expected {Py.Repr(want)}");

        got = (await Refusal(
            () => raw.TransactGetItemsAsync(new TransactGetItemsRequest { TransactItems = [Get(table, key), Get(EmptyName, other)] }),
            Accepted)).CodeAndMessage();
        want = ("ValidationException", LengthMessage(1, "greater than or equal to 1"));
        Ensure(got == want, $"an empty TableName at position 2 gave {Py.Repr(got)}, expected {Py.Repr(want)}");

        // The table's own ARN is a TableName inside the bounds and addresses the same table.
        var arn = (await ddb.DescribeTableAsync(table)).Table.TableArn;
        served = await ddb.TransactGetItemsAsync(new TransactGetItemsRequest { TransactItems = [Get(table, key), Get(arn, other)] });
        items = served.Responses.Select(r => r.Item).ToList();
        Ensure(
            Py.Equal(items, new[] { Item(("pk", S("order-17")), ("qty", N("4"))), Item(("pk", S("order-18")), ("qty", N("9"))) }),
            $"the name and ARN Gets returned {Py.Repr(items)}, expected both stored items in request order");

        var stored = await ddb.ConsistentItem(table, key);
        Ensure(Py.Equal(stored, Item(("pk", S("order-17")), ("qty", N("4")))), $"the item read back as {Py.Repr(stored)}");
    }

    /// <summary>The check's <c>_length_message</c>: the refusal names the offending action by its zero-based index in TransactItems.</summary>
    private static string LengthMessage(int index, string bound) =>
        $"1 validation error detected: Value at 'TransactItems.{index}.member.Get.TableName' " +
        $"failed to satisfy constraint: Member must have length {bound}";
}
