// Translated from behavioral/iam/check_op_contract_attach_user_policy.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.op-contract-attach-user-policy</summary>
[Category("AwsEvaluationSuite")]
public sealed class OpContractAttachUserPolicy
{
    private const string Check = "op-contract-attach-user-policy";

    private const string Ec2ReadonlyArn = "arn:aws:iam::aws:policy/AmazonEC2ReadOnlyAccess";

    /// <summary>
    /// AttachUserPolicy: success-path attachment shows up in ListAttachedUserPolicies; error boundary is
    /// NoSuchEntityException for a PolicyArn that doesn't exist.
    /// </summary>
    [Test]
    [DisplayName("iam.op-contract-attach-user-policy")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;

        var userName = FidelityContext.UniqueName("sim2real-user-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = userName, Tags = [new Tag { Key = "sim2real", Value = Check }] });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName }));

        await iam.AttachUserPolicyAsync(new AttachUserPolicyRequest { UserName = userName, PolicyArn = Ec2ReadonlyArn });
        ctx.OnCleanup(() => iam.DetachUserPolicyAsync(new DetachUserPolicyRequest { UserName = userName, PolicyArn = Ec2ReadonlyArn }));

        var attached = await PollUntil(
            async () => ((await iam.ListAttachedUserPoliciesAsync(new ListAttachedUserPoliciesRequest { UserName = userName })).AttachedPolicies ?? []),
            ps => ps!.Any(p => p.PolicyArn == Ec2ReadonlyArn));
        Ensure(attached!.Any(p => p.PolicyArn == Ec2ReadonlyArn), $"expected {Ec2ReadonlyArn} in {Py.Repr(attached)}");

        var bogusPolicyArn = "arn:aws:iam::aws:policy/sim2real-does-not-exist-policy";
        var (code, message) = await Error(() => iam.AttachUserPolicyAsync(new AttachUserPolicyRequest
        {
            UserName = userName,
            PolicyArn = bogusPolicyArn,
        }));
        Ensure(code == "NoSuchEntity", $"expected NoSuchEntity, got {code}");
        var expected = $"Policy {bogusPolicyArn} does not exist or is not attachable.";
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

    /// <summary>
    /// Call fn(); return its botocore (code, message). An unexpected SUCCESS raises.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected a rejection, but the call SUCCEEDED and returned {Py.Repr(result)}");
}
