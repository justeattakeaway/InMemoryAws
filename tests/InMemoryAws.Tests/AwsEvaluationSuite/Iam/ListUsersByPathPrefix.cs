// Translated from behavioral/iam/check_list_users_by_path_prefix.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.list-users-by-path-prefix</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListUsersByPathPrefix
{
    /// <summary>
    /// ListUsers with PathPrefix filters to users under that path.
    /// </summary>
    [Test]
    [DisplayName("iam.list-users-by-path-prefix")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var path = "/sim2real/userpath/";
        var name1 = FidelityContext.UniqueName("sim2real-behav-user-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = name1, Path = path });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = name1 }));
        var name2 = FidelityContext.UniqueName("sim2real-behav-user-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = name2, Path = "/" });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = name2 }));
        var resp = await iam.ListUsersAsync(new ListUsersRequest { PathPrefix = path });
        Dictionary<string, User> matches = (resp.Users ?? []).ToDictionary(u => u.UserName, u => u);
        Ensure(
            matches.ContainsKey(name1),
            $"expected {Py.Repr(name1)} under {Py.Repr(path)}, got {Py.Repr(matches.Keys.Order(StringComparer.Ordinal).ToList())}");
        Ensure(matches[name1].Path == path, $"expected Path {Py.Repr(path)}, got {Py.Repr(matches[name1].Path)}");
        Ensure(
            !matches.ContainsKey(name2),
            $"PathPrefix={Py.Repr(path)} leaked {Py.Repr(name2)} (Path=/), got {Py.Repr(matches.Keys.Order(StringComparer.Ordinal).ToList())}");
    }
}
