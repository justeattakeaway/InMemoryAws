// Translated from behavioral/iam/check_attach_list_user_policies.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.attach-list-user-policies</summary>
[Category("AwsEvaluationSuite")]
public sealed class AttachListUserPolicies
{
    private static readonly string MinimalPolicyDocument = Dumps(new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject
        {
            ["Effect"] = "Allow",
            ["Action"] = "iam:GetUser",
            ["Resource"] = "arn:aws:iam::*:user/sim2real-behav-*",
        }),
    });

    private const string Check = "attach-list-user-policies";

    /// <summary>
    /// AttachUserPolicy -&gt; ListAttachedUserPolicies shows the attachment; DetachUserPolicy makes it
    /// disappear from that same independent read, and a second detach is rejected because the attachment no
    /// longer exists.
    /// </summary>
    [Test]
    [DisplayName("iam.attach-list-user-policies")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var user = FidelityContext.UniqueName("sim2real-behav-user-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = user, Path = "/", Tags = [new Tag { Key = "sim2real", Value = Check }] });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = user }));
        var arn = (await iam.CreatePolicyAsync(new CreatePolicyRequest
        {
            PolicyName = FidelityContext.UniqueName("sim2real-behav-pol-"),
            PolicyDocument = MinimalPolicyDocument,
            Path = "/",
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        })).Policy.Arn;
        ctx.OnCleanup(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = arn }));

        await iam.AttachUserPolicyAsync(new AttachUserPolicyRequest { UserName = user, PolicyArn = arn });
        var resp = await iam.ListAttachedUserPoliciesAsync(new ListAttachedUserPoliciesRequest { UserName = user });
        var attachedArns = (resp.AttachedPolicies ?? []).Select(p => p.PolicyArn).ToList();
        Ensure(attachedArns.Contains(arn), $"expected {arn} in ListAttachedUserPolicies, got {Py.Repr(attachedArns)}");

        await iam.DetachUserPolicyAsync(new DetachUserPolicyRequest { UserName = user, PolicyArn = arn });
        var resp2 = await iam.ListAttachedUserPoliciesAsync(new ListAttachedUserPoliciesRequest { UserName = user });
        var attachedAfterDetach = (resp2.AttachedPolicies ?? []).Select(p => p.PolicyArn).ToList();
        Ensure(
            !attachedAfterDetach.Contains(arn),
            $"expected {arn} gone from ListAttachedUserPolicies after DetachUserPolicy, still present: {Py.Repr(attachedAfterDetach)}");

        var (code, message) = await Error(() => iam.DetachUserPolicyAsync(new DetachUserPolicyRequest { UserName = user, PolicyArn = arn }));
        Ensure(code == "NoSuchEntity", $"expected NoSuchEntity detaching an already-detached policy, got {code}");
        Ensure(message == $"Policy {arn} was not found.", $"DetachUserPolicy on an already-detached policy message: {Py.Repr(message)}");
    }

    /// <summary>
    /// Call fn(); return (Error.Code, Error.Message) of the ClientError it must raise.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected a ClientError, but the call succeeded with {Py.Repr(result)}");
}
