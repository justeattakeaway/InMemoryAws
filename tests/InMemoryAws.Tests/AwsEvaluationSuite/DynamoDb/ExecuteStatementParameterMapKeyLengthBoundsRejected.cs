// Translated from behavioral/dynamodb/check_execute_statement_parameter_map_key_length_bounds_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.execute-statement-parameter-map-key-length-bounds-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ExecuteStatementParameterMapKeyLengthBoundsRejected
{
    private const string Check = "execute-statement-parameter-map-key-length-bounds-rejected";
    private const int Widest = 65535;

    /// <summary>
    /// A PartiQL INSERT parameter map whose key is 1 or 65535 characters is stored as sent; an empty
    /// key or one of 65536 characters refuses the statement and stores no item.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.execute-statement-parameter-map-key-length-bounds-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-pqmap-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 150));
        await ddb.UntilActive(table, 300, status => $"table {table} still {Py.Repr(status)} after 300 s", intervalSeconds: 3);

        await Insert(ddb, table, "one-char", "k");
        var got = await Stored(ddb, table, "one-char");
        Ensure(
            Py.Equal(got, Item(("pk", S("one-char")), ("doc", M(("k", N("7")))))),
            $"a one-character map key should round-trip; stored item {Py.Repr(got)}");

        var widest = new string('m', Widest);
        await Insert(ddb, table, "widest", widest);
        got = await Stored(ddb, table, "widest");
        var keys = (got?.GetValueOrDefault("doc")?.M?.Keys.AsEnumerable() ?? []).Select(k => k.Length).Order().ToList();
        Ensure(keys.SequenceEqual([Widest]), $"a {Widest}-character map key should be stored; stored key lengths {Py.Repr(keys)}");
        Ensure(Py.Equal(got!["doc"].M[widest], N("7")), $"the widest key's value changed: {Py.Repr(got["doc"].M[widest])}");

        var over = (await Refusal(
            () => Insert(ddb, table, "too-wide", new string('m', Widest + 1)),
            output => $"the statement was accepted but must be refused; it returned {output}")).CodeAndMessage();
        var wantOver = ("ValidationException", "Attribute name is too large, must be less than 65536 bytes");
        Ensure(over == wantOver, $"a {Widest + 1}-character map key gave {Py.Repr(over)}, expected {Py.Repr(wantOver)}");
        Ensure(await Stored(ddb, table, "too-wide") is null, "the refused INSERT stored an item");

        var empty = (await Refusal(
            () => Insert(ddb, table, "empty-key", ""),
            output => $"the statement was accepted but must be refused; it returned {output}")).CodeAndMessage();
        var wantEmpty = ("ValidationException", "Empty attribute name");
        Ensure(empty == wantEmpty, $"an empty map key gave {Py.Repr(empty)}, expected {Py.Repr(wantEmpty)}");
        Ensure(await Stored(ddb, table, "empty-key") is null, "the refused INSERT stored an item");
    }

    /// <summary>INSERT one item whose <c>doc</c> attribute is a parameter map holding the single key <paramref name="mapKey"/>.</summary>
    private static Task<ExecuteStatementResponse> Insert(IAmazonDynamoDB ddb, string table, string pk, string mapKey) =>
        ddb.ExecuteStatementAsync(new ExecuteStatementRequest
        {
            Statement = $"INSERT INTO \"{table}\" VALUE {{'pk': ?, 'doc': ?}}",
            Parameters = [S(pk), M((mapKey, N("7")))],
        });

    private static Task<Dictionary<string, AttributeValue>?> Stored(IAmazonDynamoDB ddb, string table, string pk) =>
        ddb.ConsistentItem(table, Item(("pk", S(pk))));
}
