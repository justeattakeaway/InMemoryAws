// Translated from behavioral/iam/check_tag_policy_exceeds_limit_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.tag-policy-exceeds-limit-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class TagPolicyExceedsLimitRejected
{
    /// <summary>
    /// TagPolicy with 51 tags is rejected with ValidationError and applies none of them, while a
    /// within-limit batch on the same policy succeeds.
    /// </summary>
    [Test]
    [DisplayName("iam.tag-policy-exceeds-limit-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var name = FidelityContext.UniqueName("sim2real-policy-limit-");
        JsonNode? doc = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "s3:GetObject", ["Resource"] = "*" }),
        };
        var arn = (await iam.CreatePolicyAsync(new CreatePolicyRequest { PolicyName = name, PolicyDocument = Dumps(doc) })).Policy.Arn;
        ctx.OnCleanup(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = arn }));

        // Tags is modeled with maxItems=50, so 51 fails input validation (ValidationError)
        // before the resource-level LimitExceeded check runs.
        var tooMany = Enumerable.Range(0, 51).Select(i => new Tag { Key = $"k{i}", Value = $"v{i}" }).ToList();
        var (code, message) = await Error(() => iam.TagPolicyAsync(new TagPolicyRequest { PolicyArn = arn, Tags = tooMany }));
        Ensure(code == "ValidationError", $"expected ValidationError, got {code}");
        var expected = "1 validation error detected: Value at 'tags' failed to satisfy constraint: Member must have length less than or equal to 50";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");

        var afterReject = ((await iam.ListPolicyTagsAsync(new ListPolicyTagsRequest { PolicyArn = arn })).Tags ?? []);
        Ensure(Py.Equal(afterReject, Array.Empty<object>()), $"expected no tags applied after rejected TagPolicy, got {Py.Repr(afterReject)}");

        // Positive control: a within-limit batch on the same policy succeeds.
        List<Tag> okTags = [new Tag { Key = "env", Value = "test" }, new Tag { Key = "owner", Value = "platform" }];
        await iam.TagPolicyAsync(new TagPolicyRequest { PolicyArn = arn, Tags = okTags });
        var listed = ((await iam.ListPolicyTagsAsync(new ListPolicyTagsRequest { PolicyArn = arn })).Tags ?? []);
        Ensure(
            (listed.Select(t => (t.Key, t.Value)).ToHashSet()).SetEquals(okTags.Select(t => (t.Key, t.Value)).ToHashSet()),
            $"expected tags {Py.Repr(okTags)} to apply, got {Py.Repr(listed)}");
    }

    /// <summary>
    /// The (Error.Code, Error.Message) fn() raises; an unexpected success fails the check.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"real AWS rejects this call, but it SUCCEEDED and returned {Py.Repr(result)}");
}
