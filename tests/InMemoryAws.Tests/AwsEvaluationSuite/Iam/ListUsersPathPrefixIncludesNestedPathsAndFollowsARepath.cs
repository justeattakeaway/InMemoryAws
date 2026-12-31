// Translated from behavioral/iam/check_list_users_path_prefix_includes_nested_paths_and_follows_a_repath.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.list-users-path-prefix-includes-nested-paths-and-follows-a-repath</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListUsersPathPrefixIncludesNestedPathsAndFollowsARepath
{
    private const string Check = "list-users-path-prefix-includes-nested-paths-and-follows-a-repath";

    /// <summary>
    /// ListUsers PathPrefix matches the whole subtree, nested paths included, and UpdateUser NewPath moves
    /// a user out of every old-prefix listing into the new one, so path-scoped inventories stay exact.
    /// </summary>
    [Test]
    [DisplayName("iam.list-users-path-prefix-includes-nested-paths-and-follows-a-repath")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var baseValue = "/" + FidelityContext.UniqueName("sim2real-lupath-") + "/";
        var nested = baseValue + "team/";
        var elsewhere = "/" + FidelityContext.UniqueName("sim2real-lupath-moved-") + "/";
        var top = await User(ctx, iam, baseValue);
        var deep = await User(ctx, iam, nested);

        Ensure(
            (await Names(iam, baseValue)).SetEquals([top, deep]),
            $"PathPrefix {Py.Repr(baseValue)} must list the user at it and the one nested under it; got {Py.Repr((await Names(
                iam,
                baseValue)).Order(StringComparer.Ordinal).ToList())}");
        Ensure(
            (await Names(iam, nested)).SetEquals([deep]),
            $"PathPrefix {Py.Repr(nested)} must list only the nested user; got {Py.Repr((await Names(
                iam,
                nested)).Order(StringComparer.Ordinal).ToList())}");

        await iam.UpdateUserAsync(new UpdateUserRequest { UserName = deep, NewPath = elsewhere });
        var moved = await Poll(() => Names(iam, elsewhere), s => s.SetEquals([deep]), $"the repathed user listing under {Py.Repr(elsewhere)}");
        Ensure(
            moved.SetEquals([deep]),
            $"only the repathed user may list under {Py.Repr(elsewhere)}; got {Py.Repr(moved.Order(StringComparer.Ordinal).ToList())}");
        Ensure(
            (await Names(iam, nested)).SetEquals([]),
            $"the repathed user must leave {Py.Repr(nested)}; got {Py.Repr((await Names(iam, nested)).Order(StringComparer.Ordinal).ToList())}");
        Ensure(
            (await Names(iam, baseValue)).SetEquals([top]),
            $"after the repath {Py.Repr(baseValue)} must list only the user that stayed; got {Py.Repr((await Names(
                iam,
                baseValue)).Order(StringComparer.Ordinal).ToList())}");
        var path = (await iam.GetUserAsync(new GetUserRequest { UserName = deep })).User.Path;
        Ensure(path == elsewhere, $"GetUser must report the new path {Py.Repr(elsewhere)}; got {Py.Repr(path)}");
    }

    /// <summary>
    /// Every user name ListUsers(PathPrefix=prefix) reports, across all pages.
    /// </summary>
    private static async Task<HashSet<string>> Names(AmazonIdentityManagementServiceClient iam, string prefix)
    {
        var outValue = new HashSet<string>();

        await foreach (var page in iam.Paginators.ListUsers(new ListUsersRequest { PathPrefix = prefix }).Responses)
        {
            outValue.UnionWith((page.Users ?? []).Select(u => u.UserName).ToHashSet());
        }

        return outValue;
    }

    /// <summary>
    /// Bounded poll for IAM propagation; RAISES on timeout, never returns its last value.
    /// </summary>
    private static async Task<T> Poll<T>(Func<Task<T>> probe, Func<T, bool> predicate, string description, double timeoutS = 60.0, double intervalS = 2.0)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        T last = default!;

        while (FidelityTime.Monotonic() < deadline)
        {
            last = await probe();

            if (predicate(last))
            {
                return last;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
        }

        throw Fail($"{description} not met within {timeoutS}s; last {Py.Repr(last)}");
    }

    /// <summary>
    /// A tagged user under path, deleted at cleanup.
    /// </summary>
    private static async Task<string> User(FidelityContext ctx, AmazonIdentityManagementServiceClient iam, string path)
    {
        var name = FidelityContext.UniqueName("sim2real-lupath-u-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = name, Path = path, Tags = [new Tag { Key = "sim2real", Value = Check }] });
        ctx.OnCleanup(Teardown(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = name }), "NoSuchEntity"));
        return name;
    }
}
