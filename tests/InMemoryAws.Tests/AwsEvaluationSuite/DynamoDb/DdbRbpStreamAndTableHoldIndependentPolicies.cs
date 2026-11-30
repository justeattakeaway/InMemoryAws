// Translated from behavioral/dynamodb/check_ddb_rbp_stream_and_table_hold_independent_policies.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.ResourcePolicyChecks;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-rbp-stream-and-table-hold-independent-policies</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbRbpStreamAndTableHoldIndependentPolicies
{
    private const string Check = "ddb-rbp-stream-and-table-hold-independent-policies";

    /// <summary>
    /// A table and its stream each hold their own resource policy, keyed on their own ARN.
    /// Attaching one never attaches, moves or disturbs the other, whichever ARN is policied first.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-rbp-stream-and-table-hold-independent-policies")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = await MakeTable(ctx, Check, FidelityContext.UniqueName("sim2real-rbp-strm-"), extra: r =>
            r.StreamSpecification = new StreamSpecification { StreamEnabled = true, StreamViewType = StreamViewType.NEW_IMAGE });
        var (arn, stream) = (table.TableArn, table.LatestStreamArn);
        Ensure(
            stream.StartsWith(arn + "/stream/", StringComparison.Ordinal),
            $"the stream ARN {Py.Repr(stream)} is not nested under the table ARN {Py.Repr(arn)}");
        var streamDoc = Doc(ctx, stream, ["dynamodb:GetRecords", "dynamodb:DescribeStream"]);
        var tableDoc = Doc(ctx, arn, ["dynamodb:GetItem"]);

        var srev = await PutPolicy(ddb, stream, streamDoc);
        Ensure(
            (await GetPolicyOrCode(ddb, arn)).Error == ("PolicyNotFoundException", $"Resource-based policy not found for the provided ResourceArn: {arn}"),
            "attaching a policy to the stream attached one to the table");
        var trev = await PutPolicy(ddb, arn, tableDoc);
        var (gotS, gotT) = (await GetPolicyOrCode(ddb, stream), await GetPolicyOrCode(ddb, arn));
        Ensure(
            gotS.RevisionId == srev && SameMeaning(gotS.Document, streamDoc),
            $"attaching the table policy disturbed the stream's: {gotS.ReprWithMessage()}");
        Ensure(
            gotT.RevisionId == trev && SameMeaning(gotT.Document, tableDoc),
            $"the table serves {gotT.ReprWithMessage()}, expected its own document");
    }
}
