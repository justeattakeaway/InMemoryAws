// Translated from behavioral/iam/check_untag_instance_profile.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.untag-instance-profile</summary>
[Category("AwsEvaluationSuite")]
public sealed class UntagInstanceProfile
{
    /// <summary>
    /// UntagInstanceProfile removes ONLY the named keys -- a second, untouched tag survives the call -- and
    /// a subsequent removal of the remaining key clears it entirely; untagging a nonexistent
    /// InstanceProfileName is rejected NoSuchEntity.
    /// </summary>
    [Test]
    [DisplayName("iam.untag-instance-profile")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var name = FidelityContext.UniqueName("ip-untag-");
        await iam.CreateInstanceProfileAsync(new CreateInstanceProfileRequest { InstanceProfileName = name });
        ctx.OnCleanup(() => iam.DeleteInstanceProfileAsync(new DeleteInstanceProfileRequest { InstanceProfileName = name }));
        await iam.TagInstanceProfileAsync(new TagInstanceProfileRequest
        {
            InstanceProfileName = name,
            Tags = [new Tag { Key = "sim2real-keep", Value = "v1" }, new Tag { Key = "sim2real-drop", Value = "v2" }],
        });

        await iam.UntagInstanceProfileAsync(new UntagInstanceProfileRequest { InstanceProfileName = name, TagKeys = ["sim2real-drop"] });
        var tags = ((await iam.ListInstanceProfileTagsAsync(new ListInstanceProfileTagsRequest { InstanceProfileName = name })).Tags ?? []);
        Ensure(tags.Any(x => Py.Equal(x, new Tag { Key = "sim2real-keep", Value = "v1" })), $"untouched tag lost: {Py.Repr(tags)}");
        Ensure(!(tags.Any(t => t.Key == "sim2real-drop")), $"targeted tag survived: {Py.Repr(tags)}");

        await iam.UntagInstanceProfileAsync(new UntagInstanceProfileRequest { InstanceProfileName = name, TagKeys = ["sim2real-keep"] });
        var tagsAfter = ((await iam.ListInstanceProfileTagsAsync(new ListInstanceProfileTagsRequest { InstanceProfileName = name })).Tags ?? []);
        Ensure(Py.Equal(tagsAfter, Array.Empty<object>()), $"expected no tags remaining, got {Py.Repr(tagsAfter)}");

        var missing = FidelityContext.UniqueName("missing-");
        var (code, message) = await Error(() => iam.UntagInstanceProfileAsync(new UntagInstanceProfileRequest
        {
            InstanceProfileName = missing,
            TagKeys = ["k"],
        }));
        Ensure(code == "NoSuchEntity", $"expected NoSuchEntity for a nonexistent InstanceProfileName, got {code}");
        var expected = $"Instance Profile {missing} cannot be found.";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");
    }

    /// <summary>
    /// Call fn(); return the botocore (Code, Message) of the ClientError it raises. An unexpected SUCCESS
    /// raises, because an emulator ACCEPTING input real AWS refuses is the strongest signal available.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected NoSuchEntity, but the call SUCCEEDED and returned {Py.Repr(result)}");
}
