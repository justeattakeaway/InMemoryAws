// Translated from behavioral/iam/check_delete_policy_version.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.delete-policy-version</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeletePolicyVersion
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

    /// <summary>
    /// DeletePolicyVersion removes a non-default version, and the removed version becomes both invisible
    /// and unusable while the default is untouched.
    /// </summary>
    [Test]
    [DisplayName("iam.delete-policy-version")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var arn = (await iam.CreatePolicyAsync(new CreatePolicyRequest
        {
            PolicyName = FidelityContext.UniqueName("sim2real-behav-pol-"),
            PolicyDocument = MinimalPolicyDocument,
            Path = "/",
            Tags = [new Tag { Key = "sim2real", Value = "delete-policy-version" }],
        })).Policy.Arn;
        ctx.OnCleanup(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = arn }));
        var newDoc = Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = "iam:GetUser",
                ["Resource"] = "arn:aws:iam::*:user/sim2real-behav-del",
            }),
        });
        await iam.CreatePolicyVersionAsync(new CreatePolicyVersionRequest { PolicyArn = arn, PolicyDocument = newDoc, SetAsDefault = false });

        // positive control: v2 is really there via an independent read, before we touch it
        var beforeIds = ((await iam.ListPolicyVersionsAsync(new ListPolicyVersionsRequest { PolicyArn = arn })).Versions ?? []).Select(v => v.VersionId).ToList();
        Ensure(beforeIds.Contains("v2"), $"expected v2 present after create_policy_version, got {Py.Repr(beforeIds)}");

        await iam.DeletePolicyVersionAsync(new DeletePolicyVersionRequest { PolicyArn = arn, VersionId = "v2" });

        var afterIds = ((await iam.ListPolicyVersionsAsync(new ListPolicyVersionsRequest { PolicyArn = arn })).Versions ?? []).Select(v => v.VersionId).ToList();
        Ensure(!afterIds.Contains("v2"), $"expected v2 removed after delete_policy_version, got {Py.Repr(afterIds)}");
        Ensure(afterIds.Contains("v1"), $"expected default version v1 untouched, got {Py.Repr(afterIds)}");

        // the deleted version is not just absent from the list, it is unusable
        var (getCode, getMessage) = await Error(() => iam.GetPolicyVersionAsync(new GetPolicyVersionRequest { PolicyArn = arn, VersionId = "v2" }));
        Ensure(getCode == "NoSuchEntity", $"expected NoSuchEntity reading deleted version v2, got {getCode}");
        var expectedGet = $"Policy {arn} version v2 does not exist or is not attachable.";
        Ensure(getMessage == expectedGet, $"expected message {Py.Repr(expectedGet)}, got {Py.Repr(getMessage)}");
        var (deleteCode, deleteMessage) = await Error(() => iam.DeletePolicyVersionAsync(new DeletePolicyVersionRequest
        {
            PolicyArn = arn,
            VersionId = "v2",
        }));
        Ensure(deleteCode == "NoSuchEntity", $"expected NoSuchEntity re-deleting version v2, got {deleteCode}");
        var expectedDelete = $"Policy {arn} version v2 does not exist or is not attachable.";
        Ensure(deleteMessage == expectedDelete, $"expected message {Py.Repr(expectedDelete)}, got {Py.Repr(deleteMessage)}");
    }

    /// <summary>
    /// Call fn(); return its (code, message). An unexpected SUCCESS raises.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected the call to be rejected, but it succeeded and returned {Py.Repr(result)}");
}
