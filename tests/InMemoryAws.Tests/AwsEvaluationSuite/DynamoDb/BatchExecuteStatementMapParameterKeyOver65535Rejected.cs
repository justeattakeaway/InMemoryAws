// Translated from behavioral/dynamodb/check_batch_execute_statement_map_parameter_key_over_65535_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.batch-execute-statement-map-parameter-key-over-65535-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class BatchExecuteStatementMapParameterKeyOver65535Rejected
{
    private const string Check = "batch-execute-statement-map-parameter-key-over-65535-rejected";
    private const int Limit = 65535;

    /// <summary>
    /// BatchExecuteStatement stores a 65535-character map parameter key and fails the slot of a
    /// 65536-character one with nothing written, while the sibling statement in the same batch runs.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.batch-execute-statement-map-parameter-key-over-65535-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-bes-mapkey-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.UntilActive(table, 180, status => $"table {Py.Repr(table)} still {Py.Repr(status)} after 180 s");

        var atLimit = new string('k', Limit);
        var ok = await ddb.BatchExecuteStatementAsync(new BatchExecuteStatementRequest { Statements = [Insert(table, "at-limit", atLimit)] });
        var slot = ok.Responses[0];
        Ensure(slot.Error is null, $"a {Limit}-character map key must be accepted; slot was {Py.Repr(slot.Error)}");
        var stored = await ddb.ConsistentItem(table, Item(("pk", S("at-limit"))));
        var doc = stored?.GetValueOrDefault("doc")?.M;
        Ensure(doc is not null, $"the at-limit item must be readable with its map; got {Py.Repr(stored)}");
        var lengths = doc.Keys.Select(k => k.Length).Order().ToList();
        Ensure(lengths.SequenceEqual([Limit]), $"stored map keys must be one of {Limit} characters; got lengths {Py.Repr(lengths)}");
        Ensure(Py.Equal(doc[atLimit], S("payload")), $"the at-limit map value must read back; got {Py.Repr(doc[atLimit])}");

        var over = new string('k', Limit + 1);
        var mixed = await ddb.BatchExecuteStatementAsync(new BatchExecuteStatementRequest
        {
            Statements = [Insert(table, "over-limit", over), Insert(table, "sibling", atLimit)],
        });
        var slots = mixed.Responses;
        Ensure(slots.Count == 2, $"one response per statement is owed; got {slots.Count}");
        var err = slots[0].Error;
        Ensure(err is not null, $"a {Limit + 1}-character map key must fail its slot; slot was {Py.Repr(slots[0].Item)}");
        var got = (err.Code?.Value, err.Message);
        Ensure(
            got == ("ValidationError", "Attribute name is too large, must be less than 65536 bytes"),
            $"slot error for the over-long key: expected ValidationError with the size message, got {Py.Repr(got)}");
        Ensure(slots[1].Error is null, $"the valid sibling statement must succeed; slot was {Py.Repr(slots[1].Error)}");
        var absent = await ddb.ConsistentItem(table, Item(("pk", S("over-limit"))));
        Ensure(absent is null, "the refused statement must write nothing; read an item");
        var sibling = await ddb.ConsistentItem(table, Item(("pk", S("sibling"))));
        var sibDoc = sibling?.GetValueOrDefault("doc")?.M ?? [];
        Ensure(
            sibDoc.ContainsKey(atLimit),
            $"the sibling item must be stored with its map; got keys of lengths {Py.Repr(sibDoc.Keys.Select(k => k.Length).Order())}");
    }

    /// <summary>One INSERT statement whose second parameter is a map holding <paramref name="key"/>.</summary>
    private static BatchStatementRequest Insert(string table, string pk, string key) => new()
    {
        Statement = $"INSERT INTO \"{table}\" VALUE {{'pk': ?, 'doc': ?}}",
        Parameters = [S(pk), M((key, S("payload")))],
    };
}
