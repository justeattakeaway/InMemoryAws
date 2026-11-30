// Translated from behavioral/dynamodb/check_ddb_wf_describe_omits_undeclared_optional_blocks.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.WfEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-wf-describe-omits-undeclared-optional-blocks</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbWfDescribeOmitsUndeclaredOptionalBlocks
{
    private const string Check = "ddb-wf-describe-omits-undeclared-optional-blocks";

    /// <summary>
    /// UpdateTable enabling a stream materializes only the stream blocks in DescribeTable.
    /// Every other undeclared optional block stays ABSENT across the transition, not filled in
    /// alongside the one the caller actually asked for.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-wf-describe-omits-undeclared-optional-blocks")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await MakeTable(ctx, Check, "sim2real-ddbwf-omit-");

        // Optional blocks a stream-enabling UpdateTable never touches; they must stay ABSENT through it.
        static List<(string Name, object? Value)> OtherBlocks(TableDescription t) =>
        [
            ("SSEDescription", t.SSEDescription),
            ("TableClassSummary", t.TableClassSummary),
            ("OnDemandThroughput", t.OnDemandThroughput),
            ("Replicas", t.Replicas),
            ("RestoreSummary", t.RestoreSummary),
            ("GlobalTableVersion", t.GlobalTableVersion),
            ("ArchivalSummary", t.ArchivalSummary),
            ("LocalSecondaryIndexes", t.LocalSecondaryIndexes),
            ("GlobalSecondaryIndexes", t.GlobalSecondaryIndexes),
        ];

        var before = (await ddb.DescribeTableAsync(new DescribeTableRequest { TableName = name })).Table;
        List<string> inventedBefore =
        [
            .. OtherBlocks(before)
                .Append((Name: "StreamSpecification", Value: (object?)before.StreamSpecification))
                .Append((Name: "LatestStreamArn", Value: (object?)before.LatestStreamArn))
                .Where(b => b.Value is not null)
                .Select(b => b.Name)
                .Order(StringComparer.Ordinal),
        ];
        Ensure(inventedBefore.Count == 0, $"a freshly created table already carries undeclared block(s) {Py.Repr(inventedBefore)}");

        await ddb.UpdateTableAsync(new UpdateTableRequest
        {
            TableName = name,
            StreamSpecification = new StreamSpecification { StreamEnabled = true, StreamViewType = StreamViewType.NEW_AND_OLD_IMAGES },
        });
        var after = await WaitActive(ddb, name);

        var spec = after.StreamSpecification;
        Ensure(
            spec is { StreamEnabled: true } && spec.StreamViewType == StreamViewType.NEW_AND_OLD_IMAGES,
            $"StreamSpecification after enabling a stream is {(spec is null ? "None" : $"{{'StreamEnabled': {Py.Repr(spec.StreamEnabled)}, 'StreamViewType': {Py.Repr(spec.StreamViewType?.Value)}}}")}");
        var streamArn = after.LatestStreamArn ?? string.Empty;
        Ensure(
            streamArn.StartsWith($"{after.TableArn}/stream/", StringComparison.Ordinal),
            $"LatestStreamArn {Py.Repr(streamArn)} does not name a stream of table {Py.Repr(after.TableArn)}");

        var inventedAfter = OtherBlocks(after).Where(b => b.Value is not null).OrderBy(b => b.Name, StringComparer.Ordinal).ToList();
        Ensure(
            inventedAfter.Count == 0,
            $"enabling a stream also invented sibling block(s) {Py.Repr(inventedAfter.Select(b => b.Name).ToList())} with value(s) " +
            $"{Py.Repr(inventedAfter.Select(b => b.Value?.ToString()).ToList())}; a property nobody declared must stay absent, " +
            "not present-and-empty, across an unrelated UpdateTable");
    }

    /// <summary><c>_wait_active</c>: polls DescribeTable until the table has settled back to ACTIVE after an UpdateTable call.</summary>
    private static async Task<TableDescription> WaitActive(Amazon.DynamoDBv2.IAmazonDynamoDB ddb, string name, int deadlineSeconds = 240)
    {
        var clock = FidelityTime.StartNew();
        while (clock.Elapsed.TotalSeconds < deadlineSeconds)
        {
            var t = (await ddb.DescribeTableAsync(new DescribeTableRequest { TableName = name })).Table;
            if (t.TableStatus == TableStatus.ACTIVE)
            {
                return t;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(3));
        }

        throw Fail($"{name} never settled to ACTIVE within {deadlineSeconds}s");
    }
}
