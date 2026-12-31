// Translated from behavioral/iam/check_concurrent_instance_profile_tag_update_conflict.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.concurrent-instance-profile-tag-update-conflict</summary>
[Category("AwsEvaluationSuite")]
public sealed class ConcurrentInstanceProfileTagUpdateConflict
{
    private const int RacerCount = 10;

    /// <summary>
    /// Racing TagInstanceProfile calls with distinct keys either succeed or fail with
    /// ConcurrentModification, and the final tag set holds every tag reported as successful.
    /// </summary>
    [Test]
    [DisplayName("iam.concurrent-instance-profile-tag-update-conflict")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var profileName = FidelityContext.UniqueName("sim2real-behav-ip-");
        await iam.CreateInstanceProfileAsync(new CreateInstanceProfileRequest { InstanceProfileName = profileName });
        ctx.OnCleanup(() => iam.DeleteInstanceProfileAsync(new DeleteInstanceProfileRequest { InstanceProfileName = profileName }));

        var racerTags = Enumerable.Range(0, RacerCount).Select(i => new Tag { Key = $"racer-{i}", Value = $"value-{i}" }).ToList();

        async Task<Tag> Racer(Tag tag)
        {
            await iam.TagInstanceProfileAsync(new TagInstanceProfileRequest { InstanceProfileName = profileName, Tags = [tag] });
            return tag;
        }

        List<(string Status, Tag? Tag, string? Code)> results;
        using (ctx.Concurrently())
        {
            results = [.. await Task.WhenAll(racerTags.Select(tag => FidelityTime.Run(() => Outcome(() => Racer(tag)))))];
        }

        var successes = results.Where(r => r.Status == "ok").ToList();
        var failures = results.Where(r => r.Status == "error").ToList();

        Ensure(successes.Count >= 1, $"expected at least one successful tag write, got results={Py.Repr(results)}");

        foreach (var (_, _, code) in failures)
        {
            Ensure(code == "ConcurrentModification", $"expected only ConcurrentModification on losers, got {Py.Repr(code)} in {Py.Repr(results)}");
        }

        var finalTags = await WaitForTagCount(ctx, profileName, successes.Count);
        var finalByKey = finalTags.ToDictionary(t => t.Key, t => t.Value);

        foreach (var (_, tag, _) in successes)
        {
            Ensure(
                finalByKey.GetValueOrDefault(tag!.Key) == tag.Value,
                $"tag {Py.Repr(tag)} reported successful but missing/wrong in final state {Py.Repr(finalByKey)}");
        }
    }

    private static async Task<(string Status, Tag? Tag, string? Code)> Outcome(Func<Task<Tag>> racer)
    {
        try
        {
            return ("ok", await racer(), null);
        }
        catch (AmazonServiceException e)
        {
            return ("error", null, e.ErrorCode);
        }
    }

    private static async Task<List<Tag>> WaitForTagCount(FidelityContext ctx, string profileName, int expectedCount, double timeoutS = 20.0)
    {
        var iam = ctx.Iam;
        var deadline = FidelityTime.Monotonic() + timeoutS;
        List<Tag> tags = [];

        while (FidelityTime.Monotonic() < deadline)
        {
            tags = ((await iam.ListInstanceProfileTagsAsync(new ListInstanceProfileTagsRequest { InstanceProfileName = profileName })).Tags ?? []);

            if (tags.Count >= expectedCount)
            {
                return tags;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(0.5));
        }

        throw Fail($"expected {expectedCount} tags on {profileName} within {timeoutS}s, got {tags.Count}: {Py.Repr(tags)}");
    }
}
