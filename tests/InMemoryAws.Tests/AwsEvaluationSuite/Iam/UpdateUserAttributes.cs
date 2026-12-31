// Translated from behavioral/iam/check_update_user_attributes.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.update-user-attributes</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateUserAttributes
{
    // A field, not a literal: the SDK's analyzer misreads the pattern a path must match.
    private static readonly string MovedPath = "/sim2real-dead/";

    /// <summary>
    /// UpdateUser renames/repaths a user; the new identity is visible via GetUser with the same
    /// UserId/CreateDate, and the old identity subsequently 404s with NoSuchEntity.
    /// </summary>
    [Test]
    [DisplayName("iam.update-user-attributes")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var oldName = FidelityContext.UniqueName("sim2real-behav-user-old-");
        var newName = FidelityContext.UniqueName("sim2real-behav-user-new-");
        var newPath = "/sim2real-updated/";

        var created = (await iam.CreateUserAsync(new CreateUserRequest
        {
            UserName = oldName,
            Tags = [new Tag { Key = "sim2real", Value = "update-user-attributes" }],
        })).User;
        var userId = created.UserId;
        var createDate = At(created.CreateDate);

        var currentName = new Dictionary<string, string> { ["value"] = oldName };
        ctx.OnCleanup(() => Ignore(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = currentName["value"] }), "NoSuchEntity"));

        var before = (await iam.GetUserAsync(new GetUserRequest { UserName = oldName })).User;
        Ensure(before.Path == "/", $"expected fresh user at root path, got {Py.Repr(before.Path)}");

        await iam.UpdateUserAsync(new UpdateUserRequest { UserName = oldName, NewUserName = newName, NewPath = newPath });
        currentName["value"] = newName;

        var after = await PollGetUser(iam, newName);
        Ensure(after is not null, "renamed user never became visible under its new name");
        Ensure(after!.UserName == newName, $"expected UserName {Py.Repr(newName)}, got {Py.Repr(after!.UserName)}");
        Ensure(after!.Path == newPath, $"expected Path {Py.Repr(newPath)}, got {Py.Repr(after!.Path)}");
        Ensure(after!.UserId == userId, $"UserId must stay stable across rename, expected {Py.Repr(userId)}, got {Py.Repr(after!.UserId)}");
        Ensure(
            At(after!.CreateDate) == createDate,
            $"CreateDate must stay stable across rename, expected {Py.Repr(createDate)}, got {Py.Repr(At(after!.CreateDate))}");
        var expectedArnSuffix = $"{newPath}{newName}";
        Ensure(
            after!.Arn.EndsWith(expectedArnSuffix, StringComparison.Ordinal),
            $"expected Arn ending {Py.Repr(expectedArnSuffix)}, got {Py.Repr(after!.Arn)}");

        var (code, message) = await Error(() => iam.GetUserAsync(new GetUserRequest { UserName = oldName }));
        Ensure(code == "NoSuchEntity", $"old user name should 404 after rename, got {Py.Repr(code)}");
        var expected = $"The user with name {oldName} cannot be found.";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");

        var (mutateCode, mutateMessage) = await Error(() => iam.UpdateUserAsync(new UpdateUserRequest
        {
            UserName = oldName,
            NewPath = MovedPath,
        }));
        Ensure(mutateCode == "NoSuchEntity", $"old user name should reject mutation after rename, got {Py.Repr(mutateCode)}");
        var expectedMutate = $"The user with name {oldName} cannot be found.";
        Ensure(mutateMessage == expectedMutate, $"expected message {Py.Repr(expectedMutate)}, got {Py.Repr(mutateMessage)}");
    }

    /// <summary>
    /// Call fn(); return its error (Code, Message). An unexpected SUCCESS raises.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected the call to be rejected, but it SUCCEEDED and returned {Py.Repr(result)}");

    private static async Task<User?> PollGetUser(AmazonIdentityManagementServiceClient iam, string userName, double timeoutS = 15.0, double intervalS = 1.0)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;

        while (FidelityTime.Monotonic() < deadline)
        {
            try
            {
                return (await iam.GetUserAsync(new GetUserRequest { UserName = userName })).User;
            }
            catch (AmazonServiceException e)
            {
                if (e.ErrorCode != "NoSuchEntity")
                {
                    throw;
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
        }

        return null;
    }
}
