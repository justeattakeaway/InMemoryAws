// Translated from behavioral/dynamodb/check_transact_write_update_set_name_placeholder_over_65535_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.transact-write-update-set-name-placeholder-over-65535-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class TransactWriteUpdateSetNamePlaceholderOver65535Rejected
{
    private const string Check = "transact-write-update-set-name-placeholder-over-65535-rejected";
    private const int Longest = 65535;

    /// <summary>
    /// A transactional Update setting an attribute named by a 65536-character placeholder value is
    /// refused and adds nothing; at 65535 characters the item gains exactly that attribute.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.transact-write-update-set-name-placeholder-over-65535-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-txupd-name-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 60);

        var key = Item(("pk", S("gauge")));
        var seeded = Item(("pk", S("gauge")), ("unit", S("kPa")));
        await ddb.PutItemAsync(table, seeded);

        var (code, message) = (await Refusal(
            () => ddb.TransactWriteItemsAsync(new TransactWriteItemsRequest { TransactItems = [Set(table, key, new string('w', Longest + 1))] }),
            answer => $"the call was accepted, answering {answer}")).CodeAndMessage();
        var wantMessage = $"Attribute name is too large, must be less than {Longest + 1} bytes for key #col";
        Ensure(code == "ValidationException", $"a {Longest + 1}-character name answered {Py.Repr(code)}");
        Ensure(
            message == wantMessage,
            $"the refusal's message ({(message ?? "").Length} chars) was {Py.Repr((message ?? "")[..Math.Min(300, (message ?? "").Length)])}, expected {Py.Repr(wantMessage)}");
        var kept = await ddb.ConsistentItem(table, key);
        Ensure(
            Py.Equal(kept, seeded),
            $"the refused update changed the item; attribute name lengths now {Py.Repr(Lengths(kept))}");

        var longest = new string('w', Longest);
        await ddb.TransactWriteItemsAsync(new TransactWriteItemsRequest { TransactItems = [Set(table, key, longest)] });
        var after = await ddb.ConsistentItem(table, key);
        Ensure(
            Py.Equal(after, Item(("pk", S("gauge")), ("unit", S("kPa")), (longest, N("42")))),
            $"the accepted update left attribute name lengths {Py.Repr(Lengths(after))}" +
            $" and value {Py.Repr(after?.GetValueOrDefault(longest))}, expected the seeded item plus one " +
            $"{Longest}-character attribute holding 42");
    }

    private static List<int> Lengths(Dictionary<string, AttributeValue>? item) =>
        (item?.Keys.AsEnumerable() ?? []).Select(k => k.Length).Order().ToList();

    /// <summary>The check's <c>_set</c>: a one-action transaction setting the attribute <paramref name="name"/> through the <c>#col</c> placeholder.</summary>
    private static TransactWriteItem Set(string table, Dictionary<string, AttributeValue> key, string name) => new()
    {
        Update = new Update
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET #col = :v",
            ExpressionAttributeNames = Names(("#col", name)),
            ExpressionAttributeValues = Item((":v", N("42"))),
        },
    };
}
