// Translated from behavioral/iam/check_list_user_tags_max_items_one_marker_walk.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.RegularExpressions;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.list-user-tags-max-items-one-marker-walk</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListUserTagsMaxItemsOneMarkerWalk
{
    private const string Check = "list-user-tags-max-items-one-marker-walk";

    private static readonly Regex UserArn = new Regex(@"^arn:aws[\w-]*:iam::\d{12}:user/.+$", RegexOptions.CultureInvariant);

    /// <summary>
    /// ListUserTags at MaxItems=1 over a user holding two tags returns one tag per page, a Marker that
    /// resumes the listing, and a last page without one: each tag once, both tags in all.
    /// </summary>
    [Test]
    [DisplayName("iam.list-user-tags-max-items-one-marker-walk")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var user = FidelityContext.UniqueName("sim2real-utagpg-");
        var wanted = new Dictionary<string, string> { ["sim2real"] = Check, ["tier"] = "pager" };

        var created = (await iam.CreateUserAsync(new CreateUserRequest
        {
            UserName = user,
            Tags = (wanted.Select(x => (x.Key, x.Value))).Select(pair => new Tag { Key = pair.Item1, Value = pair.Item2 }).ToList(),
        })).User;
        ctx.OnCleanup(DropUser(iam, user));
        Ensure(Py.MatchStart(UserArn, created.Arn).Success, $"CreateUser returned an Arn of unexpected shape: {Py.Repr(created.Arn)}");

        var deadline = FidelityTime.Monotonic() + WaitBudget(ctx);

        while (true)
        {
            var full = ((await iam.ListUserTagsAsync(new ListUserTagsRequest { UserName = user })).Tags ?? []).ToDictionary(t => t.Key, t => t.Value);

            if (Py.Equal(full, wanted))
            {
                break;
            }

            if (FidelityTime.Monotonic() > deadline)
            {
                throw Fail($"an unpaged ListUserTags never showed {Py.Repr(wanted)}; last read {Py.Repr(full)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }

        var first = await iam.ListUserTagsAsync(new ListUserTagsRequest { UserName = user, MaxItems = 1 });
        Ensure((first.Tags ?? []).Count == 1, $"a truncated MaxItems=1 page returned {(first.Tags ?? []).Count} tags: {Py.Repr((first.Tags ?? []))}");
        Ensure(first.IsTruncated!.Value == true, $"first page of two tags was not truncated: {Py.Repr(first)}");
        Ensure(!string.IsNullOrEmpty(first.Marker), $"a truncated first page carried no Marker: {Py.Repr(first)}");

        List<(string, string)> seen = (first.Tags ?? []).Select(t => (t.Key, t.Value)).ToList();
        var marker = first.Marker;
        var pages = 1;

        while (true)
        {
            var page = await iam.ListUserTagsAsync(new ListUserTagsRequest { UserName = user, MaxItems = 1, Marker = marker });
            pages += 1;
            var held = (page.Tags ?? []).Count;

            if (page.IsTruncated == true)
            {
                Ensure(held == 1, $"truncated page {pages} returned {held} tags at MaxItems=1");
            }
            else
            {
                Ensure(held <= 1, $"last page {pages} returned {held} tags at MaxItems=1");
            }

            seen.AddRange((page.Tags ?? []).Select(t => (t.Key, t.Value)));

            if (page.IsTruncated != true)
            {
                Ensure(page.Marker is null, $"the last page still carried a Marker: {Py.Repr(page)}");
                break;
            }

            Ensure(!string.IsNullOrEmpty(page.Marker), $"truncated page {pages} carried no Marker: {Py.Repr(page)}");
            marker = page.Marker;
            Ensure(pages < 6, $"two tags at MaxItems=1 still truncated after {pages} pages: {Py.Repr(seen)}");
        }

        var keys = seen.Select(pair => pair.Item1).ToList();
        Ensure(keys.Count == keys.ToHashSet().Count, $"a tag appeared on more than one page: {Py.Repr(keys)}");
        Ensure(
            Py.Equal(seen.ToDictionary(pair => pair.Item1, pair => pair.Item2), wanted),
            $"the pages together held {Py.Repr(seen.ToDictionary(pair => pair.Item1, pair => pair.Item2))}, expected {Py.Repr(wanted)}");
    }

    private static Func<Task> DropUser(AmazonIdentityManagementServiceClient iam, string name)
    {
        async Task Undo()
        {
            try
            {
                await iam.DeleteUserAsync(new DeleteUserRequest { UserName = name });
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "NoSuchEntity")
                {
                    throw;
                }
            }
        }

        return Undo;
    }

    private static double WaitBudget(FidelityContext ctx)
    {
        double? left = ctx.TimeLeftSeconds;
        return left is null ? 60.0 : Math.Max(10.0, Math.Min(90.0, left!.Value - 30.0));
    }
}
