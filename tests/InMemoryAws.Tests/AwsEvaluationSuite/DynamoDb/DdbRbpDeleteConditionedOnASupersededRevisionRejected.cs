// Translated from behavioral/dynamodb/check_ddb_rbp_delete_conditioned_on_a_superseded_revision_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.ResourcePolicyChecks;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-rbp-delete-conditioned-on-a-superseded-revision-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbRbpDeleteConditionedOnASupersededRevisionRejected
{
    private const string Check = "ddb-rbp-delete-conditioned-on-a-superseded-revision-rejected";

    /// <summary>
    /// A delete conditioned on a revision the table really held before a replacement is refused, and the newer policy stays.
    /// Only the current revision unlocks a conditional delete; the delete on it then reports that revision.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-rbp-delete-conditioned-on-a-superseded-revision-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = FidelityContext.UniqueName("sim2real-rbp-sup-");
        var arn = (await MakeTable(ctx, Check, name)).TableArn;
        var first = await PutPolicy(ddb, arn, Doc(ctx, arn, ["dynamodb:GetItem"]));
        var newer = Doc(ctx, arn, ["dynamodb:GetItem", "dynamodb:Query"]);
        var current = await PutPolicy(ddb, arn, newer);
        Ensure(current != first, $"replacing the policy kept revision {Py.Repr(first)}");

        var got = await Refusal(() => ddb.DeleteResourcePolicyAsync(new DeleteResourcePolicyRequest { ResourceArn = arn, ExpectedRevisionId = first }));
        var want = (
            "PolicyNotFoundException",
            "Resource-based policy not found for the provided ResourceArn: Requested update for " +
            $"policy with revision id {first}, but the policy associated to target table {name} " +
            $"has revision id {current}.");
        Ensure(got == want, $"a delete conditioned on the superseded revision answered {ErrorRepr(got)}, expected {ErrorRepr(want)}");
        var held = await GetPolicyOrCode(ddb, arn);
        Ensure(
            held.IsPolicy && held.RevisionId == current,
            $"after the refused delete GetResourcePolicy answered {held.Repr()}, expected revision {Py.Repr(current)}");
        Ensure(
            SameMeaning(held.Document, newer),
            $"after the refused delete the stored policy is {Py.Repr(held.Policy)}, expected the replacement");

        var resp = await RetryInUse(() => ddb.DeleteResourcePolicyAsync(new DeleteResourcePolicyRequest { ResourceArn = arn, ExpectedRevisionId = current }));
        Ensure(
            resp.RevisionId == current,
            $"the delete on the current revision reported {Py.Repr(resp.RevisionId)}, expected {Py.Repr(current)}");
        var last = await AwaitNoPolicy(ddb, arn);
        Ensure(
            last.Code == "PolicyNotFoundException",
            $"GetResourcePolicy after the conditional delete answered {last.Repr()}, expected PolicyNotFoundException");
    }
}
