// Translated from behavioral/iam/check_policy_tags_lifecycle.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.policy-tags-lifecycle</summary>
[Category("AwsEvaluationSuite")]
public sealed class PolicyTagsLifecycle
{
    /// <summary>
    /// Tagging a managed policy makes tags visible via ListPolicyTags; untagging removes them.
    /// </summary>
    [Test]
    [DisplayName("iam.policy-tags-lifecycle")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var name = FidelityContext.UniqueName("sim2real-policy-");
        JsonNode? doc = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "s3:GetObject", ["Resource"] = "*" }),
        };
        var created = await iam.CreatePolicyAsync(new CreatePolicyRequest { PolicyName = name, PolicyDocument = Dumps(doc) });
        var arn = created.Policy.Arn;
        ctx.OnCleanup(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = arn }));

        var initial = ((await iam.ListPolicyTagsAsync(new ListPolicyTagsRequest { PolicyArn = arn })).Tags ?? []);
        Ensure(Py.Equal(initial, Array.Empty<object>()), $"expected no tags before TagPolicy, got {Py.Repr(initial)}");

        List<Tag> tags = [new Tag { Key = "env", Value = "test" }, new Tag { Key = "owner", Value = "platform" }];
        await iam.TagPolicyAsync(new TagPolicyRequest { PolicyArn = arn, Tags = tags });

        var listed = ((await iam.ListPolicyTagsAsync(new ListPolicyTagsRequest { PolicyArn = arn })).Tags ?? []);
        Ensure(
            (listed.Select(t => (t.Key, t.Value)).ToHashSet()).SetEquals(tags.Select(t => (t.Key, t.Value)).ToHashSet()),
            $"expected tags {Py.Repr(tags)}, got {Py.Repr(listed)}");

        await iam.UntagPolicyAsync(new UntagPolicyRequest { PolicyArn = arn, TagKeys = ["env", "owner"] });
        var after = ((await iam.ListPolicyTagsAsync(new ListPolicyTagsRequest { PolicyArn = arn })).Tags ?? []);
        Ensure(Py.Equal(after, Array.Empty<object>()), $"expected tags removed after UntagPolicy, got {Py.Repr(after)}");
    }
}
