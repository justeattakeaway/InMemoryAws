// Translated from behavioral/dynamodb/check_ddb_gsi_query_by_partition_key_returns_the_whole_record.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.GsiEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-gsi-query-by-partition-key-returns-the-whole-record</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbGsiQueryByPartitionKeyReturnsTheWholeRecord
{
    private const string Check = "ddb-gsi-query-by-partition-key-returns-the-whole-record";

    /// <summary>
    /// A Query on a hash-only GSI's partition key returns the one item there, with every attribute
    /// the index's ALL projection carries -- Description included -- and CreationTime still typed N.
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/APIReference/API_Query.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-gsi-query-by-partition-key-returns-the-whole-record")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var name = await CreateTable(ctx, Check, "sim2real-ddbgsi-fetch-");
        await Seed(ctx, name);

        var target = Records.First(r => r.TaskId == "TASK012");
        var resp = await PollIndexQuery(ctx, name, "ContentIdOnly", target.ContentId);
        Ensure(resp.Count == 1, $"the GSI partition-key query for {Py.Repr(target.ContentId)} returned {Py.Repr(resp.Count)} items, expected 1");
        Ensure(
            resp.ScannedCount == 1,
            $"the GSI query examined {Py.Repr(resp.ScannedCount)} items to return 1; a key condition must " +
            "touch only its own partition, not the index");
        var got = resp.Items[0];
        Ensure(
            Py.Equal(got, ItemOf(target)),
            $"the GSI-fetched record is {Py.Repr(got)}, expected the seeded {Py.Repr(ItemOf(target))} -- all seven " +
            "attributes, `Description` included");
        string[] all = ["AssignedTo", "ContentId", "CreationTime", "Description", "Priority", "TaskId", "TaskStatus"];
        Ensure(
            got.Keys.Order(StringComparer.Ordinal).SequenceEqual(all),
            $"the GSI-fetched record carries attributes {Py.Repr(got.Keys.Order(StringComparer.Ordinal))}; an ALL-projection index " +
            "query returns the whole item and must not project");
        var types = Py.Boto(got["CreationTime"]).Keys.ToList();
        Ensure(
            types.SequenceEqual(["N"]),
            $"CreationTime came back typed {Py.Repr(types)}, expected ['N'] -- a numeric " +
            "attribute must not degrade to a string");
        Ensure(
            long.Parse(got["CreationTime"].N, CultureInfo.InvariantCulture) == target.CreationTime,
            $"CreationTime reads {Py.Repr(got["CreationTime"].N)}, expected {target.CreationTime}");
    }

    /// <summary>
    /// Query <paramref name="index"/> for <paramref name="contentId"/>, retried until it appears. A GSI is
    /// written asynchronously, and ConsistentRead is illegal against one.
    /// </summary>
    private static Task<QueryResponse> PollIndexQuery(FidelityContext ctx, string table, string index, string contentId, double timeoutS = 120.0)
    {
        var ddb = ctx.Dynamo;
        return Poll(
            () => ddb.QueryAsync(new QueryRequest
            {
                TableName = table,
                IndexName = index,
                KeyConditionExpression = "ContentId = :cid",
                ExpressionAttributeValues = Item((":cid", S(contentId))),
            }),
            last => last.Count == 1,
            timeoutS,
            failure: last =>
                $"the {Py.Repr(index)} GSI query for {Py.Repr(contentId)} did not reach 1 item within {Py.Repr(timeoutS)}s, " +
                $"last response {Py.Repr(last.Items)}");
    }
}
