// Translated from behavioral/iam/check_list_users_pagination_and_path_filter.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.op-contract-list-users</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListUsersPaginationAndPathFilter
{
    private const string Check = "op-contract-list-users";

    private const string BogusMarkerMessage = "Invalid Marker.";

    /// <summary>
    /// ListUsers: PathPrefix filtering + MaxItems/Marker pagination round-trip, and an invalid Marker
    /// boundary.
    /// </summary>
    [Test]
    [DisplayName("iam.op-contract-list-users")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var prefix = FidelityContext.UniqueName("sim2real-lu");
        var path = $"/{prefix}/";

        List<string> created = [];

        foreach (var i in Enumerable.Range(0, 3))
        {
            var name = FidelityContext.UniqueName($"sim2real-lu-u{i}-");
            await iam.CreateUserAsync(new CreateUserRequest { UserName = name, Path = path, Tags = [new Tag { Key = "sim2real", Value = Check }] });
            created.Add(name);
            ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = name }));
        }

        // Success path: PathPrefix filter returns exactly the users we created under this path.
        var resp = await iam.ListUsersAsync(new ListUsersRequest { PathPrefix = path });
        HashSet<string> foundNames = (resp.Users ?? []).Select(u => u.UserName).ToHashSet();
        Ensure(foundNames.SetEquals(created.ToHashSet()), $"expected {Py.Repr(created)}, got {Py.Repr(foundNames)}");

        foreach (var u in (resp.Users ?? []))
        {
            Ensure(u.Path == path, $"expected path {path}, got {u.Path}");
            Ensure(u.Arn.Contains(u.UserName, StringComparison.Ordinal), $"expected {Py.Repr(u.UserName)} in arn {Py.Repr(u.Arn)}");
        }

        // Pagination: MaxItems=1 must truncate and expose a usable Marker.
        var page1 = await iam.ListUsersAsync(new ListUsersRequest { PathPrefix = path, MaxItems = 1 });
        Ensure((page1.Users ?? []).Count == 1, $"expected exactly 1 user, got {Py.Repr((page1.Users ?? []))}");
        Ensure(page1.IsTruncated!.Value == true, $"expected IsTruncated=True, got {Py.Repr(page1.IsTruncated)}");
        Ensure(page1.Marker is not null, $"expected a Marker key in truncated response, got keys {Py.Repr(page1)}");

        var seen = new HashSet<string> { (page1.Users ?? [])[0].UserName };
        var marker = page1.Marker;
        var isTruncated = true;
        var guard = 0;

        while (isTruncated && guard < 10)
        {
            guard += 1;
            var page = await iam.ListUsersAsync(new ListUsersRequest { PathPrefix = path, MaxItems = 1, Marker = marker });

            foreach (var u in (page.Users ?? []))
            {
                Ensure(!seen.Contains(u.UserName), "pagination returned a duplicate user");
                seen.Add(u.UserName);
            }

            isTruncated = page.IsTruncated!.Value;
            marker = page.Marker;
        }

        Ensure(seen.SetEquals(created.ToHashSet()), $"pagination did not surface all users: {Py.Repr(seen)}");

        // Error boundary: a Marker that was never issued by IAM is rejected, not silently accepted.
        var (code, message) = await ErrorCode(() => iam.ListUsersAsync(new ListUsersRequest { Marker = "not-a-real-continuation-token" }));
        Ensure(code == "ValidationError", $"unexpected error code {code}");
        Ensure(
            message == BogusMarkerMessage,
            $"the bogus Marker must be refused with AWS's exact message {Py.Repr(BogusMarkerMessage)}; got {Py.Repr(message)}");
    }

    /// <summary>
    /// `(code, message)` of a call real AWS refuses; an unexpected success raises.
    /// </summary>
    private static Task<(string Code, string Message)> ErrorCode<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"real AWS refuses this call, but it succeeded and returned {Py.Repr(result)}");
}
