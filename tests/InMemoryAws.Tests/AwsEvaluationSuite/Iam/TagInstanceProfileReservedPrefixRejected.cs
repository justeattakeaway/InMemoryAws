// Translated from behavioral/iam/check_tag_instance_profile_reserved_prefix_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.tag-instance-profile-reserved-prefix-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class TagInstanceProfileReservedPrefixRejected
{
    /// <summary>
    /// TagInstanceProfile rejects a tag key using the AWS-reserved 'aws:' prefix with an InvalidInput error
    /// code, applies no tag, while a normal tag key on the same profile succeeds (positive control).
    /// </summary>
    [Test]
    [DisplayName("iam.tag-instance-profile-reserved-prefix-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var name = FidelityContext.UniqueName("sim2real-ip-reserved-");
        await iam.CreateInstanceProfileAsync(new CreateInstanceProfileRequest { InstanceProfileName = name });
        ctx.OnCleanup(() => iam.DeleteInstanceProfileAsync(new DeleteInstanceProfileRequest { InstanceProfileName = name }));

        // Break the precondition: tag key uses the reserved "aws:" prefix.
        List<Tag> badTags = [new Tag { Key = "aws:reserved-marker", Value = "should-not-apply" }];
        var (code, message) = await Error(() => iam.TagInstanceProfileAsync(new TagInstanceProfileRequest
        {
            InstanceProfileName = name,
            Tags = badTags,
        }));
        Ensure(code == "InvalidInput", $"expected InvalidInput, got {code}");
        var expected = "Tag keys beginning with aws: are reserved for system use.";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");

        // Effect absent: the reserved-prefix tag was not applied.
        var afterReject = ((await iam.ListInstanceProfileTagsAsync(new ListInstanceProfileTagsRequest { InstanceProfileName = name })).Tags ?? []);
        Ensure(
            Py.Equal(afterReject, Array.Empty<object>()),
            $"expected no tags applied after rejected TagInstanceProfile, got {Py.Repr(afterReject)}");

        // Positive control: a normal tag key on the same profile succeeds.
        List<Tag> goodTags = [new Tag { Key = "env", Value = "test" }];
        await iam.TagInstanceProfileAsync(new TagInstanceProfileRequest { InstanceProfileName = name, Tags = goodTags });
        var listed = ((await iam.ListInstanceProfileTagsAsync(new ListInstanceProfileTagsRequest { InstanceProfileName = name })).Tags ?? []);
        Ensure(
            (listed.Select(t => (t.Key, t.Value)).ToHashSet()).SetEquals(goodTags.Select(t => (t.Key, t.Value)).ToHashSet()),
            $"expected tag {Py.Repr(goodTags)} to apply, got {Py.Repr(listed)}");
    }

    /// <summary>
    /// Call fn(); return the (code, message) of the ClientError it raises. An unexpected SUCCESS raises,
    /// because an emulator ACCEPTING input real AWS refuses is the strongest signal available.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"real AWS rejects a tag key with the 'aws:' prefix, but it SUCCEEDED and returned {Py.Repr(result)}");
}
