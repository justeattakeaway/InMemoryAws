// Translated from behavioral/dynamodb/check_execute_transaction_parameter_map_key_over_65535_chars_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.execute-transaction-parameter-map-key-over-65535-chars-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ExecuteTransactionParameterMapKeyOver65535CharsRejected
{
    private const string Check = "execute-transaction-parameter-map-key-over-65535-chars-rejected";

    /// <summary>
    /// A map parameter in ExecuteTransaction takes a 65535-character key but not a 65536-character
    /// or an empty one; either refusal fails the whole call, so its valid sibling insert is not written.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.execute-transaction-parameter-map-key-over-65535-chars-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-txmapkey-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var longest = new string('k', 65535);
        await ddb.ExecuteTransactionAsync(new ExecuteTransactionRequest
        {
            TransactStatements = [Insert(table, "at-limit", (longest, S("long"))), Insert(table, "plain", ("note", S("valid")))],
        });
        var atLimit = await Stored(ddb, table, "at-limit");
        Ensure(
            atLimit is not null && Py.Equal(atLimit.GetValueOrDefault("doc"), M((longest, S("long")))),
            $"the 65535-character map key did not round-trip; stored key lengths " +
            $"{Py.Repr((atLimit?.GetValueOrDefault("doc")?.M?.Keys.AsEnumerable() ?? []).Select(k => k.Length).Order().ToList())}");
        var plain = await Stored(ddb, table, "plain");
        Ensure(
            Py.Equal(plain, Item(("id", S("plain")), ("doc", M(("note", S("valid")))))),
            $"the sibling insert of the accepted transaction reads {Py.Repr(plain)}");

        var tooLong = new string('k', 65536);
        var got = (await Refusal(
            () => ddb.ExecuteTransactionAsync(new ExecuteTransactionRequest
            {
                TransactStatements = [Insert(table, "sibling-a", ("note", S("valid"))), Insert(table, "over-limit", (tooLong, S("long")))],
            }),
            answer => $"ExecuteTransaction was expected to be refused but returned {answer}")).CodeAndMessage();
        Ensure(
            got == ("ValidationException", "Attribute name is too large, must be less than 65536 bytes"),
            $"a 65536-character map key answered {Py.Repr(got)}");

        got = (await Refusal(
            () => ddb.ExecuteTransactionAsync(new ExecuteTransactionRequest
            {
                TransactStatements = [Insert(table, "sibling-b", ("note", S("valid"))), Insert(table, "empty-key", ("", S("blank")))],
            }),
            answer => $"ExecuteTransaction was expected to be refused but returned {answer}")).CodeAndMessage();
        Ensure(got == ("ValidationException", "Empty attribute name"), $"an empty map key answered {Py.Repr(got)}");

        foreach (var ident in new[] { "sibling-a", "over-limit", "sibling-b", "empty-key" })
        {
            var item = await Stored(ddb, table, ident);
            Ensure(item is null, $"a refused transaction still wrote {Py.Repr(ident)}: attributes {Py.Repr(Sorted(item?.Keys))}");
        }
    }

    /// <summary>The check's <c>_insert</c>: one parameterised INSERT whose <c>doc</c> attribute is the map <paramref name="doc"/>.</summary>
    private static ParameterizedStatement Insert(string table, string ident, params (string Name, AttributeValue Value)[] doc) => new()
    {
        Statement = $"INSERT INTO \"{table}\" VALUE {{'id': ?, 'doc': ?}}",
        Parameters = [S(ident), M(doc)],
    };

    private static Task<Dictionary<string, AttributeValue>?> Stored(IAmazonDynamoDB ddb, string table, string ident) =>
        ddb.ConsistentItem(table, Item(("id", S(ident))));
}
