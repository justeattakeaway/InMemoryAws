// Translated from behavioral/iam/check_untag_user.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.untag-user</summary>
[Category("AwsEvaluationSuite")]
public sealed class UntagUser
{
    /// <summary>
    /// UntagUser removes a specific tag key from a user.
    /// </summary>
    [Test]
    [DisplayName("iam.untag-user")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var user = FidelityContext.UniqueName("sim2real-behav-user-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = user, Path = "/" });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = user }));
        await iam.TagUserAsync(new TagUserRequest
        {
            UserName = user,
            Tags = [new Tag { Key = "keep", Value = "yes" }, new Tag { Key = "remove", Value = "no" }],
        });
        await iam.UntagUserAsync(new UntagUserRequest { UserName = user, TagKeys = ["remove"] });
        var resp = await iam.ListUserTagsAsync(new ListUserTagsRequest { UserName = user });
        List<string> tagKeys = (resp.Tags ?? []).Select(t => t.Key).ToList();
        Ensure(tagKeys.Contains("keep"), $"expected 'keep' to survive untag, got tag keys {Py.Repr(tagKeys)}");
        Ensure(!tagKeys.Contains("remove"), $"expected 'remove' to be gone after untag, got tag keys {Py.Repr(tagKeys)}");
    }
}
