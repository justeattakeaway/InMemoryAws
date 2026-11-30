// Translated from behavioral/dynamodb/check_ddb_wf_consistent_read_on_gsi_query_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.WfEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-wf-consistent-read-on-gsi-query-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbWfConsistentReadOnGsiQueryRejected
{
    private const string Check = "ddb-wf-consistent-read-on-gsi-query-rejected";

    /// <summary>
    /// A Query naming an absent index, with ConsistentRead=True added, is refused for the same
    /// missing-index reason as the flag-free call, not for the flag; the identical flag against the
    /// table's real GSI is refused instead for consistency, with a different exact message.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-wf-consistent-read-on-gsi-query-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await Seed(ctx, Check, "sim2real-ddbwf-cr-", null, WorkflowIndex(ProjectionType.ALL));
        await PollIndex(ddb, name, WfIndex, Rows.Count);
        var alpha = Rows.Count(r => r.WorkflowId == "wf-alpha");
        QueryRequest BaseQuery(string index, bool? consistent = null) => new()
        {
            TableName = name,
            IndexName = index,
            ConsistentRead = consistent,
            KeyConditionExpression = "workflowId = :w",
            ExpressionAttributeValues = Item((":w", S("wf-alpha"))),
        };

        // Positive control: the real GSI, read eventually, answers.
        var eventual = await ddb.QueryAsync(BaseQuery(WfIndex));
        Ensure(eventual.Count == alpha, $"the eventually consistent GSI query returned {eventual.Count} items, expected {alpha}");

        // Break ONE thing: an index name the table does not have, flag omitted.
        var (codeAbsent, msgAbsent) = await Error(() => ddb.QueryAsync(BaseQuery("NoSuchWorkflowIndex")));
        Ensure(codeAbsent == "ValidationException", $"querying an absent index raised {Py.Repr(codeAbsent)}, expected 'ValidationException'");

        // Break the SAME absent index AND add ConsistentRead=True: two independent objections at once.
        var (codeBoth, msgBoth) = await Error(() => ddb.QueryAsync(BaseQuery("NoSuchWorkflowIndex", true)));
        Ensure(codeBoth == "ValidationException", $"an absent index with ConsistentRead=True raised {Py.Repr(codeBoth)}, expected 'ValidationException'");
        Ensure(
            msgBoth == msgAbsent,
            "adding ConsistentRead=True to an already-absent index changed the message from " +
            $"{Py.Repr(msgAbsent)} to {Py.Repr(msgBoth)}: a caller fixing only the flag would expect the SAME " +
            "missing-index complaint to persist");

        // Contrast: the REAL index's ConsistentRead flag is refused for consistency, with a different
        // exact message, so the absent-index message above is about resolution, not the flag.
        var (codeReal, msgReal) = await Error(() => ddb.QueryAsync(BaseQuery(WfIndex, true)));
        Ensure(
            codeReal == "ValidationException",
            $"a strongly consistent read against the real GSI raised {Py.Repr(codeReal)}, expected " +
            "'ValidationException'");
        const string expectedRealMessage = "Consistent reads are not supported on global secondary indexes";
        Ensure(
            msgReal == expectedRealMessage,
            $"a strongly consistent read against the real GSI raised message {Py.Repr(msgReal)}, expected " +
            $"{Py.Repr(expectedRealMessage)}");
        Ensure(
            msgReal != msgAbsent,
            "the real-index consistency refusal and the absent-index refusal carry the IDENTICAL " +
            $"message {Py.Repr(msgReal)}, so a caller could not tell the two failures apart");
    }
}
