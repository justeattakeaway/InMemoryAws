// Translated from behavioral/iam/check_op_contract_delete_policy_version.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.op-contract-deletePolicyVersion</summary>
[Category("AwsEvaluationSuite")]
public sealed class OpContractDeletePolicyVersion
{
    private static readonly JsonNode? DocV1 = new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "s3:ListBucket", ["Resource"] = "*" }),
    };
    private static readonly JsonNode? DocV2 = new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "s3:GetObject", ["Resource"] = "*" }),
    };

    /// <summary>
    /// DeletePolicyVersion removes a non-default version; DeleteConflict on the default version (a state,
    /// not a permanent property of the VersionId) until a different version is promoted, after which the
    /// identical delete call succeeds; an unknown VersionId 404s.
    /// </summary>
    [Test]
    [DisplayName("iam.op-contract-deletePolicyVersion")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;

        var policyName = FidelityContext.UniqueName("sim2real-behav-polver-");
        var created = await iam.CreatePolicyAsync(new CreatePolicyRequest { PolicyName = policyName, PolicyDocument = Dumps(DocV1) });
        var arn = created.Policy.Arn;
        var defaultVersionId = created.Policy.DefaultVersionId;
        ctx.OnCleanup(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = arn }));

        var v2 = await iam.CreatePolicyVersionAsync(new CreatePolicyVersionRequest
        {
            PolicyArn = arn,
            PolicyDocument = Dumps(DocV2),
            SetAsDefault = false,
        });
        var v2Id = v2.PolicyVersion.VersionId;
        Ensure(
            v2.PolicyVersion.IsDefaultVersion!.Value == false,
            $"expected new version not default, got {Py.Repr(v2.PolicyVersion.IsDefaultVersion)}");

        // success path: delete the non-default version
        var resp = await iam.DeletePolicyVersionAsync(new DeletePolicyVersionRequest { PolicyArn = arn, VersionId = v2Id });
        Ensure((int)resp.HttpStatusCode == 200, $"expected 200 on delete, got {(int)resp.HttpStatusCode}");
        var remainingIds = ((await iam.ListPolicyVersionsAsync(new ListPolicyVersionsRequest { PolicyArn = arn })).Versions ?? []).Select(v => v.VersionId).ToList();
        Ensure(!remainingIds.Contains(v2Id), $"expected {v2Id} gone after delete, still in {Py.Repr(remainingIds)}");
        Ensure(remainingIds.Contains(defaultVersionId), $"expected {defaultVersionId} to remain, got {Py.Repr(remainingIds)}");

        // a second non-default version, so the default can later be reassigned off default_version_id
        var v3 = await iam.CreatePolicyVersionAsync(new CreatePolicyVersionRequest
        {
            PolicyArn = arn,
            PolicyDocument = Dumps(DocV2),
            SetAsDefault = false,
        });
        var v3Id = v3.PolicyVersion.VersionId;

        // error boundary: attempting to delete the current default version is rejected
        var (conflictCode, conflictMsg) = await ClientError(() => iam.DeletePolicyVersionAsync(new DeletePolicyVersionRequest
        {
            PolicyArn = arn,
            VersionId = defaultVersionId,
        }));
        Ensure(conflictCode == "DeleteConflict", $"expected DeleteConflict, got {conflictCode}");
        Ensure(conflictMsg == "Cannot delete the default version of a policy.", $"unexpected DeleteConflict message {Py.Repr(conflictMsg)}");
        var idsAfterConflict = ((await iam.ListPolicyVersionsAsync(new ListPolicyVersionsRequest { PolicyArn = arn })).Versions ?? []).Select(v => v.VersionId).ToList();
        Ensure(
            idsAfterConflict.Contains(defaultVersionId),
            $"rejected delete must not remove the version: expected {defaultVersionId} still present, got {Py.Repr(idsAfterConflict)}");

        // restore: promote the other version to default, then the SAME VersionId that was just
        // rejected becomes deletable
        await iam.SetDefaultPolicyVersionAsync(new SetDefaultPolicyVersionRequest { PolicyArn = arn, VersionId = v3Id });
        await iam.DeletePolicyVersionAsync(new DeletePolicyVersionRequest { PolicyArn = arn, VersionId = defaultVersionId });
        var idsAfterRestore = ((await iam.ListPolicyVersionsAsync(new ListPolicyVersionsRequest { PolicyArn = arn })).Versions ?? []).Select(v => v.VersionId).ToList();
        Ensure(
            !idsAfterRestore.Contains(defaultVersionId),
            $"expected {defaultVersionId} deletable once no longer default, still in {Py.Repr(idsAfterRestore)}");
        Ensure(idsAfterRestore.SequenceEqual([v3Id]), $"expected only {v3Id} to remain, got {Py.Repr(idsAfterRestore)}");

        // distinct boundary: an unknown VersionId 404s
        var (nfCode, nfMsg) = await ClientError(() => iam.DeletePolicyVersionAsync(new DeletePolicyVersionRequest
        {
            PolicyArn = arn,
            VersionId = "v99",
        }));
        Ensure(nfCode == "NoSuchEntity", $"expected NoSuchEntity, got {nfCode}");
        Ensure(nfMsg == $"Policy {arn} version v99 does not exist or is not attachable.", $"unexpected NoSuchEntity message {Py.Repr(nfMsg)}");
    }

    /// <summary>
    /// Call fn(); return its botocore error (code, message). An unexpected SUCCESS raises.
    /// </summary>
    private static Task<(string Code, string Message)> ClientError<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected a ClientError, but the call SUCCEEDED and returned {Py.Repr(result)}");
}
