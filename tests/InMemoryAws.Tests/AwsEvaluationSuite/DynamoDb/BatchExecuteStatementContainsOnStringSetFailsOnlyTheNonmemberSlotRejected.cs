// Translated from behavioral/dynamodb/check_batch_execute_statement_contains_on_string_set_fails_only_the_nonmember_slot_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbBoundedWaits;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.batch-execute-statement-contains-on-string-set-fails-only-the-nonmember-slot-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class BatchExecuteStatementContainsOnStringSetFailsOnlyTheNonmemberSlotRejected
{
    private const string Check = "batch-execute-statement-contains-on-string-set-fails-only-the-nonmember-slot-rejected";
    private static readonly (string?, string?) Failed = ("ConditionalCheckFailed", "The conditional request failed");

    /// <summary>
    /// In one BatchExecuteStatement, a WHERE contains() on a String Set fails only the slot whose
    /// set lacks the whole element, with ConditionalCheckFailed, while the member slot applies.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/ql-functions.contains.html
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/ql-reference.multiplestatements.batching.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.batch-execute-statement-contains-on-string-set-fails-only-the-nonmember-slot-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-bes-ss-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 120));
        await ddb.UntilActive(table, Cap(ctx, 180.0, 60.0, 10.0), status => $"table never reached ACTIVE; last status {Py.Repr(status)}");

        var holder = Item(("pk", S("member")), ("roles", SS("editor", "viewer")), ("hits", N("0")));
        var near = Item(("pk", S("near-miss")), ("roles", SS("editors", "viewer")), ("hits", N("0")));
        await ddb.PutItemAsync(table, holder);
        await ddb.PutItemAsync(table, near);

        var answers = (await ddb.BatchExecuteStatementAsync(new BatchExecuteStatementRequest
        {
            Statements = [Bump(table, "member", "editor"), Bump(table, "near-miss", "editor")],
        })).Responses;
        Ensure(answers.Count == 2, $"two statements were sent but {answers.Count} answers came back");
        Ensure(
            answers[0].Error is null,
            $"contains(roles, 'editor') on a set holding 'editor' failed its slot: {Py.Repr(CodeAndMessage(answers[0]))}");
        var got = CodeAndMessage(answers[1]);
        Ensure(
            got == Failed,
            $"contains(roles, 'editor') on a set holding only 'editors' answered {Py.Repr(got)}, " +
            $"expected {Py.Repr(Failed)}");

        async Task<Dictionary<string, AttributeValue>> Stored(string key) => await ddb.ConsistentItem(table, Item(("pk", S(key)))) ?? [];

        var applied = await Stored("member");
        Ensure(Py.Equal(applied.GetValueOrDefault("hits"), N("1")), $"the member slot left hits at {Py.Repr(applied.GetValueOrDefault("hits"))}");
        var kept = await Stored("near-miss");
        Ensure(Py.Equal(kept.GetValueOrDefault("hits"), N("0")), $"the failed slot still changed hits to {Py.Repr(kept.GetValueOrDefault("hits"))}");
        Ensure(
            Sorted(kept.GetValueOrDefault("roles")?.SS).SequenceEqual(["editors", "viewer"]),
            $"the failed slot's roles read back as {Py.Repr(kept.GetValueOrDefault("roles"))}");

        var only = (await ddb.BatchExecuteStatementAsync(new BatchExecuteStatementRequest
        {
            Statements = [Bump(table, "near-miss", "editors")],
        })).Responses;
        Ensure(
            only.Count == 1 && only[0].Error is null,
            $"contains(roles, 'editors') on a set holding 'editors' was refused: {Py.Repr(only.Select(CodeAndMessage).ToList())}");
        var after = await Stored("near-miss");
        Ensure(
            Py.Equal(after.GetValueOrDefault("hits"), N("1")),
            $"the whole-element neighbour left hits at {Py.Repr(after.GetValueOrDefault("hits"))}, expected 1");
    }

    private static (string? Code, string? Message) CodeAndMessage(BatchStatementResponse answer) => (answer.Error?.Code?.Value, answer.Error?.Message);

    private static BatchStatementRequest Bump(string table, string key, string member) => new()
    {
        Statement = $"UPDATE \"{table}\" SET \"hits\" = \"hits\" + 1 " +
            "WHERE \"pk\" = ? AND contains(\"roles\", ?)",
        Parameters = [S(key), S(member)],
    };
}
