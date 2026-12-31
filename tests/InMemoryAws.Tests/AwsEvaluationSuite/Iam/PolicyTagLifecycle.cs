// Translated from behavioral/iam/check_policy_tag_lifecycle.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.policy-tag-lifecycle</summary>
[Category("AwsEvaluationSuite")]
public sealed class PolicyTagLifecycle
{
    /// <summary>
    /// Tags attach to a customer-managed policy via TagPolicy, are visible via ListPolicyTags, and a
    /// targeted key disappears after UntagPolicy while an untouched key survives.
    /// </summary>
    [Test]
    [DisplayName("iam.policy-tag-lifecycle")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var name = FidelityContext.UniqueName("sim2real-behav-pol-tags-");
        JsonNode? doc = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = "s3:ListBucket",
                ["Resource"] = $"arn:aws:s3:::{name}",
            }),
        };
        var policyArn = (await iam.CreatePolicyAsync(new CreatePolicyRequest { PolicyName = name, PolicyDocument = Dumps(doc) })).Policy.Arn;
        ctx.OnCleanup(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = policyArn }));

        await RetryUntilSuccess(() => iam.TagPolicyAsync(new TagPolicyRequest
        {
            PolicyArn = policyArn,
            Tags = [new Tag { Key = "Environment", Value = "sim2real-test" }, new Tag { Key = "Owner", Value = "behavioral-suite" }],
        }));

        var tags = Tagmap(((await iam.ListPolicyTagsAsync(new ListPolicyTagsRequest { PolicyArn = policyArn })).Tags ?? []));
        Ensure(
            tags.GetValueOrDefault("Environment") == "sim2real-test",
            $"expected tag Environment=sim2real-test after TagPolicy, got {Py.Repr(tags)}");
        Ensure(tags.GetValueOrDefault("Owner") == "behavioral-suite", $"expected tag Owner=behavioral-suite after TagPolicy, got {Py.Repr(tags)}");

        await iam.UntagPolicyAsync(new UntagPolicyRequest { PolicyArn = policyArn, TagKeys = ["Environment"] });

        var tagsAfter = Tagmap(((await iam.ListPolicyTagsAsync(new ListPolicyTagsRequest { PolicyArn = policyArn })).Tags ?? []));
        Ensure(!tagsAfter.ContainsKey("Environment"), $"expected Environment removed after UntagPolicy, still present in {Py.Repr(tagsAfter)}");
        Ensure(
            tagsAfter.GetValueOrDefault("Owner") == "behavioral-suite",
            $"expected untouched tag Owner=behavioral-suite to survive UntagPolicy, got {Py.Repr(tagsAfter)}");
    }

    private static Dictionary<string, string> Tagmap(List<Tag> tags)
    {
        return tags.ToDictionary(t => t.Key, t => t.Value);
    }

    private static async Task<T> RetryUntilSuccess<T>(Func<Task<T>> fn, double timeoutS = 15.0, double intervalS = 1.0)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;

        while (true)
        {
            try
            {
                return await fn();
            }
            catch (AmazonServiceException exc)
            {
                var code = exc.ErrorCode;

                if (code != "NoSuchEntityException" || FidelityTime.Monotonic() >= deadline)
                {
                    throw;
                }

                await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
            }
        }
    }
}
