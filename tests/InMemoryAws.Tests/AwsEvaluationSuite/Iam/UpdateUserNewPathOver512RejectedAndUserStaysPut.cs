// Translated from behavioral/iam/check_update_user_new_path_over_512_rejected_and_user_stays_put.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.update-user-new-path-over-512-rejected-and-user-stays-put</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateUserNewPathOver512RejectedAndUserStaysPut
{
    private const string Check = "update-user-new-path-over-512-rejected-and-user-stays-put";

    private const int PathMax = 512;

    /// <summary>
    /// UpdateUser refuses a 513-character NewPath with a length ValidationError and leaves the user's path
    /// and ARN as they were; a 512-character NewPath moves the user, ARN and listing. Reference:
    /// https://docs.aws.amazon.com/IAM/latest/UserGuide/reference_iam-quotas.html Reference:
    /// https://docs.aws.amazon.com/IAM/latest/APIReference/API_UpdateUser.html
    /// </summary>
    [Test]
    [DisplayName("iam.update-user-new-path-over-512-rejected-and-user-stays-put")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var user = FidelityContext.UniqueName("sim2real-behav-repath-");
        var startPath = $"/{user}/start/";

        var created = (await iam.CreateUserAsync(new CreateUserRequest
        {
            UserName = user,
            Path = startPath,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        })).User;
        ctx.OnCleanup(Teardown(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = user }), "NoSuchEntity"));
        var startArn = $"arn:aws:iam::{ctx.Account}:user{startPath}{user}";
        Ensure(created.Arn == startArn, $"CreateUser returned ARN {Py.Repr(created.Arn)}");

        var tooLong = PathOfLength($"{user}-moved", PathMax + 1);
        var (code, message) = await Refusal(() => iam.UpdateUserAsync(new UpdateUserRequest { UserName = user, NewPath = tooLong }));
        Ensure(code == "ValidationError", $"a {tooLong.Length}-character NewPath answered {Py.Repr(code)}");
        var expected = $"1 validation error detected: Value at 'newPath' failed to satisfy constraint: Member must have length less than or equal to {PathMax}";
        Ensure(message == expected, $"ValidationError message was {Py.Repr(message)}, expected {Py.Repr(expected)}");

        var afterRefusal = (await iam.GetUserAsync(new GetUserRequest { UserName = user })).User;
        Ensure(afterRefusal.Path == startPath, $"the refused update changed the path to {afterRefusal.Path.Length} characters");
        Ensure(afterRefusal.Arn == startArn, $"the refused update changed the ARN to {Py.Repr(afterRefusal.Arn)}");
        Ensure((await ListedUnder(iam, $"/{user}-moved/")).Count == 0, "a user is listed under the path prefix the refused update named");

        var atMax = PathOfLength($"{user}-moved", PathMax);
        await iam.UpdateUserAsync(new UpdateUserRequest { UserName = user, NewPath = atMax });

        var deadline = FidelityTime.Monotonic() + 60.0;
        var moved = (await iam.GetUserAsync(new GetUserRequest { UserName = user })).User;

        while (moved.Path != atMax && FidelityTime.Monotonic() < deadline)
        {
            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
            moved = (await iam.GetUserAsync(new GetUserRequest { UserName = user })).User;
        }

        Ensure(moved.Path == atMax, $"after the move the path is {moved.Path.Length} characters");
        Ensure(moved.Arn == $"arn:aws:iam::{ctx.Account}:user{atMax}{user}", $"after the move the ARN is {Py.Repr(moved.Arn)}");

        var listedNew = await UntilListed(ctx, iam, atMax, [user]);
        Ensure(listedNew.SequenceEqual([user]), $"ListUsers under the 512-character path returned {Py.Repr(listedNew)}");
        var listedOld = await UntilListed(ctx, iam, startPath, []);
        Ensure(listedOld.Count == 0, $"ListUsers under the original path still returns {Py.Repr(listedOld)}");
    }

    /// <summary>
    /// `(code, message)` of a refused call; a call that succeeds raises instead.
    /// </summary>
    private static Task<(string Code, string Message)> Refusal<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, answer => $"the call was expected to be refused but returned {Py.Repr(answer)}");

    /// <summary>
    /// A `/`-delimited path of exactly `total` characters that starts with `/stem/`.
    /// </summary>
    private static string PathOfLength(string stem, int total)
    {
        var body = $"/{Py.Str(stem)}/";
        var filler = "level/";

        while (body.Length + filler.Length < total)
        {
            body += filler;
        }

        body = body[..^1] + (new string('q', total - body.Length)) + "/";
        Ensure(body.Length == total && body.EndsWith("/", StringComparison.Ordinal), $"built a {body.Length}-character path");
        return body;
    }

    private static async Task<List<string>> ListedUnder(AmazonIdentityManagementServiceClient iam, string prefix)
    {
        List<string> names = [];

        await foreach (var page in iam.Paginators.ListUsers(new ListUsersRequest { PathPrefix = prefix }).Responses)
        {
            names.AddRange((page.Users ?? []).Select(u => u.UserName));
        }

        return names;
    }

    private static async Task<List<string>> UntilListed(FidelityContext ctx, AmazonIdentityManagementServiceClient iam, string prefix, List<string> want)
    {
        double? left = ctx.TimeLeftSeconds;
        var deadline = FidelityTime.Monotonic() + (left is null ? 60.0 : Math.Max(5.0, Math.Min(60.0, left!.Value - 60)));
        var names = await ListedUnder(iam, prefix);

        while (!names.SequenceEqual(want) && FidelityTime.Monotonic() < deadline)
        {
            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
            names = await ListedUnder(iam, prefix);
        }

        return names;
    }
}
