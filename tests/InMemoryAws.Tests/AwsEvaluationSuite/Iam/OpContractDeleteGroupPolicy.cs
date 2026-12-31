// Translated from behavioral/iam/check_op_contract_delete_group_policy.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.op-contract-deleteGroupPolicy</summary>
[Category("AwsEvaluationSuite")]
public sealed class OpContractDeleteGroupPolicy
{
    /// <summary>
    /// DeleteGroupPolicy removes only the named inline policy; reading or re-deleting it, and deleting a
    /// never-created name, fail NoSuchEntity with AWS's exact message.
    /// </summary>
    [Test]
    [DisplayName("iam.op-contract-deleteGroupPolicy")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var group = FidelityContext.UniqueName("sim2real-behav-gpgroup-");
        await iam.CreateGroupAsync(new CreateGroupRequest { GroupName = group });
        ctx.OnCleanup(() => iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = group }));

        var doc = Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Deny", ["Action"] = "*", ["Resource"] = "*" }),
        });
        await iam.PutGroupPolicyAsync(new PutGroupPolicyRequest { GroupName = group, PolicyName = "keep-me", PolicyDocument = doc });
        ctx.OnCleanup(() => iam.DeleteGroupPolicyAsync(new DeleteGroupPolicyRequest { GroupName = group, PolicyName = "keep-me" }));
        await iam.PutGroupPolicyAsync(new PutGroupPolicyRequest { GroupName = group, PolicyName = "remove-me", PolicyDocument = doc });

        await iam.DeleteGroupPolicyAsync(new DeleteGroupPolicyRequest { GroupName = group, PolicyName = "remove-me" });
        var names = ((await iam.ListGroupPoliciesAsync(new ListGroupPoliciesRequest { GroupName = group })).PolicyNames ?? []);
        Ensure(names.SequenceEqual(["keep-me"]), $"expected only the sibling policy to survive, got {Py.Repr(names)}");

        var (code, message) = await Error(() => iam.GetGroupPolicyAsync(new GetGroupPolicyRequest { GroupName = group, PolicyName = "remove-me" }));
        Ensure(code == "NoSuchEntity", code);
        var expected = "The group policy with name remove-me cannot be found.";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");

        var (codeRedelete, messageRedelete) = await Error(() => iam.DeleteGroupPolicyAsync(new DeleteGroupPolicyRequest
        {
            GroupName = group,
            PolicyName = "remove-me",
        }));
        Ensure(codeRedelete == "NoSuchEntity", codeRedelete);
        Ensure(messageRedelete == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(messageRedelete)}");

        var (code2, message2) = await Error(() => iam.DeleteGroupPolicyAsync(new DeleteGroupPolicyRequest
        {
            GroupName = group,
            PolicyName = "never-existed",
        }));
        Ensure(code2 == "NoSuchEntity", code2);
        var expected2 = "The group policy with name never-existed cannot be found.";
        Ensure(message2 == expected2, $"expected message {Py.Repr(expected2)}, got {Py.Repr(message2)}");
        var namesFinal = ((await iam.ListGroupPoliciesAsync(new ListGroupPoliciesRequest { GroupName = group })).PolicyNames ?? []);
        Ensure(namesFinal.SequenceEqual(["keep-me"]), $"expected the sibling policy untouched by the rejected deletes, got {Py.Repr(namesFinal)}");
    }

    /// <summary>
    /// Call fn(); return its (code, message). An unexpected success raises.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected the call to be rejected, but it succeeded and returned {Py.Repr(result)}");
}
