// Translated from behavioral/iam/check_op_contract_attach_group_policy.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.op-contract-attach-group-policy</summary>
[Category("AwsEvaluationSuite")]
public sealed class OpContractAttachGroupPolicy
{
    private const string S3ReadonlyArn = "arn:aws:iam::aws:policy/AmazonS3ReadOnlyAccess";

    /// <summary>
    /// AttachGroupPolicy: success-path attachment shows up in ListAttachedGroupPolicies; error boundary is
    /// NoSuchEntityException for a GroupName that doesn't exist.
    /// </summary>
    [Test]
    [DisplayName("iam.op-contract-attach-group-policy")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;

        var groupName = FidelityContext.UniqueName("sim2real-group-");
        await iam.CreateGroupAsync(new CreateGroupRequest { GroupName = groupName });
        ctx.OnCleanup(() => iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = groupName }));

        await iam.AttachGroupPolicyAsync(new AttachGroupPolicyRequest { GroupName = groupName, PolicyArn = S3ReadonlyArn });
        ctx.OnCleanup(() => iam.DetachGroupPolicyAsync(new DetachGroupPolicyRequest { GroupName = groupName, PolicyArn = S3ReadonlyArn }));

        var attached = await PollUntil(
            async () => ((await iam.ListAttachedGroupPoliciesAsync(new ListAttachedGroupPoliciesRequest { GroupName = groupName })).AttachedPolicies ?? []),
            ps => ps!.Any(p => p.PolicyArn == S3ReadonlyArn));
        Ensure(attached!.Any(p => p.PolicyArn == S3ReadonlyArn), $"expected {S3ReadonlyArn} in ListAttachedGroupPolicies, got {Py.Repr(attached)}");

        var missingGroup = FidelityContext.UniqueName("sim2real-nonexistent-group-");
        var (code, message) = await Error(() => iam.AttachGroupPolicyAsync(new AttachGroupPolicyRequest
        {
            GroupName = missingGroup,
            PolicyArn = S3ReadonlyArn,
        }));
        Ensure(code == "NoSuchEntity", $"expected NoSuchEntity, got {code}");
        var expected = $"The group with name {missingGroup} cannot be found.";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");
    }

    private static async Task<T> PollUntil<T>(Func<Task<T>> probe, Func<T, bool> predicate, double timeoutS = 15.0, double intervalS = 1.0)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        T last = default!;

        while (FidelityTime.Monotonic() < deadline)
        {
            last = await probe();

            if (predicate(last))
            {
                return last;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
        }

        throw Fail($"condition not met within {timeoutS}s; last={Py.Str(last)}");
    }

    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected a ClientError, but the call succeeded and returned {Py.Repr(result)}");
}
