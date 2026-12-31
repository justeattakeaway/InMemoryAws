// Translated from behavioral/iam/check_set_default_policy_version_invalid_version_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.set-default-policy-version-invalid-version-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class SetDefaultPolicyVersionInvalidVersionRejected
{
    private const string Check = "set-default-policy-version-invalid-version-rejected";

    /// <summary>
    /// SetDefaultPolicyVersion rejects a nonexistent VersionId with NoSuchEntity and keeps the current
    /// default, while an existing VersionId is accepted and becomes the default.
    /// </summary>
    [Test]
    [DisplayName("iam.set-default-policy-version-invalid-version-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var name = FidelityContext.UniqueName("sim2real-behav-pol-badver-");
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
        var policy = (await iam.CreatePolicyAsync(new CreatePolicyRequest
        {
            PolicyName = name,
            PolicyDocument = Dumps(docV1),
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        })).Policy;
        var policyArn = policy.Arn;

        async Task Cleanup()
        {
            List<PolicyVersion> versions = default!;
            try
            {
                versions = ((await iam.ListPolicyVersionsAsync(new ListPolicyVersionsRequest { PolicyArn = policyArn })).Versions ?? []);
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode == "NoSuchEntity")
                {
                    return;
                }

                throw;
            }

            foreach (var v in versions)
            {
                if (v.IsDefaultVersion != true)
                {
                    await iam.DeletePolicyVersionAsync(new DeletePolicyVersionRequest { PolicyArn = policyArn, VersionId = v.VersionId });
                }
            }

            await iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = policyArn });
        }

        ctx.OnCleanup(Cleanup);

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
        var v2 = (await iam.CreatePolicyVersionAsync(new CreatePolicyVersionRequest
        {
            PolicyArn = policyArn,
            PolicyDocument = Dumps(docV2),
            SetAsDefault = false,
        })).PolicyVersion.VersionId;

        // positive control: a VersionId that exists is accepted and becomes the default.
        await iam.SetDefaultPolicyVersionAsync(new SetDefaultPolicyVersionRequest { PolicyArn = policyArn, VersionId = v2 });
        var promoted = (await iam.GetPolicyAsync(new GetPolicyRequest { PolicyArn = policyArn })).Policy.DefaultVersionId;
        Ensure(promoted == v2, $"expected default version to become {Py.Repr(v2)} after a valid promotion, got {Py.Repr(promoted)}");

        var (code, msg) = await Error(() => iam.SetDefaultPolicyVersionAsync(new SetDefaultPolicyVersionRequest
        {
            PolicyArn = policyArn,
            VersionId = "v99",
        }));
        // The wire Error.Code is "NoSuchEntity", without the "Exception" suffix of the class name.
        Ensure(code == "NoSuchEntity", $"expected NoSuchEntity, got {code}");
        var want = $"Policy {policyArn} version v99 does not exist or is not attachable.";
        Ensure(msg == want, $"NoSuchEntity message: wanted {Py.Repr(want)}, got {Py.Repr(msg)}");

        // Still v2 from the positive control, not reverted to v1.
        var after = (await iam.GetPolicyAsync(new GetPolicyRequest { PolicyArn = policyArn })).Policy.DefaultVersionId;
        Ensure(after == v2, $"expected default version to remain {Py.Repr(v2)} after the rejected call, got {Py.Repr(after)}");
    }

    /// <summary>
    /// (code, message) of the refused call; an unexpected success is a failure.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected the call to be rejected, but it succeeded with {Py.Repr(result)}");
}
