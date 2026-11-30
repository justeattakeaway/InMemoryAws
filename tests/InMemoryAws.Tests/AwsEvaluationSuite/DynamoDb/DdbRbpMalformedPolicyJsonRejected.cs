// Translated from behavioral/dynamodb/check_ddb_rbp_malformed_policy_json_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.ResourcePolicyChecks;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-rbp-malformed-policy-json-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbRbpMalformedPolicyJsonRejected
{
    private const string Check = "ddb-rbp-malformed-policy-json-rejected";

    /// <summary>
    /// A policy that is not valid JSON is refused, and a policy already attached is left intact.
    /// The stronger half is the state: the table already holds a policy, and a malformed
    /// replacement must neither clear it nor change its revision.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-rbp-malformed-policy-json-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var arn = (await MakeTable(ctx, Check, FidelityContext.UniqueName("sim2real-rbp-json-"))).TableArn;
        var good = Doc(ctx, arn, ["dynamodb:GetItem"]);
        var rev = await PutPolicy(ddb, arn, good);
        var broken = Dumps(good)[..^7];
        var got = await Refusal(() => ddb.PutResourcePolicyAsync(new PutResourcePolicyRequest { ResourceArn = arn, Policy = broken }));
        var want = (
            "ValidationException",
            "One or more parameter values were invalid: Invalid policy document: This policy " +
            "contains invalid Json");
        Ensure(got == want, $"a truncated policy document answered {ErrorRepr(got)}, expected {ErrorRepr(want)}");
        var held = await GetPolicyOrCode(ddb, arn);
        Ensure(
            held.RevisionId == rev && SameMeaning(held.Document, good),
            $"the refused malformed put disturbed the attached policy: {held.Repr()}");
    }
}
