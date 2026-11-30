// Translated from behavioral/dynamodb/check_ddb_rbp_delete_omitting_expected_revision_id_is_unconditional.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.ResourcePolicyChecks;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-rbp-delete-omitting-expected-revision-id-is-unconditional</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbRbpDeleteOmittingExpectedRevisionIdIsUnconditional
{
    private const string Check = "ddb-rbp-delete-omitting-expected-revision-id-is-unconditional";

    /// <summary>
    /// A delete with no ExpectedRevisionId is unconditional: it removes whatever policy is
    /// current, never the one a caller last read before an intervening put superseded it.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-rbp-delete-omitting-expected-revision-id-is-unconditional")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var arn = (await MakeTable(ctx, Check, FidelityContext.UniqueName("sim2real-rbp-srd-"))).TableArn;
        var staleDoc = Doc(ctx, arn, ["dynamodb:GetItem"]);
        var staleRev = await PutPolicy(ddb, arn, staleDoc);
        var currentDoc = Doc(ctx, arn, ["dynamodb:GetItem", "dynamodb:Query"]);
        var currentRev = await PutPolicy(ddb, arn, currentDoc);
        Ensure(currentRev != staleRev, $"replacing the policy kept revision {Py.Repr(staleRev)}");

        var held = await GetPolicyOrCode(ddb, arn);
        Ensure(
            held.IsPolicy && held.RevisionId == currentRev && SameMeaning(held.Document, currentDoc),
            $"before the unconditional delete GetResourcePolicy answered {held.ReprWithMessage()}, expected " +
            $"revision {Py.Repr(currentRev)} holding the replacement document");

        var resp = await RetryInUse(() => ddb.DeleteResourcePolicyAsync(new DeleteResourcePolicyRequest { ResourceArn = arn }));
        Ensure(
            resp.RevisionId == currentRev,
            $"an unconditional delete reported revision {Py.Repr(resp.RevisionId)}, expected the " +
            $"current {Py.Repr(currentRev)}: it must act on whatever is current, never the caller's " +
            $"stale {Py.Repr(staleRev)}");
        var got = await AwaitNoPolicy(ddb, arn);
        var want = ("PolicyNotFoundException", $"Resource-based policy not found for the provided ResourceArn: {arn}");
        Ensure(got.Error == want, $"the unconditional delete did not apply: GetResourcePolicy answered {got.ReprWithMessage()}");
    }
}
