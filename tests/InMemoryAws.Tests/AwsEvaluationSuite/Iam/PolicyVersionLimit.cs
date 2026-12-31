// Translated from behavioral/iam/check_policy_version_limit.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.policy-version-limit</summary>
[Category("AwsEvaluationSuite")]
public sealed class PolicyVersionLimit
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

    private const string ErrLimitExceeded = "LimitExceeded";

    /// <summary>
    /// CreatePolicyVersion fails LimitExceeded on a 6th version, leaving the same 5 versions; after one
    /// version is deleted, a new version is created.
    /// </summary>
    [Test]
    [DisplayName("iam.policy-version-limit")]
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
        })).Policy.Arn;

        async Task CleanupPolicy(string? a = null)
        {
            a ??= arn;
            // A managed policy with non-default versions can't be deleted until they are removed.
            foreach (var v in ((await iam.ListPolicyVersionsAsync(new ListPolicyVersionsRequest { PolicyArn = a })).Versions ?? []))
            {
                if (v.IsDefaultVersion != true)
                {
                    try
                    {
                        await iam.DeletePolicyVersionAsync(new DeletePolicyVersionRequest { PolicyArn = a, VersionId = v.VersionId });
                    }
                    catch (AmazonServiceException exc)
                    {
                        if (exc.ErrorCode != "NoSuchEntity")
                        {
                            throw;
                        }
                    }
                }
            }

            await iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = a });
        }

        ctx.OnCleanup(() => CleanupPolicy());
        // v1 already exists from create_policy.
        List<string> createdIds = [];

        foreach (var i in Enumerable.Range(2, 4))
        {
            var version = (await iam.CreatePolicyVersionAsync(new CreatePolicyVersionRequest
            {
                PolicyArn = arn,
                PolicyDocument = VersionDoc($"v{i}"),
                SetAsDefault = false,
            })).PolicyVersion;
            createdIds.Add(version.VersionId);
        }

        var versionsBefore = ((await iam.ListPolicyVersionsAsync(new ListPolicyVersionsRequest { PolicyArn = arn })).Versions ?? []);
        Ensure(versionsBefore.Count == 5, $"expected 5 versions before overflow, got {versionsBefore.Count}");

        string? message = null;
        string? code = null;
        try
        {
            await iam.CreatePolicyVersionAsync(new CreatePolicyVersionRequest
            {
                PolicyArn = arn,
                PolicyDocument = VersionDoc("v6"),
                SetAsDefault = false,
            });
            code = null;
            message = null;
        }
        catch (AmazonServiceException exc)
        {
            code = exc.ErrorCode;
            message = exc.Message;
        }

        Ensure(code == ErrLimitExceeded, $"Expected {ErrLimitExceeded}, got {Py.Repr(code)}");
        Ensure(
            message == "A managed policy can have up to 5 versions. Before you create a new version, you must delete an existing version.",
            $"expected the exact LimitExceeded message AWS returns, got {Py.Repr(message)}");

        var versionsAfter = ((await iam.ListPolicyVersionsAsync(new ListPolicyVersionsRequest { PolicyArn = arn })).Versions ?? []);
        Ensure(versionsAfter.Count == 5, $"expected still 5 versions after rejected call, got {versionsAfter.Count}");
        Ensure(
            (versionsAfter.Select(v => v.VersionId).ToHashSet()).SetEquals(versionsBefore.Select(v => v.VersionId).ToHashSet()),
            $"version set changed after rejected create: before={Py.Repr(versionsBefore)} after={Py.Repr(versionsAfter)}");

        var freedId = createdIds[0];
        await iam.DeletePolicyVersionAsync(new DeletePolicyVersionRequest { PolicyArn = arn, VersionId = freedId });
        var restored = (await iam.CreatePolicyVersionAsync(new CreatePolicyVersionRequest
        {
            PolicyArn = arn,
            PolicyDocument = VersionDoc("v7"),
            SetAsDefault = false,
        })).PolicyVersion;

        var versionsRestored = ((await iam.ListPolicyVersionsAsync(new ListPolicyVersionsRequest { PolicyArn = arn })).Versions ?? []);
        var restoredIds = versionsRestored.Select(v => v.VersionId).ToHashSet();
        Ensure(versionsRestored.Count == 5, $"expected 5 versions after freeing one and creating one, got {versionsRestored.Count}");
        Ensure(!restoredIds.Contains(freedId), $"deleted version {Py.Repr(freedId)} still present: {Py.Repr(restoredIds)}");
        Ensure(restoredIds.Contains(restored.VersionId), $"newly created version {Py.Repr(restored.VersionId)} missing: {Py.Repr(restoredIds)}");
    }

    private static string VersionDoc(string tag)
    {
        return Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = "iam:GetUser",
                ["Resource"] = $"arn:aws:iam::*:user/sim2real-behav-{tag}",
            }),
        });
    }
}
