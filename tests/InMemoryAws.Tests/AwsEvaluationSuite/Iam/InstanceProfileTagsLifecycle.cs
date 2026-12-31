// Translated from behavioral/iam/check_instance_profile_tags_lifecycle.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.instance-profile-tags-lifecycle</summary>
[Category("AwsEvaluationSuite")]
public sealed class InstanceProfileTagsLifecycle
{
    /// <summary>
    /// Tagging an instance profile makes tags visible via ListInstanceProfileTags; untagging a single key
    /// removes only that key while an untouched key survives; untagging the remaining key clears the
    /// profile back to no tags.
    /// </summary>
    [Test]
    [DisplayName("iam.instance-profile-tags-lifecycle")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var name = FidelityContext.UniqueName("sim2real-ip-");
        await iam.CreateInstanceProfileAsync(new CreateInstanceProfileRequest { InstanceProfileName = name });
        ctx.OnCleanup(() => iam.DeleteInstanceProfileAsync(new DeleteInstanceProfileRequest { InstanceProfileName = name }));

        // Before tagging, no tags exist.
        var initial = ((await iam.ListInstanceProfileTagsAsync(new ListInstanceProfileTagsRequest { InstanceProfileName = name })).Tags ?? []);
        Ensure(Py.Equal(initial, Array.Empty<object>()), $"expected no tags before TagInstanceProfile, got {Py.Repr(initial)}");

        List<Tag> expected = [new Tag { Key = "env", Value = "test" }, new Tag { Key = "team", Value = "payments" }];
        await RetryUntilVisible(() => iam.TagInstanceProfileAsync(new TagInstanceProfileRequest { InstanceProfileName = name, Tags = expected }));

        var listed = ((await iam.ListInstanceProfileTagsAsync(new ListInstanceProfileTagsRequest { InstanceProfileName = name })).Tags ?? []);
        Ensure(
            (listed.Select(t => (t.Key, t.Value)).ToHashSet()).SetEquals(expected.Select(t => (t.Key, t.Value)).ToHashSet()),
            $"expected tags {Py.Repr(expected)}, got {Py.Repr(listed)}");

        // Untagging one key must remove only that key -- the untouched key survives.
        await iam.UntagInstanceProfileAsync(new UntagInstanceProfileRequest { InstanceProfileName = name, TagKeys = ["env"] });
        var partial = Tagmap(
            ((await iam.ListInstanceProfileTagsAsync(new ListInstanceProfileTagsRequest { InstanceProfileName = name })).Tags ?? []));
        Ensure(!partial.ContainsKey("env"), $"targeted key survived UntagInstanceProfile: {Py.Repr(partial)}");
        Ensure(partial.GetValueOrDefault("team") == "payments", $"untouched key was lost: {Py.Repr(partial)}");

        await iam.UntagInstanceProfileAsync(new UntagInstanceProfileRequest { InstanceProfileName = name, TagKeys = ["team"] });
        var after = ((await iam.ListInstanceProfileTagsAsync(new ListInstanceProfileTagsRequest { InstanceProfileName = name })).Tags ?? []);
        Ensure(Py.Equal(after, Array.Empty<object>()), $"expected tags removed after UntagInstanceProfile, got {Py.Repr(after)}");
    }

    private static Dictionary<string, string> Tagmap(List<Tag> tags)
    {
        return tags.ToDictionary(t => t.Key, t => t.Value);
    }

    private static async Task<T> RetryUntilVisible<T>(Func<Task<T>> fn, double timeoutS = 15.0, double intervalS = 1.0)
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
