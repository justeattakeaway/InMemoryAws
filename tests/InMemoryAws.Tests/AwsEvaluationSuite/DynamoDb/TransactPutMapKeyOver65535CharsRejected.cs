// Translated from behavioral/dynamodb/check_transact_put_map_key_over_65535_chars_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.transact-put-map-key-over-65535-chars-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class TransactPutMapKeyOver65535CharsRejected
{
    private const string Check = "transact-put-map-key-over-65535-chars-rejected";
    private const int MaxName = 65535;

    /// <summary>
    /// A TransactWriteItems Put whose map value holds a key of 65535 characters commits, and one
    /// of 65536 refuses the whole transaction, so its other, valid Put writes nothing either.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.transact-put-map-key-over-65535-chars-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-behav-ddb-mapkey-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 60);

        var atLimit = new string('k', MaxName);
        await ddb.TransactWriteItemsAsync(new TransactWriteItemsRequest { TransactItems = [Put(table, "at-limit", (atLimit, S("fits")))] });
        var stored = await ddb.ConsistentItem(table, Item(("pk", S("at-limit"))));
        var doc = stored?.GetValueOrDefault("doc")?.M ?? [];
        Ensure(
            doc.Keys.SequenceEqual([atLimit]),
            $"the map read back holds keys of lengths {Py.Repr(doc.Keys.Select(k => k.Length).ToList())}, expected [{MaxName}]");
        Ensure(Py.Equal(doc[atLimit], S("fits")), $"the map value read back is {Py.Repr(doc[atLimit])}");

        var over = new string('k', MaxName + 1);
        var (code, message) = (await Refusal(
            () => ddb.TransactWriteItemsAsync(new TransactWriteItemsRequest
            {
                TransactItems = [Put(table, "companion", ("small", S("valid"))), Put(table, "over-limit", (over, S("too long")))],
            }),
            answer => $"the transaction was accepted: {answer}")).CodeAndMessage();
        Ensure(
            (code, message) == ("ValidationException", "Attribute name is too large, must be less than 65536 bytes"),
            $"a 65536-character map key gave {Py.Repr(code)} / {Py.Repr((message ?? "")[..Math.Min(400, (message ?? "").Length)])} (len {(message ?? "").Length})");

        foreach (var pk in new[] { "companion", "over-limit" })
        {
            var left = await ddb.ConsistentItem(table, Item(("pk", S(pk))));
            Ensure(left is null, $"the refused transaction still wrote item {Py.Repr(pk)}");
        }
    }

    private static TransactWriteItem Put(string table, string pk, params (string Name, AttributeValue Value)[] doc) =>
        new() { Put = new Put { TableName = table, Item = Item(("pk", S(pk)), ("doc", M(doc))) } };
}
