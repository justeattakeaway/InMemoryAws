// Translated from behavioral/dynamodb/check_transact_write_put_condition_name_placeholder_over_65535_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.transact-write-put-condition-name-placeholder-over-65535-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class TransactWritePutConditionNamePlaceholderOver65535Rejected
{
    private const string Check = "transact-write-put-condition-name-placeholder-over-65535-rejected";
    private const int Longest = 65535;

    /// <summary>
    /// A transactional Put whose condition names a 65536-character attribute is refused and writes
    /// nothing; at 65535 characters the placeholder resolves to the stored attribute and the Put lands.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.transact-write-put-condition-name-placeholder-over-65535-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-txput-name-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 60);

        var atLimit = new string('q', Longest);
        var pastLimit = new string('q', Longest + 1);
        var key = Item(("pk", S("ledger")));
        var seeded = Item(("pk", S("ledger")), (atLimit, S("marker")), ("phase", S("seeded")));
        await ddb.PutItemAsync(table, seeded);

        // attribute_not_exists holds for the longer name, so a target that accepts it would overwrite.
        var (code, message) = (await Refusal(
            () => ddb.TransactWriteItemsAsync(new TransactWriteItemsRequest
            {
                TransactItems = [Put(table, Item(("pk", S("ledger")), ("phase", S("overwritten"))), "attribute_not_exists(#attr)", pastLimit)],
            }),
            answer => $"the call was accepted, answering {answer}")).CodeAndMessage();
        var wantMessage = $"Attribute name is too large, must be less than {Longest + 1} bytes for key #attr";
        Ensure(code == "ValidationException", $"a {Longest + 1}-character name answered {Py.Repr(code)}");
        Ensure(
            message == wantMessage,
            $"the refusal's message ({(message ?? "").Length} chars) was {Py.Repr((message ?? "")[..Math.Min(300, (message ?? "").Length)])}, expected {Py.Repr(wantMessage)}");
        var kept = await ddb.ConsistentItem(table, key);
        Ensure(
            Py.Equal(kept, seeded),
            $"the refused transaction changed the item; phase is now {Py.Repr(kept?.GetValueOrDefault("phase"))}");

        await ddb.TransactWriteItemsAsync(new TransactWriteItemsRequest
        {
            TransactItems = [Put(table, Item(("pk", S("ledger")), ("phase", S("replaced"))), "attribute_exists(#attr)", atLimit)],
        });
        var after = await ddb.ConsistentItem(table, key);
        Ensure(
            Py.Equal(after, Item(("pk", S("ledger")), ("phase", S("replaced")))),
            $"the accepted Put should replace the whole item; read back keys " +
            $"{Py.Repr((after?.Keys.AsEnumerable() ?? []).Select(k => k.Length).Order().ToList())} by length and phase {Py.Repr(after?.GetValueOrDefault("phase"))}");
    }

    /// <summary>The check's <c>_put</c>: a one-action transaction putting <paramref name="item"/> under <paramref name="condition"/> with <c>#attr</c> -> <paramref name="name"/>.</summary>
    private static TransactWriteItem Put(string table, Dictionary<string, AttributeValue> item, string condition, string name) => new()
    {
        Put = new Put
        {
            TableName = table,
            Item = item,
            ConditionExpression = condition,
            ExpressionAttributeNames = Names(("#attr", name)),
        },
    };
}
