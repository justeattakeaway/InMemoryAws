// Translated from behavioral/dynamodb/check_batch_get_item_attributes_to_get_name_over_65535_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.batch-get-item-attributes-to-get-name-over-65535-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class BatchGetItemAttributesToGetNameOver65535Rejected
{
    private const string Check = "batch-get-item-attributes-to-get-name-over-65535-rejected";
    private const int NameMax = 65535;

    /// <summary>
    /// BatchGetItem projects an attribute whose name is exactly 65535 characters through
    /// AttributesToGet, and refuses a 65536-character name in that list.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.batch-get-item-attributes-to-get-name-over-65535-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-bgatg-");
        await ddb.CreateKeyedTable(table, "doc", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 150));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var widest = new string('w', NameMax);
        var stored = Item(("doc", S("memo")), (widest, S("kept")), ("other", N("3")));
        await ddb.PutItemAsync(table, stored);

        BatchGetItemRequest Read(string name) => new()
        {
            RequestItems = new()
            {
                [table] = new KeysAndAttributes { Keys = [Item(("doc", S("memo")))], AttributesToGet = [name], ConsistentRead = true },
            },
        };

        var reply = await ddb.BatchGetItemAsync(Read(widest));
        var rows = reply.Responses[table];
        Ensure(
            rows.Count == 1 && Py.Equal(rows[0], Item((widest, S("kept")))),
            $"projecting the {NameMax}-char name returned {rows.Count} row(s) with attribute name " +
            $"lengths {Py.Repr(rows.Select(r => r.Keys.Select(n => n.Length).Order().ToList()))}, expected one row of only that name");
        Ensure(reply.UnprocessedKeys is not { Count: > 0 }, $"keys left unprocessed: {Py.Repr(reply.UnprocessedKeys)}");

        var tooWide = widest + "w";
        var got = (await Refusal(
            () => ddb.BatchGetItemAsync(Read(tooWide)),
            answer => $"the call should have been refused; it returned {answer}")).CodeAndMessage();
        var want = ("ValidationException", $"Attribute name is too large, must be less than {NameMax + 1} bytes");
        var message = got.Message ?? "";
        Ensure(
            got == want,
            $"a {NameMax + 1}-char AttributesToGet name answered {Py.Repr(got.Code)} {Py.Repr(message[..Math.Min(200, message.Length)])}, " +
            $"expected {Py.Repr(want)}");

        var whole = await ddb.ConsistentItem(table, Item(("doc", S("memo"))));
        Ensure(Py.Equal(whole, stored), "the item changed across the reads");
    }
}
