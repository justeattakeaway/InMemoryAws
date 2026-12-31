// Translated from behavioral/iam/check_delete_role_refused_until_every_attached_policy_is_detached.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.delete-role-refused-until-every-attached-policy-is-detached</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteRoleRefusedUntilEveryAttachedPolicyIsDetached
{
    private const string Check = "delete-role-refused-until-every-attached-policy-is-detached";

    private const string ErrDeleteConflict = "DeleteConflict";
    private const string ErrNoSuchEntity = "NoSuchEntity";
    private const string Conflict = "Cannot delete entity, must detach all policies first.";

    private static readonly string TrustPolicy = Dumps(new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject
        {
            ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["Service"] = new JsonArray("ecs-tasks.amazonaws.com", "states.amazonaws.com") },
            ["Action"] = "sts:AssumeRole",
        }),
    });

    /// <summary>
    /// A role with three attached managed policies refuses DeleteRole with DeleteConflict while any one
    /// stays attached: each refusal leaves exactly the remaining attachments, and only after the last
    /// detach does the identical DeleteRole succeed and the role read as gone.
    /// </summary>
    [Test]
    [DisplayName("iam.delete-role-refused-until-every-attached-policy-is-detached")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var role = FidelityContext.UniqueName("sim2real-behav-role3-");
        var path = $"/deep/{FidelityContext.UniqueName("a-")}/{FidelityContext.UniqueName("b-")}/";
        await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = role,
            AssumeRolePolicyDocument = TrustPolicy,
            Path = path,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(() => Ignore(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = role }), "NoSuchEntity"));
        List<string> arns = [];

        foreach (var action in new[] { "sqs:GetQueueUrl", "sns:ListTopics", "logs:DescribeLogGroups" })
        {
            var arn = (await iam.CreatePolicyAsync(new CreatePolicyRequest
            {
                PolicyName = FidelityContext.UniqueName("sim2real-behav-pol-"),
                PolicyDocument = Policy(action),
                Path = path,
                Tags = [new Tag { Key = "sim2real", Value = Check }],
            })).Policy.Arn;
            ctx.OnCleanup(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = arn }));
            await iam.AttachRolePolicyAsync(new AttachRolePolicyRequest { RoleName = role, PolicyArn = arn });
            ctx.OnCleanup(() => Ignore(
                () => iam.DetachRolePolicyAsync(new DetachRolePolicyRequest { RoleName = role, PolicyArn = arn }),
                "NoSuchEntity"));
            arns.Add(arn);
        }

        // Detach in reverse attach order; every refusal before the last detach is the same conflict.
        AmazonServiceException refusal = default!;
        foreach (var stillAttached in new[] { arns, arns.Take(2).ToList(), arns.Take(1).ToList() })
        {
            if (stillAttached != arns)
            {
                await iam.DetachRolePolicyAsync(new DetachRolePolicyRequest { RoleName = role, PolicyArn = arns[stillAttached.Count] });
            }

            refusal = await Error(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = role }));
            AssertError(refusal, ErrDeleteConflict, 409);
            Ensure(refusal.Message == Conflict, $"with {stillAttached.Count} attached: expected {Py.Repr(Conflict)}, got {Py.Repr(refusal)}");
            Ensure(
                (await iam.GetRoleAsync(new GetRoleRequest { RoleName = role })).Role.RoleName == role,
                "the role did not survive a rejected delete");
            var attached = (((await iam.ListAttachedRolePoliciesAsync(new ListAttachedRolePoliciesRequest { RoleName = role })).AttachedPolicies ?? []).Select(p => p.PolicyArn)).Order(StringComparer.Ordinal).ToList();
            Ensure(
                attached.SequenceEqual(stillAttached.Order(StringComparer.Ordinal).ToList()),
                $"after a rejected delete {attached.Count} policies are attached, expected {stillAttached.Count}");
        }

        await iam.DetachRolePolicyAsync(new DetachRolePolicyRequest { RoleName = role, PolicyArn = arns[0] });
        await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = role });
        var gone = $"The role with name {role} cannot be found.";
        refusal = await Error(() => iam.GetRoleAsync(new GetRoleRequest { RoleName = role }));
        AssertError(refusal, ErrNoSuchEntity, 404);
        Ensure(refusal.Message == gone, $"GetRole: expected {Py.Repr(gone)}, got {Py.Repr(refusal)}");
        refusal = await Error(() => iam.AttachRolePolicyAsync(new AttachRolePolicyRequest { RoleName = role, PolicyArn = arns[0] }));
        AssertError(refusal, ErrNoSuchEntity, 404);
        Ensure(refusal.Message == gone, $"AttachRolePolicy: expected {Py.Repr(gone)}, got {Py.Repr(refusal)}");
        // The policies outlive the role, each with no attachment left.
        var counts = new List<int>();
        foreach (var a in arns)
        {
            counts.Add((await iam.GetPolicyAsync(new GetPolicyRequest { PolicyArn = a })).Policy.AttachmentCount!.Value);
        }

        Ensure(counts.SequenceEqual([0, 0, 0]), $"policy AttachmentCounts after the role is gone {Py.Repr(counts)}, expected [0, 0, 0]");
    }

    private static string Policy(string action)
    {
        return Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = action, ["Resource"] = "*" }),
        });
    }

    /// <summary>
    /// Call fn() and return its ClientError response; a call that succeeds raises AssertionError.
    /// </summary>
    private static async Task<AmazonServiceException> Error<T>(Func<Task<T>> fn)
    {
        T result = default!;
        try
        {
            result = await fn();
        }
        catch (AmazonServiceException exc)
        {
            return exc;
        }

        throw Fail($"expected the call to be rejected, but it succeeded: {Py.Repr(result)}");
    }

    /// <summary>
    /// Grade a refusal on code + HTTP status class (AWS answers `status`) + a non-empty message.
    /// </summary>
    private static void AssertError(AmazonServiceException resp, string code, int status)
    {
        var err = resp;
        var gotStatus = (int)resp.StatusCode;
        Ensure(err.ErrorCode == code, $"expected {code}, got {Py.Repr(err.ErrorCode)}");
        Ensure(gotStatus / 100 == status / 100, $"expected HTTP {status / 100}xx for {code}, got {Py.Repr(gotStatus)}");
        Ensure(!string.IsNullOrEmpty(err.Message), $"expected a non-empty {code} message, got {Py.Repr(err)}");
    }
}
