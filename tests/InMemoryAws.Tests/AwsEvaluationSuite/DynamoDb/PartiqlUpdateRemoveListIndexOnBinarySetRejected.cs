// Translated from behavioral/dynamodb/check_partiql_update_remove_list_index_on_binary_set_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.partiql-update-remove-list-index-on-binary-set-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PartiqlUpdateRemoveListIndexOnBinarySetRejected
{
    private const string Check = "partiql-update-remove-list-index-on-binary-set-rejected";
    private const string PathInvalid = "The document path provided in the update expression is invalid for update";

    /// <summary>
    /// A PartiQL UPDATE that REMOVEs an index of a Binary Set attribute is refused as an invalid
    /// document path and changes nothing, while REMOVE of a List index in the same form applies.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.partiql-update-remove-list-index-on-binary-set-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-pqbsrm-");
        var budget = Math.Max(30.0, ctx.TimeLeftSeconds - 60.0);
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 60));
        await ddb.UntilActive(table, budget, state => $"{Py.Repr(table)} is {Py.Repr(state)}, not ACTIVE, after {budget:F0}s");

        var key = Item(("pk", S("keyring")));
        await ddb.PutItemAsync(table, Item(
            ("pk", S("keyring")),
            ("fingerprints", BS([0xa1], [0xb2], [0xc3])),
            ("history", L(S("first"), S("second"), S("third")))));

        Func<Task<ExecuteStatementResponse>> Statement(string path) => () => ddb.ExecuteStatementAsync(new ExecuteStatementRequest
        {
            Statement = $"UPDATE \"{table}\" REMOVE {path} WHERE pk = ?",
            Parameters = [S("keyring")],
        });

        async Task<Dictionary<string, AttributeValue>> Stored() => await ddb.ConsistentItem(table, key) ?? [];

        foreach (var path in new[] { "fingerprints[0]", "fingerprints[2]" })
        {
            var got = (await Refusal(Statement(path), answer => $"the statement was accepted: {answer}")).CodeAndMessage();
            Ensure(
                got == ("ValidationException", PathInvalid),
                $"UPDATE ... REMOVE {path} on a Binary Set answered {Py.Repr(got)}, expected " +
                $"('ValidationException', {Py.Repr(PathInvalid)})");
        }

        var held = await Stored();
        byte[][] members = [[0xa1], [0xb2], [0xc3]];
        Ensure(
            Py.Equal(SortedBytes(held.GetValueOrDefault("fingerprints")?.BS), members),
            $"the Binary Set after the refused statements is {Py.Repr(held.GetValueOrDefault("fingerprints"))}");
        Ensure(
            held["history"].L.Select(e => e.S).SequenceEqual(["first", "second", "third"]),
            $"the List changed although nothing was applied: {Py.Repr(held["history"])}");

        // Legal neighbour: the same statement on a List index removes that element.
        await Statement("history[1]")();
        var after = await Stored();
        Ensure(
            after["history"].L.Select(e => e.S).SequenceEqual(["first", "third"]),
            $"REMOVE history[1] left {Py.Repr(after["history"])}, expected first and third");
        Ensure(
            Py.Equal(SortedBytes(after["fingerprints"].BS), members),
            $"the Binary Set changed beside the List REMOVE: {Py.Repr(after["fingerprints"])}");
    }
}
