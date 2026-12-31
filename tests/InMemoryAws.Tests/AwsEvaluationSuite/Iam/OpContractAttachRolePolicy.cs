// Translated from behavioral/iam/check_op_contract_attach_role_policy.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.op-contract-attach-role-policy</summary>
[Category("AwsEvaluationSuite")]
public sealed class OpContractAttachRolePolicy
{
    private const string Check = "op-contract-attach-role-policy";

    private const string S3ReadonlyArn = "arn:aws:iam::aws:policy/AmazonS3ReadOnlyAccess";
    // Service-linked-role-only managed policy: cannot be attached directly to a normal role.
    private const string ServiceLinkedOnlyArn = "arn:aws:iam::aws:policy/aws-service-role/AWSSupportServiceRolePolicy";

    private static readonly string TrustPolicy = Dumps(new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject
        {
            ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["Service"] = "ec2.amazonaws.com" },
            ["Action"] = "sts:AssumeRole",
        }),
    });

    /// <summary>
    /// AttachRolePolicy: success-path attachment shows up in ListAttachedRolePolicies; error boundary is
    /// PolicyNotAttachableException for a service-linked-role-only managed policy.
    /// </summary>
    [Test]
    [DisplayName("iam.op-contract-attach-role-policy")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;

        var roleName = FidelityContext.UniqueName("sim2real-role-");
        await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = TrustPolicy,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }));

        await iam.AttachRolePolicyAsync(new AttachRolePolicyRequest { RoleName = roleName, PolicyArn = S3ReadonlyArn });
        ctx.OnCleanup(() => iam.DetachRolePolicyAsync(new DetachRolePolicyRequest { RoleName = roleName, PolicyArn = S3ReadonlyArn }));

        var attached = await PollUntil(
            async () => ((await iam.ListAttachedRolePoliciesAsync(new ListAttachedRolePoliciesRequest { RoleName = roleName })).AttachedPolicies ?? []),
            ps => ps!.Any(p => p.PolicyArn == S3ReadonlyArn));
        Ensure(
            attached!.Any(p => p.PolicyArn == S3ReadonlyArn),
            $"expected {S3ReadonlyArn} in ListAttachedRolePolicies, got {Py.Repr(attached!.Select(p => p.PolicyArn).ToList())}");

        var (code, message) = await Error(() => iam.AttachRolePolicyAsync(new AttachRolePolicyRequest
        {
            RoleName = roleName,
            PolicyArn = ServiceLinkedOnlyArn,
        }));
        Ensure(code == "PolicyNotAttachable", $"expected PolicyNotAttachable, got {code}");
        var expected = "Cannot attach AWS reserved policy to an IAM role.";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");

        var finalArns = ((await iam.ListAttachedRolePoliciesAsync(new ListAttachedRolePoliciesRequest { RoleName = roleName })).AttachedPolicies ?? []).Select(p => p.PolicyArn).ToHashSet();
        Ensure(!finalArns.Contains(ServiceLinkedOnlyArn), $"rejected attach must not appear in ListAttachedRolePolicies, got {Py.Repr(finalArns)}");
        Ensure(finalArns.Contains(S3ReadonlyArn), $"prior successful attachment must still be present, got {Py.Repr(finalArns)}");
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
