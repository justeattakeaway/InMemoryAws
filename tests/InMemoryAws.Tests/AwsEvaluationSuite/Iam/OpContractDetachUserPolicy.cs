// Translated from behavioral/iam/check_op_contract_detach_user_policy.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.op-contract-detachUserPolicy</summary>
[Category("AwsEvaluationSuite")]
public sealed class OpContractDetachUserPolicy
{
    private const string Check = "op-contract-detachUserPolicy";

    private const string DenyAllPolicyArn = "arn:aws:iam::aws:policy/AWSDenyAll";

    /// <summary>
    /// DetachUserPolicy removes the attachment; NoSuchEntity when the policy isn't attached.
    /// </summary>
    [Test]
    [DisplayName("iam.op-contract-detachUserPolicy")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;

        var userName = FidelityContext.UniqueName("sim2real-behav-user-detach-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = userName, Tags = [new Tag { Key = "sim2real", Value = Check }] });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName }));

        await iam.AttachUserPolicyAsync(new AttachUserPolicyRequest { UserName = userName, PolicyArn = DenyAllPolicyArn });
        var attached = ((await iam.ListAttachedUserPoliciesAsync(new ListAttachedUserPoliciesRequest { UserName = userName })).AttachedPolicies ?? []).Select(p => p.PolicyArn).ToList();
        Ensure(attached.Contains(DenyAllPolicyArn), $"expected {DenyAllPolicyArn} attached, got {Py.Repr(attached)}");

        // success path
        var resp = await iam.DetachUserPolicyAsync(new DetachUserPolicyRequest { UserName = userName, PolicyArn = DenyAllPolicyArn });
        Ensure((int)resp.HttpStatusCode == 200, $"unexpected detach response: {Py.Repr(resp)}");
        var attachedAfter = ((await iam.ListAttachedUserPoliciesAsync(new ListAttachedUserPoliciesRequest { UserName = userName })).AttachedPolicies ?? []).Select(p => p.PolicyArn).ToList();
        Ensure(!attachedAfter.Contains(DenyAllPolicyArn), $"policy still attached after detach: {Py.Repr(attachedAfter)}");

        // error boundary: detaching a policy that is not currently attached -> NoSuchEntityException
        var (code, message) = await Error(() => iam.DetachUserPolicyAsync(new DetachUserPolicyRequest
        {
            UserName = userName,
            PolicyArn = DenyAllPolicyArn,
        }));
        Ensure(code == "NoSuchEntity", $"expected NoSuchEntity, got {code}");
        var expectedMessage = $"Policy {DenyAllPolicyArn} was not found.";
        Ensure(message == expectedMessage, $"expected message {Py.Repr(expectedMessage)}, got {Py.Repr(message)}");
    }

    /// <summary>
    /// Call fn(); return its botocore (Code, Message). An unexpected SUCCESS raises.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected NoSuchEntity but the call succeeded: {Py.Repr(result)}");
}
