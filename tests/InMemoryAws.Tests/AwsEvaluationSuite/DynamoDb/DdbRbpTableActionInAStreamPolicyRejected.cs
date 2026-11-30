// Translated from behavioral/dynamodb/check_ddb_rbp_table_action_in_a_stream_policy_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.ResourcePolicyChecks;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-rbp-table-action-in-a-stream-policy-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbRbpTableActionInAStreamPolicyRejected
{
    private const string Check = "ddb-rbp-table-action-in-a-stream-policy-rejected";

    /// <summary>
    /// A stream ARN accepts a policy of stream actions and refuses one naming a table action.
    /// Both ARNs belong to one table; the control is GetRecords and DescribeStream on the same
    /// stream ARN, succeeding in the same file.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-rbp-table-action-in-a-stream-policy-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = await MakeTable(ctx, Check, FidelityContext.UniqueName("sim2real-rbp-stra-"), extra: r =>
            r.StreamSpecification = new StreamSpecification { StreamEnabled = true, StreamViewType = StreamViewType.NEW_IMAGE });
        var stream = table.LatestStreamArn;
        var (code, message) = await Refusal(() => ddb.PutResourcePolicyAsync(new PutResourcePolicyRequest
        {
            ResourceArn = stream,
            Policy = Dumps(Doc(ctx, stream, ["dynamodb:GetItem"])),
        }));
        Ensure(code == "ValidationException", Py.Repr((code, message)));
        var expected =
            "One or more parameter values were invalid: Invalid policy document: The following " +
            "action names are invalid: \"dynamodb:GetItem\"";
        Ensure(message == expected, $"unexpected message {Py.Repr(message)}");
        var absent = await GetPolicyOrCode(ddb, stream);
        Ensure(
            absent.Error == ("PolicyNotFoundException", $"Resource-based policy not found for the provided ResourceArn: {stream}"),
            $"the refused stream policy is attached anyway: {absent.ReprWithMessage()}");
        var ctl = Doc(ctx, stream, ["dynamodb:GetRecords", "dynamodb:DescribeStream"]);
        await PutPolicy(ddb, stream, ctl);
        var served = await GetPolicyOrCode(ddb, stream);
        Ensure(
            served.IsPolicy && SameMeaning(served.Document, ctl),
            $"control: a stream policy of stream actions must be accepted and served, GET answered {served.ReprWithMessage()}");
    }
}
