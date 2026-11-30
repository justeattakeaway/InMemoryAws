// Translated from behavioral/dynamodb/check_ddb_rbp_non_sentinel_revision_on_a_policyless_table_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.ResourcePolicyChecks;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-rbp-non-sentinel-revision-on-a-policyless-table-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbRbpNonSentinelRevisionOnAPolicylessTableRejected
{
    private const string Check = "ddb-rbp-non-sentinel-revision-on-a-policyless-table-rejected";

    /// <summary>
    /// A put conditioned on any non-sentinel revision is refused while the table holds no policy.
    /// Only ExpectedRevisionId=NO_POLICY is special-cased for a policy-less table; any other value
    /// gets the same not-found refusal GetResourcePolicy would, and attaches nothing.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-rbp-non-sentinel-revision-on-a-policyless-table-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var arn = (await MakeTable(ctx, Check, FidelityContext.UniqueName("sim2real-rbp-srp-"))).TableArn;
        var changed = Doc(ctx, arn, ["dynamodb:GetItem", "dynamodb:Query"]);

        var tableName = arn[(arn.LastIndexOf('/') + 1)..];
        var got = await Refusal(() => ddb.PutResourcePolicyAsync(new PutResourcePolicyRequest
        {
            ResourceArn = arn,
            Policy = Dumps(changed),
            ExpectedRevisionId = "1",
        }));
        var want = (
            "PolicyNotFoundException",
            "Resource-based policy not found for the provided ResourceArn: Requested update for " +
            $"policy with revision id 1, but table {tableName} has no associated policy.");
        Ensure(
            got == want,
            $"a put conditioned on revision '1' against a policy-less table answered {ErrorRepr(got)}, expected {ErrorRepr(want)}");
        Ensure(
            (await GetPolicyOrCode(ddb, arn)).Code == "PolicyNotFoundException",
            "the refused put attached a policy to a table that held none");

        var original = Doc(ctx, arn, ["dynamodb:GetItem"]);
        var rev = await PutPolicy(ddb, arn, original, r => r.ExpectedRevisionId = "NO_POLICY");
        var held = await GetPolicyOrCode(ddb, arn);
        Ensure(
            held.RevisionId == rev && SameMeaning(held.Document, original),
            "the control put (ExpectedRevisionId=NO_POLICY on a policy-less table) did not land as " +
            $"issued: {held.Repr()}");
    }
}
