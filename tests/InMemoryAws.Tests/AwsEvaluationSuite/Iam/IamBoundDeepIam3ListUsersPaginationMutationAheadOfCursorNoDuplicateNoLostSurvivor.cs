// Translated from behavioral/iam/check_iam_bound_deep_iam_3_list_users_pagination_mutation_ahead_of_cursor_no_duplicate_no_lost_survivor.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.iam-bound-deep-iam-3-list-users-pagination-mutation-ahead-of-cursor-no-duplicate-no-lost-survivor</summary>
[Category("AwsEvaluationSuite")]
public sealed class IamBoundDeepIam3ListUsersPaginationMutationAheadOfCursorNoDuplicateNoLostSurvivor
{
    private const int SeedUsers = 24;
    private const int Page = 5;

    /// <summary>
    /// ListUsers Marker pagination with a delete and a create AHEAD of the cursor mid-walk: no duplicate
    /// UserId, the deleted user is not returned, and every surviving user appears once.
    /// </summary>
    [Test]
    [DisplayName("iam.iam-bound-deep-iam-3-list-users-pagination-mutation-ahead-of-cursor-no-duplicate-no-lost-survivor")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var baseValue = FidelityContext.UniqueName("sim2real-pgm-");
        var path = $"/{baseValue}/";

        // UserName -> UserId
        var created = new Dictionary<string, string>();

        foreach (var i in Enumerable.Range(0, SeedUsers))
        {
            var name = $"{baseValue}-{i:D2}";
            var user = (await iam.CreateUserAsync(new CreateUserRequest { UserName = name, Path = path })).User;
            ctx.OnCleanup(() => Ignore(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = name }), "NoSuchEntity"));
            created[name] = user.UserId;
        }

        // IAM listings are eventually consistent: wait until a full walk sees every seed user.
        var seen = await WalkUntil(ctx, iam, path, ids => created.Values.ToHashSet().IsSubsetOf(ids));
        List<string> missing = ((created.Select(x => (x.Key, x.Value))).Where(pair => !seen.Contains(pair.Item2)).Select(pair => pair.Item1)).Order(StringComparer.Ordinal).ToList();
        Ensure(missing.Count == 0, $"seed users never became visible under {Py.Repr(path)}: {Py.Repr(missing)}");

        List<List<User>> pages = [];
        var first = await iam.ListUsersAsync(new ListUsersRequest { PathPrefix = path, MaxItems = Page });
        pages.Add((first.Users ?? []));
        Ensure(first.IsTruncated == true, $"page 1 of {SeedUsers} users not truncated: {Py.Repr(first.IsTruncated)}");
        var marker = first.Marker;
        Ensure(!string.IsNullOrEmpty(marker), $"truncated page 1 carried no Marker: keys {Py.Repr(first)}");
        HashSet<string> page1Ids = (first.Users ?? []).Select(u => u.UserId).ToHashSet();
        Ensure(page1Ids.Count > 0, "page 1 returned no users");

        // IAM's Marker is positional: mutating BEHIND the cursor skips or repeats users, so mutate ahead.
        List<string> unreturned = ((created.Select(x => (x.Key, x.Value))).Where(pair => !page1Ids.Contains(pair.Item2)).Select(pair => pair.Item1)).Order(StringComparer.Ordinal).ToList();
        var victimName = unreturned[unreturned.Count / 2];
        var victimId = created[victimName];
        await iam.DeleteUserAsync(new DeleteUserRequest { UserName = victimName });
        var lateName = $"{baseValue}-zz-late";
        var late = (await iam.CreateUserAsync(new CreateUserRequest { UserName = lateName, Path = path })).User;
        ctx.OnCleanup(() => Ignore(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = lateName }), "NoSuchEntity"));
        created[lateName] = late.UserId;
        await WalkUntil(ctx, iam, path, ids => ids.Contains(late.UserId) && !ids.Contains(victimId));

        // Resume the original walk on page 1's Marker.
        var completed = true;
        foreach (var _ in Enumerable.Range(0, 50))
        {
            var resp = await iam.ListUsersAsync(new ListUsersRequest { PathPrefix = path, MaxItems = Page, Marker = marker });
            pages.Add((resp.Users ?? []));

            if (resp.IsTruncated != true)
            {
                completed = false;
                break;
            }

            marker = resp.Marker;
            Ensure(!string.IsNullOrEmpty(marker), $"page {pages.Count} truncated without a Marker");
        }

        if (completed)
        {
            throw Fail("pagination did not terminate within 50 pages");
        }

        var where = new Dictionary<string, List<int>>();

        foreach (var (idx, page) in (pages.Select((x, i) => (i + 1, x))))
        {
            Ensure(page.Count <= Page, $"page {idx} returned {Py.Repr(page.Count)} users, above MaxItems={Page}");

            foreach (var u in page)
            {
                Ensure(u.Path == path, $"user {Py.Repr(u.UserName)} with Path {Py.Repr(u.Path)} leaked into the {Py.Repr(path)} walk");
                if (!where.TryGetValue(u.UserId, out var on))
                {
                    where[u.UserId] = on = [];
                }

                on.Add(idx);
            }
        }

        var dupes = where.Where(x => x.Value.Count > 1).ToDictionary(x => x.Key, x => x.Value);
        Ensure(dupes.Count == 0, $"UserIds returned on more than one page: {Py.Repr(dupes)}");
        Ensure(
            !where.ContainsKey(victimId),
            $"deleted user {Py.Repr(victimName)} was still returned on pages {Py.Repr(where.GetValueOrDefault(victimId))}");

        var survivors = created.Where(x => x.Value != victimId).ToDictionary(x => x.Key, x => x.Value);
        var lost = survivors.Where(x => !where.ContainsKey(x.Value)).Select(x => x.Key).Order(StringComparer.Ordinal).ToList();
        Ensure(lost.Count == 0, $"surviving users never returned by the mutated walk: {Py.Repr(lost)}");
    }

    private static async Task<List<User>> FullWalk(AmazonIdentityManagementServiceClient iam, string path)
    {
        List<User> users = [];

        await foreach (var page in iam.Paginators.ListUsers(new ListUsersRequest { PathPrefix = path }).Responses)
        {
            users.AddRange((page.Users ?? []));
        }

        return users;
    }

    /// <summary>
    /// Full-walk UserIds every 1 s until done(ids) holds or total_s (capped by the run) passes.
    /// </summary>
    private static async Task<HashSet<string>> WalkUntil(FidelityContext ctx, AmazonIdentityManagementServiceClient iam, string path, Func<HashSet<string>, bool> done, double totalS = 60.0)
    {
        double? left = ctx.TimeLeftSeconds;
        var deadline = FidelityTime.Monotonic() + (left is null ? totalS : Math.Min(totalS, Math.Max(left!.Value - 5.0, 0.0)));

        while (true)
        {
            HashSet<string> ids = (await FullWalk(iam, path)).Select(u => u.UserId).ToHashSet();

            if (done(ids) || FidelityTime.Monotonic() >= deadline)
            {
                return ids;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }
    }
}
