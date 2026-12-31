// Translated from behavioral/iam/check_update_user_rename.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.update-user-rename</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateUserRename
{
    // A field, not a literal: the SDK's analyzer misreads the pattern a path must match.
    private static readonly string MovedPath = "/sim2real-dead/";

    /// <summary>
    /// UpdateUser renaming/re-pathing a user updates its ARN, keeps its UserId stable, and the user remains
    /// retrievable only under its new identity.
    /// </summary>
    [Test]
    [DisplayName("iam.update-user-rename")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var oldName = FidelityContext.UniqueName("sim2real-behav-usr-old-");
        var newName = FidelityContext.UniqueName("sim2real-behav-usr-new-");
        var oldPath = "/";
        var newPath = "/sim2real-renamed/";

        var created = (await iam.CreateUserAsync(new CreateUserRequest
        {
            UserName = oldName,
            Path = oldPath,
            Tags = [new Tag { Key = "sim2real:managed", Value = "true" }],
        })).User;

        var activeName = new Dictionary<string, string> { ["name"] = oldName };

        async Task Cleanup()
        {
            try
            {
                await iam.DeleteUserAsync(new DeleteUserRequest { UserName = activeName["name"] });
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "NoSuchEntity")
                {
                    throw;
                }
            }
        }

        ctx.OnCleanup(Cleanup);

        var oldArn = created.Arn;
        var createDate = At(created.CreateDate);
        Ensure(
            oldArn.EndsWith($":user{oldPath}{oldName}", StringComparison.Ordinal),
            $"expected ARN ending with :user{oldPath}{oldName}, got {oldArn}");

        await iam.UpdateUserAsync(new UpdateUserRequest { UserName = oldName, NewUserName = newName, NewPath = newPath });
        // cleanup must now target the renamed user
        activeName["name"] = newName;

        var user = await PollUntil(() => GetUserOrNone(iam, newName), u => u is not null, timeoutS: 20.0);
        Ensure(user!.UserName == newName, $"expected UserName {newName}, got {user!.UserName}");
        Ensure(user!.Path == newPath, $"expected Path {newPath}, got {user!.Path}");
        Ensure(user!.UserId == created.UserId, "UserId must stay stable across rename");
        Ensure(
            At(user!.CreateDate) == createDate,
            $"expected CreateDate to stay stable across rename, got {Py.Repr(At(user!.CreateDate))} (was {Py.Repr(createDate)})");
        Ensure(user!.Arn != oldArn, $"Arn must change after rename, still {oldArn}");
        Ensure(
            user!.Arn.EndsWith($":user{newPath}{newName}", StringComparison.Ordinal),
            $"expected ARN ending with :user{newPath}{newName}, got {user!.Arn}");

        // old identity must be gone: an independent read AND a mutation both refuse it
        var (readCode, readMessage) = await Error(() => iam.GetUserAsync(new GetUserRequest { UserName = oldName }));
        Ensure(readCode == "NoSuchEntity", $"old name must 404 with NoSuchEntity on GetUser after rename, got {readCode}");
        var expectedRead = $"The user with name {oldName} cannot be found.";
        Ensure(readMessage == expectedRead, $"expected message {Py.Repr(expectedRead)}, got {Py.Repr(readMessage)}");
        var (deadMutationCode, deadMutationMessage) = await Error(() => iam.UpdateUserAsync(new UpdateUserRequest
        {
            UserName = oldName,
            NewPath = MovedPath,
        }));
        Ensure(
            deadMutationCode == "NoSuchEntity",
            $"a mutation against the dead old name must also refuse with NoSuchEntity, got {deadMutationCode}");
        var expectedMutate = $"The user with name {oldName} cannot be found.";
        Ensure(deadMutationMessage == expectedMutate, $"expected message {Py.Repr(expectedMutate)}, got {Py.Repr(deadMutationMessage)}");
    }

    private static async Task<User?> GetUserOrNone(AmazonIdentityManagementServiceClient iam, string name)
    {
        try
        {
            return (await iam.GetUserAsync(new GetUserRequest { UserName = name })).User;
        }
        catch (AmazonServiceException exc)
        {
            if (exc.ErrorCode == "NoSuchEntity")
            {
                return null;
            }

            throw;
        }
    }

    private static async Task<T> PollUntil<T>(Func<Task<T>> probe, Func<T, bool> predicate, double timeoutS = 20.0, double intervalS = 1.0)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        var result = await probe();

        while (!predicate(result) && FidelityTime.Monotonic() < deadline)
        {
            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
            result = await probe();
        }

        if (!predicate(result))
        {
            throw Fail($"condition not observed within {timeoutS}s; last saw {Py.Repr(result)}");
        }

        return result;
    }

    /// <summary>
    /// Call fn(); return the botocore (Code, Message) of the ClientError it raises. An unexpected SUCCESS
    /// raises.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected the call to be rejected, but it succeeded: {Py.Repr(result)}");
}
