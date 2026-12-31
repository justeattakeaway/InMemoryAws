// Translated from behavioral/iam/check_set_default_policy_version_lifecycle.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.set-default-policy-version-lifecycle</summary>
[Category("AwsEvaluationSuite")]
public sealed class SetDefaultPolicyVersionLifecycle
{
    private const string Check = "set-default-policy-version-lifecycle";

    /// <summary>
    /// SetDefaultPolicyVersion promoting a non-default version updates GetPolicy.DefaultVersionId and flips
    /// the IsDefaultVersion flag on both the previously-default and newly-default GetPolicyVersion
    /// responses.
    /// </summary>
    [Test]
    [DisplayName("iam.set-default-policy-version-lifecycle")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var name = FidelityContext.UniqueName("sim2real-behav-pol-");

        JsonNode? docV1 = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = "s3:ListBucket",
                ["Resource"] = $"arn:aws:s3:::{name}-v1",
            }),
        };
        JsonNode? docV2 = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = "s3:GetObject",
                ["Resource"] = $"arn:aws:s3:::{name}-v2/*",
            }),
        };

        var policy = (await iam.CreatePolicyAsync(new CreatePolicyRequest
        {
            PolicyName = name,
            PolicyDocument = Dumps(docV1),
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        })).Policy;
        var policyArn = policy.Arn;
        Ensure(policy.DefaultVersionId == "v1", "policy['DefaultVersionId'] == 'v1'");

        async Task Cleanup()
        {
            List<PolicyVersion> versions = default!;
            try
            {
                versions = ((await iam.ListPolicyVersionsAsync(new ListPolicyVersionsRequest { PolicyArn = policyArn })).Versions ?? []);
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode == "NoSuchEntityException")
                {
                    return;
                }

                throw;
            }

            foreach (var v in versions)
            {
                if (v.IsDefaultVersion != true)
                {
                    try
                    {
                        await iam.DeletePolicyVersionAsync(new DeletePolicyVersionRequest { PolicyArn = policyArn, VersionId = v.VersionId });
                    }
                    catch (AmazonServiceException err)
                    {
                        if (err.ErrorCode != "NoSuchEntity")
                        {
                            throw;
                        }
                    }
                }
            }

            try
            {
                await iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = policyArn });
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "NoSuchEntityException")
                {
                    throw;
                }
            }
        }

        ctx.OnCleanup(Cleanup);

        var v2 = (await iam.CreatePolicyVersionAsync(new CreatePolicyVersionRequest
        {
            PolicyArn = policyArn,
            PolicyDocument = Dumps(docV2),
            SetAsDefault = false,
        })).PolicyVersion;
        Ensure(v2.VersionId == "v2", "v2['VersionId'] == 'v2'");
        Ensure(v2.IsDefaultVersion!.Value == false, "v2['IsDefaultVersion'] is False");

        // default is still v1 before promotion
        Ensure(
            (await iam.GetPolicyAsync(new GetPolicyRequest { PolicyArn = policyArn })).Policy.DefaultVersionId == "v1",
            "iam.get_policy(PolicyArn=policy_arn)['Policy']['DefaultVersionId'] == 'v1'");

        await iam.SetDefaultPolicyVersionAsync(new SetDefaultPolicyVersionRequest { PolicyArn = policyArn, VersionId = "v2" });

        var fetchedPolicy = await PollUntil(
            async () => (await iam.GetPolicyAsync(new GetPolicyRequest { PolicyArn = policyArn })).Policy,
            p => p.DefaultVersionId == "v2",
            timeoutS: 20.0,
            description: "SetDefaultPolicyVersion(v2) reflected in GetPolicy.DefaultVersionId");
        Ensure(fetchedPolicy.DefaultVersionId == "v2", "fetched_policy['DefaultVersionId'] == 'v2'");

        var v1After = (await iam.GetPolicyVersionAsync(new GetPolicyVersionRequest { PolicyArn = policyArn, VersionId = "v1" })).PolicyVersion;
        var v2After = (await iam.GetPolicyVersionAsync(new GetPolicyVersionRequest { PolicyArn = policyArn, VersionId = "v2" })).PolicyVersion;
        Ensure(v1After.IsDefaultVersion!.Value == false, "v1_after['IsDefaultVersion'] is False");
        Ensure(v2After.IsDefaultVersion!.Value == true, "v2_after['IsDefaultVersion'] is True");
    }

    private static async Task<T> PollUntil<T>(Func<Task<T>> probe, Func<T, bool> predicate, double timeoutS = 20.0, double intervalS = 1.0, string description = "condition")
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        var result = await probe();

        while (!predicate(result))
        {
            if (FidelityTime.Monotonic() >= deadline)
            {
                throw Fail($"{description} not reached within {timeoutS}s; last observation {Py.Repr(result)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
            result = await probe();
        }

        return result;
    }
}
