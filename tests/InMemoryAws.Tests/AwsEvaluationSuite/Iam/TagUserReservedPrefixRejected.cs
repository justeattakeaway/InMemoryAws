// Translated from behavioral/iam/check_tag_user_reserved_prefix_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.tag-user-reserved-prefix-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class TagUserReservedPrefixRejected
{
    /// <summary>
    /// TagUser rejects a tag key using the AWS-reserved 'aws:' prefix with InvalidInput, applies no tag,
    /// while a normal tag key on the same user succeeds.
    /// </summary>
    [Test]
    [DisplayName("iam.tag-user-reserved-prefix-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var userName = FidelityContext.UniqueName("sim2real-tur-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = userName });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName }));

        List<Tag> badTags = [new Tag { Key = "aws:sim2real-marker", Value = "should-not-apply" }];
        var (code, message) = await Error(() => iam.TagUserAsync(new TagUserRequest { UserName = userName, Tags = badTags }));
        Ensure(code == "InvalidInput", $"expected InvalidInput, got {Py.Repr(code)}");
        var expected = "Tag keys beginning with aws: are reserved for system use.";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");

        var afterReject = ((await iam.ListUserTagsAsync(new ListUserTagsRequest { UserName = userName })).Tags ?? []);
        Ensure(Py.Equal(afterReject, Array.Empty<object>()), $"expected no tags applied after a rejected TagUser, got {Py.Repr(afterReject)}");

        List<Tag> goodTags = [new Tag { Key = "team", Value = "payments" }];
        await iam.TagUserAsync(new TagUserRequest { UserName = userName, Tags = goodTags });
        var listed = ((await iam.ListUserTagsAsync(new ListUserTagsRequest { UserName = userName })).Tags ?? []);
        Ensure(
            (listed.Select(t => (t.Key, t.Value)).ToHashSet()).SetEquals(goodTags.Select(t => (t.Key, t.Value)).ToHashSet()),
            $"expected tag {Py.Repr(goodTags)} to apply, got {Py.Repr(listed)}");
    }

    /// <summary>
    /// (Error.Code, Error.Message) of the ClientError fn() raises; an unexpected success fails.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"real AWS rejects a tag key with the 'aws:' prefix, but it succeeded: {Py.Repr(result)}");
}
