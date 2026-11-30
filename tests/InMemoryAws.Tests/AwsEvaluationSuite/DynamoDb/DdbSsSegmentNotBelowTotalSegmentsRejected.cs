// Translated from behavioral/dynamodb/check_ddb_ss_segment_not_below_total_segments_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.SsEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-ss-segment-not-below-total-segments-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbSsSegmentNotBelowTotalSegmentsRejected
{
    private const string Check = "ddb-ss-segment-not-below-total-segments-rejected";

    private const int Seg = 2;

    private const int Total = 2;

    private const string ExpectedMessage = "The Segment parameter is zero-based and must be less than parameter TotalSegments";

    /// <summary>
    /// Segment must be strictly below TotalSegments on a Scan; a request naming a table that does
    /// not exist at all is refused for the SAME reason, so the parameter is validated before the
    /// table name is resolved.
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/APIReference/API_Scan.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-ss-segment-not-below-total-segments-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await Seed(ctx, Check, "seg");
        // Positive control: a well-formed parallel scan on the same table succeeds.
        var control = await ddb.ScanAsync(new ScanRequest { TableName = name, Segment = 0, TotalSegments = 2, ConsistentRead = true });
        Ensure(control.Count >= 1, $"a valid parallel scan returned Count {control.Count}, expected at least 1");

        var error = await Error(() => ddb.ScanAsync(new ScanRequest { TableName = name, Segment = Seg, TotalSegments = Total }));
        Ensure(
            error == ("ValidationException", ExpectedMessage),
            $"the request raised {ErrorRepr(error)}, expected {ErrorRepr(("ValidationException", ExpectedMessage))}");
        // The effect is absent: the table still answers a legal request with every row.
        var after = await ddb.ScanAsync(new ScanRequest { TableName = name, Select = Select.COUNT, ConsistentRead = true });
        Ensure(after.Count == Rows.Count, $"after the rejected scan, COUNT read {after.Count}, expected {Rows.Count}");

        // Ordering: the identical out-of-range Segment/TotalSegments against a table that does not
        // exist at all is refused the SAME way, not with ResourceNotFoundException -- the parameter
        // shape is validated before DynamoDB resolves the table name.
        var missing = FidelityContext.UniqueName("sim2real-ddbss-missing-");
        var missingError = await Error(() => ddb.ScanAsync(new ScanRequest { TableName = missing, Segment = Seg, TotalSegments = Total }));
        Ensure(
            missingError == ("ValidationException", ExpectedMessage),
            "the same out-of-range request against a nonexistent table raised " +
            $"{ErrorRepr(missingError)}, expected the identical " +
            $"{ErrorRepr(("ValidationException", ExpectedMessage))}");
    }
}
