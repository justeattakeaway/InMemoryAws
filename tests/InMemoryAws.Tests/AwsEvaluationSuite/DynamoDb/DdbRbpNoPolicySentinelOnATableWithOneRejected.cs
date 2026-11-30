// Translated from behavioral/dynamodb/check_ddb_rbp_no_policy_sentinel_on_a_table_with_one_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.ResourcePolicyChecks;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-rbp-no-policy-sentinel-on-a-table-with-one-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbRbpNoPolicySentinelOnATableWithOneRejected
{
    private const string Check = "ddb-rbp-no-policy-sentinel-on-a-table-with-one-rejected";

    /// <summary>
    /// ExpectedRevisionId=NO_POLICY is accepted only while no policy is attached.
    /// The put succeeds on a bare table, is refused with its exact message once that table holds a
    /// policy, and succeeds again once that policy is deleted; the stored document is never touched.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-rbp-no-policy-sentinel-on-a-table-with-one-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = FidelityContext.UniqueName("sim2real-rbp-nop-");
        var arn = (await MakeTable(ctx, Check, name)).TableArn;
        var first = Doc(ctx, arn, ["dynamodb:GetItem"]);
        var rev = await PutPolicy(ddb, arn, first, r => r.ExpectedRevisionId = "NO_POLICY"); // control: bare table

        var got = await Refusal(() => ddb.PutResourcePolicyAsync(new PutResourcePolicyRequest
        {
            ResourceArn = arn,
            Policy = Dumps(Doc(ctx, arn, ["dynamodb:Query"])),
            ExpectedRevisionId = "NO_POLICY",
        }));
        var wantMessage =
            "Resource-based policy not found for the provided ResourceArn: Requested update for " +
            $"policy with revision id NO_POLICY, but the policy associated to target table {name} " +
            $"has revision id {rev}.";
        Ensure(
            got == ("PolicyNotFoundException", wantMessage),
            $"a NO_POLICY put on a table that holds a policy answered {ErrorRepr(got)}, expected " +
            $"{ErrorRepr(("PolicyNotFoundException", wantMessage))}");
        var held = await GetPolicyOrCode(ddb, arn);
        Ensure(
            held.RevisionId == rev && SameMeaning(held.Document, first),
            $"the refused NO_POLICY put changed the stored policy: {held.Repr()}");

        await ddb.DeleteResourcePolicyAsync(new DeleteResourcePolicyRequest { ResourceArn = arn, ExpectedRevisionId = rev });
        var gone = await AwaitNoPolicy(ddb, arn);
        Ensure(
            gone.Code == "PolicyNotFoundException",
            $"after deleting the held policy, GetResourcePolicy answered {gone.Repr()}, expected " +
            "PolicyNotFoundException");
        var restored = Doc(ctx, arn, ["dynamodb:Scan"]);
        var rev2 = await PutPolicy(ddb, arn, restored, r => r.ExpectedRevisionId = "NO_POLICY");
        var held2 = await GetPolicyOrCode(ddb, arn);
        Ensure(
            held2.RevisionId == rev2 && SameMeaning(held2.Document, restored),
            $"once the table held no policy again, the identical NO_POLICY put did not land: {held2.Repr()}");
    }
}
