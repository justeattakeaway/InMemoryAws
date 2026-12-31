// Translated from behavioral/iam/check_tag_policy_reserved_prefix_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.tag-policy-reserved-prefix-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class TagPolicyReservedPrefixRejected
{
    private static readonly string Document = Dumps(new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "s3:GetObject", ["Resource"] = "*" }),
    });

    /// <summary>
    /// TagPolicy on a customer-managed policy accepts an ordinary tag key, then refuses a batch that mixes
    /// one with the AWS-reserved 'aws:' prefix, applying none of it. Reference:
    /// https://docs.aws.amazon.com/IAM/latest/APIReference/API_TagPolicy.html
    /// </summary>
    [Test]
    [DisplayName("iam.tag-policy-reserved-prefix-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var policyName = FidelityContext.UniqueName("sim2real-behav-policy-");
        var policy = (await iam.CreatePolicyAsync(new CreatePolicyRequest { PolicyName = policyName, PolicyDocument = Document })).Policy;
        var policyArn = policy.Arn;
        ctx.OnCleanup(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = policyArn }));

        await iam.TagPolicyAsync(new TagPolicyRequest { PolicyArn = policyArn, Tags = [new Tag { Key = "team", Value = "payments" }] });
        var tagsAfterFirst = ((await iam.ListPolicyTagsAsync(new ListPolicyTagsRequest { PolicyArn = policyArn })).Tags ?? []).ToDictionary(t => t.Key, t => t.Value);
        Ensure(
            Py.Equal(tagsAfterFirst, new Dictionary<string, string> { ["team"] = "payments" }),
            $"expected the policy to carry only team=payments after the first TagPolicy call, got {Py.Repr(tagsAfterFirst)}");

        List<Tag> mixedBatch = [new Tag { Key = "stage", Value = "canary" }, new Tag { Key = "aws:internal-marker", Value = "blocked" }];

        var succeeded1 = false;
        try
        {
            await iam.TagPolicyAsync(new TagPolicyRequest { PolicyArn = policyArn, Tags = mixedBatch });
            succeeded1 = true;
        }
        catch (AmazonServiceException exc)
        {
            var error = exc;
            Ensure(error.ErrorCode == "InvalidInput", $"expected InvalidInput, got {Py.Repr(error.ErrorCode)}");
            Ensure(
                error.Message == "Tag keys beginning with aws: are reserved for system use.",
                $"unexpected refusal message: {Py.Repr(error.Message)}");
        }

        if (succeeded1)
        {
            throw Fail("TagPolicy accepted a batch containing an 'aws:'-prefixed key, but real AWS refuses the entire call");
        }

        var tagsAfterRejection = ((await iam.ListPolicyTagsAsync(new ListPolicyTagsRequest { PolicyArn = policyArn })).Tags ?? []).ToDictionary(t => t.Key, t => t.Value);
        Ensure(
            Py.Equal(tagsAfterRejection, tagsAfterFirst),
            $"a rejected TagPolicy call must leave the policy's tags untouched: {Py.Repr(tagsAfterFirst)} -> {Py.Repr(tagsAfterRejection)}");
    }
}
