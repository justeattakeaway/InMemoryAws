// Translated from behavioral/iam/check_policy_version_delete_default_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.policy-version-delete-default-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PolicyVersionDeleteDefaultRejected
{
    /// <summary>
    /// DeletePolicyVersion on the default version fails DeleteConflict with AWS's exact message and leaves
    /// it default; once another version is default, the same delete succeeds.
    /// </summary>
    [Test]
    [DisplayName("iam.policy-version-delete-default-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var name = FidelityContext.UniqueName("sim2real-behav-pol-deldef-");
        JsonNode? docV1 = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = "s3:ListBucket",
                ["Resource"] = $"arn:aws:s3:::{name}",
            }),
        };
        var created = (await iam.CreatePolicyAsync(new CreatePolicyRequest { PolicyName = name, PolicyDocument = Dumps(docV1) })).Policy;
        var policyArn = created.Arn;
        var defaultVersionId = created.DefaultVersionId;
        ctx.OnCleanup(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = policyArn }));

        JsonNode? docV2 = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = "s3:GetObject",
                ["Resource"] = $"arn:aws:s3:::{name}/*",
            }),
        };

        var controlId = (await iam.CreatePolicyVersionAsync(new CreatePolicyVersionRequest
        {
            PolicyArn = policyArn,
            PolicyDocument = Dumps(docV2),
            SetAsDefault = false,
        })).PolicyVersion.VersionId;
        await iam.DeletePolicyVersionAsync(new DeletePolicyVersionRequest { PolicyArn = policyArn, VersionId = controlId });
        var versions = ((await iam.ListPolicyVersionsAsync(new ListPolicyVersionsRequest { PolicyArn = policyArn })).Versions ?? []).ToDictionary(v => v.VersionId, v => v);
        Ensure(!versions.ContainsKey(controlId), $"expected {controlId} gone after positive-control delete, got {Py.Repr(versions)}");

        // IAM's wire error code omits the "Exception" suffix of the modeled exception name (the class
        // is DeleteConflictException, but the response Error.Code is "DeleteConflict").
        var (code, message) = await ErrorCode(() => iam.DeletePolicyVersionAsync(new DeletePolicyVersionRequest
        {
            PolicyArn = policyArn,
            VersionId = defaultVersionId,
        }));
        Ensure(code == "DeleteConflict", $"expected DeleteConflict, got {code}");
        var expected = "Cannot delete the default version of a policy.";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");

        versions = ((await iam.ListPolicyVersionsAsync(new ListPolicyVersionsRequest { PolicyArn = policyArn })).Versions ?? []).ToDictionary(v => v.VersionId, v => v);
        Ensure(versions.ContainsKey(defaultVersionId), $"rejected delete must not remove {defaultVersionId}, got {Py.Repr(versions)}");
        Ensure(
            versions[defaultVersionId].IsDefaultVersion!.Value == true,
            $"expected {defaultVersionId} to remain default, got {Py.Repr(versions[defaultVersionId])}");

        var otherId = (await iam.CreatePolicyVersionAsync(new CreatePolicyVersionRequest
        {
            PolicyArn = policyArn,
            PolicyDocument = Dumps(docV2),
            SetAsDefault = true,
        })).PolicyVersion.VersionId;
        await iam.DeletePolicyVersionAsync(new DeletePolicyVersionRequest { PolicyArn = policyArn, VersionId = defaultVersionId });
        versions = ((await iam.ListPolicyVersionsAsync(new ListPolicyVersionsRequest { PolicyArn = policyArn })).Versions ?? []).ToDictionary(v => v.VersionId, v => v);
        Ensure(!versions.ContainsKey(defaultVersionId), $"expected {defaultVersionId} deletable once no longer default, got {Py.Repr(versions)}");
        Ensure(versions[otherId].IsDefaultVersion!.Value == true, $"expected {otherId} now default, got {Py.Repr(versions)}");
    }

    /// <summary>
    /// Call fn(); return its (Error.Code, Error.Message). An unexpected success raises.
    /// </summary>
    private static Task<(string Code, string Message)> ErrorCode<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"real AWS rejects this call, but it SUCCEEDED and returned {Py.Repr(result)}");
}
