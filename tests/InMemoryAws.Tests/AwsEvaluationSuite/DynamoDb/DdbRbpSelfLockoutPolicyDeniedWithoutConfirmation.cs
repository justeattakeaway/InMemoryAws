// Translated from behavioral/dynamodb/check_ddb_rbp_self_lockout_policy_denied_without_confirmation.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.ResourcePolicyChecks;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-rbp-self-lockout-policy-denied-without-confirmation</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbRbpSelfLockoutPolicyDeniedWithoutConfirmation
{
    private const string Check = "ddb-rbp-self-lockout-policy-denied-without-confirmation";

    /// <summary>
    /// A policy that would deny the caller future PutResourcePolicy is refused unless confirmed.
    /// Setting ConfirmRemoveSelfResourceAccess on the identical document is accepted and attaches
    /// the lockout policy; the refused put keeps the prior policy.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-rbp-self-lockout-policy-denied-without-confirmation")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var arn = (await MakeTable(ctx, Check, FidelityContext.UniqueName("sim2real-rbp-lock-"))).TableArn;
        var allow = Doc(ctx, arn, ["dynamodb:GetItem"]);
        var rev = await PutPolicy(ddb, arn, allow);
        var lockout = Doc(ctx, arn, ["dynamodb:GetItem"]);
        lockout["Statement"]!.AsArray().Add(Doc(ctx, arn, ["dynamodb:PutResourcePolicy"], effect: "Deny")["Statement"]![0]!.DeepClone());

        var (code, msg) = await Refusal(() => ddb.PutResourcePolicyAsync(new PutResourcePolicyRequest { ResourceArn = arn, Policy = Dumps(lockout) }));
        Ensure(
            code == "AccessDeniedException",
            $"a policy denying the caller PutResourcePolicy answered {Py.Repr(code)}; real AWS refuses it " +
            "with AccessDeniedException unless ConfirmRemoveSelfResourceAccess is set");
        var expected = "The new resource policy will not allow you to update the resource policy in the future.";
        Ensure(msg == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(msg)}");
        var held = await GetPolicyOrCode(ddb, arn);
        Ensure(
            held.RevisionId == rev && SameMeaning(held.Document, allow),
            $"the refused lockout put replaced the attached policy: {held.Repr()}");

        var confirmedRev = await PutPolicy(ddb, arn, lockout, r => r.ConfirmRemoveSelfResourceAccess = true);
        Ensure(
            confirmedRev != rev,
            $"the confirmed identical lockout put kept the prior revision {Py.Repr(rev)}; real AWS mints a " +
            "new revision once ConfirmRemoveSelfResourceAccess is set");
        var held2 = await GetPolicyOrCode(ddb, arn);
        Ensure(
            held2.IsPolicy && held2.RevisionId == confirmedRev && SameMeaning(held2.Document, lockout),
            $"the confirmed lockout put did not attach: {held2.Repr()}");
    }
}
