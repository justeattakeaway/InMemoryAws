// Translated from behavioral/iam/check_policy_versions_create_and_list.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.policy-versions-create-and-list</summary>
[Category("AwsEvaluationSuite")]
public sealed class PolicyVersionsCreateAndList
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
    /// CreatePolicyVersion adds a new version; ListPolicyVersions shows both, and only the new one is
    /// default.
    /// </summary>
    [Test]
    [DisplayName("iam.policy-versions-create-and-list")]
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
            Tags = [new Tag { Key = "sim2real", Value = "policy-versions-create-and-list" }],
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
        var newDoc = Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = "iam:ListUsers",
                ["Resource"] = "arn:aws:iam::*:user/sim2real-behav-*",
            }),
        });
        await iam.CreatePolicyVersionAsync(new CreatePolicyVersionRequest { PolicyArn = arn, PolicyDocument = newDoc, SetAsDefault = true });
        var versions = ((await iam.ListPolicyVersionsAsync(new ListPolicyVersionsRequest { PolicyArn = arn })).Versions ?? []);
        Ensure(versions.Count == 2, $"expected exactly 2 versions (v1 + new), got {versions.Count}: {Py.Repr(versions)}");
        var versionIds = versions.Select(v => v.VersionId).ToList();
        Ensure(versionIds.Contains("v1"), $"expected v1 in {Py.Repr(versionIds)}");
        Ensure(versionIds.Contains("v2"), $"expected v2 in {Py.Repr(versionIds)}");
        var defaultIds = versions.Where(v => v.IsDefaultVersion == true).Select(v => v.VersionId).ToList();
        Ensure(defaultIds.SequenceEqual(["v2"]), $"expected only v2 to be the default version, got {Py.Repr(defaultIds)}");
    }
}
