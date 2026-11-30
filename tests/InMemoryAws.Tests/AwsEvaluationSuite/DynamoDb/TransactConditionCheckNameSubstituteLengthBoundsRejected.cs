// Translated from behavioral/dynamodb/check_transact_condition_check_name_substitute_length_bounds_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.transact-condition-check-name-substitute-length-bounds-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class TransactConditionCheckNameSubstituteLengthBoundsRejected
{
    private const string Check = "transact-condition-check-name-substitute-length-bounds-rejected";
    private const int Longest = 65535;

    /// <summary>
    /// A ConditionCheck's ExpressionAttributeNames value of 65535 characters resolves to a stored
    /// attribute and lets the transaction commit; an empty value or one of 65536 characters is refused
    /// and the transaction's Put writes nothing.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.transact-condition-check-name-substitute-length-bounds-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-ccname-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 150));
        await ddb.UntilActive(table, 300, status => $"table {table} still {Py.Repr(status)} after 300 s", intervalSeconds: 3);

        var longest = new string('q', Longest);
        await ddb.PutItemAsync(table, Item(("pk", S("anchor")), (longest, S("present"))));

        await Probe(ddb, table, "at-limit", longest);
        var got = await Stored(ddb, table, "at-limit");
        Ensure(
            Py.Equal(got, Item(("pk", S("at-limit")), ("v", S("written")))),
            $"a {Longest}-character name substitute should let the Put commit; stored item {Py.Repr(got)}");

        static string Accepted(string output) => $"the call was accepted but must be refused; it returned {output}";
        var over = (await Refusal(() => Probe(ddb, table, "over-limit", new string('q', Longest + 1)), Accepted)).CodeAndMessage();
        var wantOver = ("ValidationException", "Attribute name is too large, must be less than 65536 bytes for key #n");
        Ensure(over == wantOver, $"a {Longest + 1}-character substitute gave {Py.Repr(over)}, expected {Py.Repr(wantOver)}");
        Ensure(await Stored(ddb, table, "over-limit") is null, "the refused transaction's Put was written");

        var empty = (await Refusal(() => Probe(ddb, table, "empty-name", ""), Accepted)).CodeAndMessage();
        var wantEmpty = ("ValidationException", "ExpressionAttributeNames contains invalid value: Empty attribute name for key #n");
        Ensure(empty == wantEmpty, $"an empty substitute gave {Py.Repr(empty)}, expected {Py.Repr(wantEmpty)}");
        Ensure(await Stored(ddb, table, "empty-name") is null, "the refused transaction's Put was written");

        var anchor = await Stored(ddb, table, "anchor");
        Ensure(
            anchor is not null && Py.Equal(anchor.GetValueOrDefault(longest), S("present")),
            $"the anchor item lost its {Longest}-character attribute: keys {Py.Repr((anchor?.Keys.AsEnumerable() ?? []).Select(k => k.Length).Order().ToList())}");
    }

    /// <summary>The check's <c>_probe</c>: a ConditionCheck naming <paramref name="substitute"/> through <c>#n</c>, then a Put of <paramref name="marker"/>.</summary>
    private static Task<TransactWriteItemsResponse> Probe(IAmazonDynamoDB ddb, string table, string marker, string substitute) =>
        ddb.TransactWriteItemsAsync(new TransactWriteItemsRequest
        {
            TransactItems =
            [
                new TransactWriteItem
                {
                    ConditionCheck = new ConditionCheck
                    {
                        TableName = table,
                        Key = Item(("pk", S("anchor"))),
                        ConditionExpression = "attribute_exists(#n)",
                        ExpressionAttributeNames = Names(("#n", substitute)),
                    },
                },
                new TransactWriteItem { Put = new Put { TableName = table, Item = Item(("pk", S(marker)), ("v", S("written"))) } },
            ],
        });

    private static Task<Dictionary<string, AttributeValue>?> Stored(IAmazonDynamoDB ddb, string table, string pk) =>
        ddb.ConsistentItem(table, Item(("pk", S(pk))));
}
