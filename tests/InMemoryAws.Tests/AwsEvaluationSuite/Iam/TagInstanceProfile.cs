// Translated from behavioral/iam/check_tag_instance_profile.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.tag-instance-profile</summary>
[Category("AwsEvaluationSuite")]
public sealed class TagInstanceProfile
{
    /// <summary>
    /// TagInstanceProfile persists tags that GetInstanceProfile / ListInstanceProfileTags then reflect
    /// exactly (not a fixed/empty stand-in); tagging a nonexistent InstanceProfileName is rejected
    /// NoSuchEntity.
    /// </summary>
    [Test]
    [DisplayName("iam.tag-instance-profile")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var name = FidelityContext.UniqueName("ip-tag-");
        await iam.CreateInstanceProfileAsync(new CreateInstanceProfileRequest { InstanceProfileName = name });
        ctx.OnCleanup(() => iam.DeleteInstanceProfileAsync(new DeleteInstanceProfileRequest { InstanceProfileName = name }));

        await iam.TagInstanceProfileAsync(new TagInstanceProfileRequest
        {
            InstanceProfileName = name,
            Tags = [new Tag { Key = "sim2real-k", Value = "v1" }],
        });
        ctx.OnCleanup(() => iam.UntagInstanceProfileAsync(new UntagInstanceProfileRequest { InstanceProfileName = name, TagKeys = ["sim2real-k"] }));

        var tags = ((await iam.ListInstanceProfileTagsAsync(new ListInstanceProfileTagsRequest { InstanceProfileName = name })).Tags ?? []);
        Ensure(tags.Any(x => Py.Equal(x, new Tag { Key = "sim2real-k", Value = "v1" })), $"tag missing: {Py.Repr(tags)}");
        var profileTags = ((await iam.GetInstanceProfileAsync(new GetInstanceProfileRequest { InstanceProfileName = name })).InstanceProfile.Tags ?? []);
        Ensure(
            profileTags.Any(x => Py.Equal(x, new Tag { Key = "sim2real-k", Value = "v1" })),
            $"GetInstanceProfile omitted the tag: {Py.Repr(profileTags)}");

        var missing = FidelityContext.UniqueName("missing-");
        var (code, message) = await Error(() => iam.TagInstanceProfileAsync(new TagInstanceProfileRequest
        {
            InstanceProfileName = missing,
            Tags = [new Tag { Key = "k", Value = "v" }],
        }));
        Ensure(code == "NoSuchEntity", $"expected NoSuchEntity for a nonexistent InstanceProfileName, got {code}");
        var expected = $"Instance Profile {missing} cannot be found.";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");
    }

    /// <summary>
    /// Call fn(); return the (code, message) of the ClientError it raises. An unexpected SUCCESS raises.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"real AWS rejects this call, but it SUCCEEDED and returned {Py.Repr(result)}");
}
