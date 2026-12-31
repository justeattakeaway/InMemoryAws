// Translated from behavioral/iam/check_policy_version_limit_exceeded.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.policy-version-limit-exceeded</summary>
[Category("AwsEvaluationSuite")]
public sealed class PolicyVersionLimitExceeded
{
    /// <summary>
    /// A 6th CreatePolicyVersion fails LimitExceeded (HTTP 409, exact message) leaving 5 versions; after
    /// deleting one, the same call succeeds. The deleted policy then reads NoSuchEntity (404).
    /// </summary>
    [Test]
    [DisplayName("iam.policy-version-limit-exceeded")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var policyName = FidelityContext.UniqueName("sim2real-verlimit-");
        JsonNode? baseDoc = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = "s3:GetObject",
                ["Resource"] = "arn:aws:s3:::sim2real-base/*",
            }),
        };
        var policyArn = (await iam.CreatePolicyAsync(new CreatePolicyRequest { PolicyName = policyName, PolicyDocument = Dumps(baseDoc) })).Policy.Arn;
        ctx.OnCleanup(() => Ignore(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = policyArn }), "NoSuchEntity"));

        List<string> createdVersionIds = [];

        foreach (var i in Enumerable.Range(0, 4))
        {
            JsonNode? doc = new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Action"] = "s3:GetObject",
                    ["Resource"] = $"arn:aws:s3:::sim2real-v{i}/*",
                }),
            };
            var version = (await iam.CreatePolicyVersionAsync(new CreatePolicyVersionRequest
            {
                PolicyArn = policyArn,
                PolicyDocument = Dumps(doc),
                SetAsDefault = false,
            })).PolicyVersion;
            createdVersionIds.Add(version.VersionId);
        }

        var versionsBefore = ((await iam.ListPolicyVersionsAsync(new ListPolicyVersionsRequest { PolicyArn = policyArn })).Versions ?? []);
        Ensure(versionsBefore.Count == 5, $"expected 5 versions before overflow, got {versionsBefore.Count}");

        foreach (var vid in createdVersionIds)
        {
            ctx.OnCleanup(() => Ignore(
                () => iam.DeletePolicyVersionAsync(new DeletePolicyVersionRequest { PolicyArn = policyArn, VersionId = vid }),
                "NoSuchEntity"));
        }

        JsonNode? overflowDoc = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = "s3:GetObject",
                ["Resource"] = "arn:aws:s3:::sim2real-overflow/*",
            }),
        };
        var (code, status, message) = await ExpectRejected(
            ctx,
            iam,
            policyArn,
            () => iam.CreatePolicyVersionAsync(new CreatePolicyVersionRequest { PolicyArn = policyArn, PolicyDocument = Dumps(overflowDoc) }));
        Ensure(code == "LimitExceeded", $"expected LimitExceeded, got {Py.Repr(code)}");
        Ensure(status == 409, $"expected HTTP 409 for LimitExceeded, got {Py.Repr(status)}");
        var expectedMessage = "A managed policy can have up to 5 versions. Before you create a new version, you must delete an existing version.";
        Ensure(message == expectedMessage, $"expected the message {Py.Repr(expectedMessage)}, got {Py.Repr(message)}");

        var versionsAfter = ((await iam.ListPolicyVersionsAsync(new ListPolicyVersionsRequest { PolicyArn = policyArn })).Versions ?? []);
        Ensure(versionsAfter.Count == 5, $"expected still 5 versions after rejected call, got {versionsAfter.Count}");
        Ensure(
            (versionsAfter.Select(v => v.VersionId).ToHashSet()).SetEquals(versionsBefore.Select(v => v.VersionId).ToHashSet()),
            "{v['VersionId'] for v in versions_after} == {v['VersionId'] for v in versions_before}");

        var freedVid = createdVersionIds[0];
        await iam.DeletePolicyVersionAsync(new DeletePolicyVersionRequest { PolicyArn = policyArn, VersionId = freedVid });

        var restored = (await iam.CreatePolicyVersionAsync(new CreatePolicyVersionRequest
        {
            PolicyArn = policyArn,
            PolicyDocument = Dumps(overflowDoc),
            SetAsDefault = false,
        })).PolicyVersion;
        var restoredVid = restored.VersionId;
        ctx.OnCleanup(() => Ignore(
            () => iam.DeletePolicyVersionAsync(new DeletePolicyVersionRequest { PolicyArn = policyArn, VersionId = restoredVid }),
            "NoSuchEntity"));

        var versionsRestored = ((await iam.ListPolicyVersionsAsync(new ListPolicyVersionsRequest { PolicyArn = policyArn })).Versions ?? []);
        var restoredIds = versionsRestored.Select(v => v.VersionId).ToHashSet();
        Ensure(versionsRestored.Count == 5, $"expected 5 versions after restore, got {versionsRestored.Count}");
        Ensure(!restoredIds.Contains(freedVid), $"freed version {Py.Repr(freedVid)} still present after delete");
        Ensure(restoredIds.Contains(restoredVid), $"restored version {Py.Repr(restoredVid)} missing after the retried call succeeded");

        // Non-default versions must be deleted before the policy can be.
        foreach (var v in versionsRestored)
        {
            if (v.IsDefaultVersion != true)
            {
                await iam.DeletePolicyVersionAsync(new DeletePolicyVersionRequest { PolicyArn = policyArn, VersionId = v.VersionId });
            }
        }

        await iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = policyArn });

        GetPolicyResponse gone = default!;
        var succeeded1 = false;
        try
        {
            gone = await iam.GetPolicyAsync(new GetPolicyRequest { PolicyArn = policyArn });
            succeeded1 = true;
        }
        catch (AmazonServiceException exc)
        {
            var err = exc;
            var gotStatus = (int)exc.StatusCode;
            Ensure(
                err.ErrorCode == "NoSuchEntity" && gotStatus == 404,
                $"expected NoSuchEntity/404 for the deleted policy, got {Py.Repr(err.ErrorCode)}/{Py.Repr(gotStatus)}");
            expectedMessage = $"Policy {policyArn} was not found.";
            Ensure(err.Message == expectedMessage, $"expected the message {Py.Repr(expectedMessage)}, got {Py.Repr(err.Message)}");
        }

        if (succeeded1)
        {
            throw Fail($"GetPolicy still serves the deleted policy: {Py.Repr(gone.Policy)}");
        }
    }

    /// <summary>
    /// Call fn(); return its ClientError (code, HTTP status, message). An unexpected success registers the
    /// created version for cleanup, then raises.
    /// </summary>
    private static async Task<(string, int, string)> ExpectRejected(FidelityContext ctx, AmazonIdentityManagementServiceClient iam, string policyArn, Func<Task<CreatePolicyVersionResponse>> fn)
    {
        PolicyVersion version = default!;
        try
        {
            version = (await fn()).PolicyVersion;
        }
        catch (AmazonServiceException e)
        {
            return (e.ErrorCode, (int)e.StatusCode, e.Message);
        }

        var vid = version.VersionId;
        ctx.OnCleanup(() => Ignore(
            () => iam.DeletePolicyVersionAsync(new DeletePolicyVersionRequest { PolicyArn = policyArn, VersionId = vid }),
            "NoSuchEntity"));
        throw Fail($"expected LimitExceeded, but CreatePolicyVersion succeeded and returned version {Py.Repr(vid)}");
    }
}
