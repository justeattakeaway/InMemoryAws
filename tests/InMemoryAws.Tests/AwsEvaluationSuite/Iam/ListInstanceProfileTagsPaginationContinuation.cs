// Translated from behavioral/iam/check_list_instance_profile_tags_pagination_continuation.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.list-instance-profile-tags-pagination-continuation</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListInstanceProfileTagsPaginationContinuation
{
    /// <summary>
    /// ListInstanceProfileTags with MaxItems=1 pages every tag exactly once via Marker, and
    /// UntagInstanceProfile drops only the untagged key from a later page read.
    /// </summary>
    [Test]
    [DisplayName("iam.list-instance-profile-tags-pagination-continuation")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var profile = FidelityContext.UniqueName("sim2real-behav-ip-");
        await iam.CreateInstanceProfileAsync(new CreateInstanceProfileRequest { InstanceProfileName = profile });
        ctx.OnCleanup(() => iam.DeleteInstanceProfileAsync(new DeleteInstanceProfileRequest { InstanceProfileName = profile }));

        var tagSet = Enumerable.Range(0, 3).ToDictionary(i => $"sim2real-k{i}-{profile}", i => $"v{i}");
        await iam.TagInstanceProfileAsync(new TagInstanceProfileRequest
        {
            InstanceProfileName = profile,
            Tags = (tagSet.Select(x => (x.Key, x.Value))).Select(pair => new Tag { Key = pair.Item1, Value = pair.Item2 }).ToList(),
        });

        var firstPage = await iam.ListInstanceProfileTagsAsync(new ListInstanceProfileTagsRequest { InstanceProfileName = profile, MaxItems = 1 });
        Ensure((firstPage.Tags ?? []).Count == 1, $"expected 1 tag with MaxItems=1, got {Py.Repr((firstPage.Tags ?? []))}");
        Ensure(firstPage.IsTruncated!.Value == true, $"expected IsTruncated=True with 3 tags and MaxItems=1, got {Py.Repr(firstPage.IsTruncated)}");
        Ensure(
            firstPage.Marker is not null && !string.IsNullOrEmpty(firstPage.Marker),
            $"expected a non-empty Marker on a truncated page, got {Py.Repr(firstPage.Marker)}");

        var collected = (firstPage.Tags ?? []).ToList();
        var marker = firstPage.Marker;

        var completed = true;
        foreach (var _ in Enumerable.Range(0, tagSet.Count + 2))
        {
            var page = await iam.ListInstanceProfileTagsAsync(new ListInstanceProfileTagsRequest
            {
                InstanceProfileName = profile,
                MaxItems = 1,
                Marker = marker,
            });
            collected.AddRange((page.Tags ?? []));

            if (page.IsTruncated != true)
            {
                completed = false;
                break;
            }

            marker = page.Marker;
        }

        if (completed)
        {
            throw Fail("pagination did not terminate within the expected number of pages");
        }

        var collectedMap = collected.ToDictionary(t => t.Key, t => t.Value);
        Ensure(Py.Equal(collectedMap, tagSet), $"expected {Py.Repr(tagSet)} paged in full, got {Py.Repr(collectedMap)}");
        Ensure(collected.Count == tagSet.Count, "pagination returned a duplicate tag entry");

        var removedKey = tagSet.Keys.First();
        await iam.UntagInstanceProfileAsync(new UntagInstanceProfileRequest { InstanceProfileName = profile, TagKeys = [removedKey] });
        var remaining = ((await iam.ListInstanceProfileTagsAsync(new ListInstanceProfileTagsRequest { InstanceProfileName = profile })).Tags ?? []);
        var remainingMap = remaining.ToDictionary(t => t.Key, t => t.Value);
        Dictionary<string, string> expectedRemaining = (tagSet.Select(x => (x.Key, x.Value))).Where(pair => pair.Item1 != removedKey).ToDictionary(pair => pair.Item1, pair => pair.Item2);
        Ensure(
            Py.Equal(remainingMap, expectedRemaining),
            $"expected {Py.Repr(expectedRemaining)} after UntagInstanceProfile, got {Py.Repr(remainingMap)}");
    }
}
