// Translated from behavioral/iam/check_op_contract_create_policy_version.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.op-contract-create-policy-version</summary>
[Category("AwsEvaluationSuite")]
public sealed class OpContractCreatePolicyVersion
{
    /// <summary>
    /// CreatePolicyVersion adds a non-default version and SetAsDefault moves DefaultVersionId; a 6th
    /// version is rejected with LimitExceeded without changing the set, and freeing a slot lets it succeed
    /// again. Reference: https://docs.aws.amazon.com/IAM/latest/APIReference/API_CreatePolicyVersion.html
    /// </summary>
    [Test]
    [DisplayName("iam.op-contract-create-policy-version")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;

        var policyName = FidelityContext.UniqueName("sim2real-policy-");
        var created = (await iam.CreatePolicyAsync(new CreatePolicyRequest
        {
            PolicyName = policyName,
            PolicyDocument = Document("v1"),
            Tags = [new Tag { Key = "sim2real", Value = "op-contract-create-policy-version" }],
        })).Policy;
        var policyArn = created.Arn;
        ctx.OnCleanup(() => DeletePolicyAndVersions(iam, policyArn));
        Ensure(
            created.DefaultVersionId == "v1",
            $"expected a freshly created policy's DefaultVersionId to be 'v1', got {Py.Repr(created.DefaultVersionId)}");

        var v2 = (await iam.CreatePolicyVersionAsync(new CreatePolicyVersionRequest { PolicyArn = policyArn, PolicyDocument = Document("v2") })).PolicyVersion;
        Ensure(
            v2.IsDefaultVersion!.Value == false,
            $"expected v2 (no SetAsDefault) to not be default, got IsDefaultVersion={Py.Repr(v2.IsDefaultVersion)}");

        var v3 = (await iam.CreatePolicyVersionAsync(new CreatePolicyVersionRequest
        {
            PolicyArn = policyArn,
            PolicyDocument = Document("v3"),
            SetAsDefault = true,
        })).PolicyVersion;
        Ensure(
            v3.IsDefaultVersion!.Value == true,
            $"expected v3 (SetAsDefault=True) to be default, got IsDefaultVersion={Py.Repr(v3.IsDefaultVersion)}");
        var defaultAfterV3 = (await iam.GetPolicyAsync(new GetPolicyRequest { PolicyArn = policyArn })).Policy.DefaultVersionId;
        Ensure(
            defaultAfterV3 == v3.VersionId,
            $"expected GetPolicy DefaultVersionId to follow SetAsDefault to {Py.Repr(v3.VersionId)}, got {Py.Repr(defaultAfterV3)}");

        // Fill up to the 5-version cap (v1, v2, v3 already exist -> add v4, v5).
        var v4 = (await iam.CreatePolicyVersionAsync(new CreatePolicyVersionRequest { PolicyArn = policyArn, PolicyDocument = Document("v4") })).PolicyVersion;
        await iam.CreatePolicyVersionAsync(new CreatePolicyVersionRequest { PolicyArn = policyArn, PolicyDocument = Document("v5") });
        var versionsAtCap = ((await iam.ListPolicyVersionsAsync(new ListPolicyVersionsRequest { PolicyArn = policyArn })).Versions ?? []);
        Ensure(versionsAtCap.Count == 5, $"expected 5 versions, got {versionsAtCap.Count}");
        var versionIdsAtCap = versionsAtCap.Select(v => v.VersionId).ToHashSet();

        await AssertRejectsOverCap(() => iam.CreatePolicyVersionAsync(new CreatePolicyVersionRequest
        {
            PolicyArn = policyArn,
            PolicyDocument = Document("overflow"),
        }));

        // Independent read: the rejected call must not have changed the version set at all.
        var versionsAfterRejection = ((await iam.ListPolicyVersionsAsync(new ListPolicyVersionsRequest { PolicyArn = policyArn })).Versions ?? []);
        Ensure(
            versionsAfterRejection.Count == 5,
            $"rejected create_policy_version must not add a version, expected 5, got {versionsAfterRejection.Count}");
        Ensure(
            (versionsAfterRejection.Select(v => v.VersionId).ToHashSet()).SetEquals(versionIdsAtCap),
            $"rejected create_policy_version changed the version set: before={Py.Repr(versionIdsAtCap.Order(StringComparer.Ordinal).ToList())}, after={Py.Repr((versionsAfterRejection.Select(v => v.VersionId)).Order(StringComparer.Ordinal).ToList())}");

        // Restore beat: freeing a slot below the cap must make the identical call succeed again.
        await iam.DeletePolicyVersionAsync(new DeletePolicyVersionRequest { PolicyArn = policyArn, VersionId = v4.VersionId });
        var restored = (await iam.CreatePolicyVersionAsync(new CreatePolicyVersionRequest
        {
            PolicyArn = policyArn,
            PolicyDocument = Document("restored"),
        })).PolicyVersion;
        var versionsFinal = ((await iam.ListPolicyVersionsAsync(new ListPolicyVersionsRequest { PolicyArn = policyArn })).Versions ?? []);
        var finalIds = versionsFinal.Select(v => v.VersionId).ToHashSet();
        Ensure(
            finalIds.Contains(restored.VersionId),
            $"expected the post-restore version {Py.Repr(restored.VersionId)} among {Py.Repr(finalIds.Order(StringComparer.Ordinal).ToList())}");
        Ensure(versionsFinal.Count == 5, $"expected 5 versions after restore-and-recreate, got {versionsFinal.Count}");
    }

    private static string Document(string marker)
    {
        return Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject { ["Sid"] = marker, ["Effect"] = "Allow", ["Action"] = "s3:GetObject", ["Resource"] = "*" }),
        });
    }

    private static async Task DeletePolicyAndVersions(AmazonIdentityManagementServiceClient iam, string policyArn)
    {
        var versions = ((await iam.ListPolicyVersionsAsync(new ListPolicyVersionsRequest { PolicyArn = policyArn })).Versions ?? []);

        foreach (var v in versions)
        {
            if (v.IsDefaultVersion != true)
            {
                await iam.DeletePolicyVersionAsync(new DeletePolicyVersionRequest { PolicyArn = policyArn, VersionId = v.VersionId });
            }
        }

        await iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = policyArn });
    }

    /// <summary>
    /// Call fn(); assert it raises LimitExceeded. An unexpected success raises AssertionError.
    /// </summary>
    private static async Task AssertRejectsOverCap<T>(Func<Task<T>> fn)
    {
        T result = default!;
        try
        {
            result = await fn();
        }
        catch (AmazonServiceException exc)
        {
            var code = exc.ErrorCode;
            Ensure(code == "LimitExceeded", $"expected LimitExceeded (max 5 versions/policy), got {Py.Repr(code)}");
            return;
        }

        throw Fail($"real AWS rejects a 6th policy version, but it SUCCEEDED and returned {Py.Repr(result)}");
    }
}
