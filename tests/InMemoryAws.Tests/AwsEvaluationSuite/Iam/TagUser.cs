// Translated from behavioral/iam/check_tag_user.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.tag-user</summary>
[Category("AwsEvaluationSuite")]
public sealed class TagUser
{
    /// <summary>
    /// TagUser -&gt; ListUserTags returns exactly the tag; once the user is deleted, ListUserTags on it
    /// fails NoSuchEntity.
    /// </summary>
    [Test]
    [DisplayName("iam.tag-user")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var user = FidelityContext.UniqueName("sim2real-behav-user-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = user, Path = "/" });
        ctx.OnCleanup(() => DeleteUserIfPresent(iam, user));
        await iam.TagUserAsync(new TagUserRequest { UserName = user, Tags = [new Tag { Key = "team", Value = "sim2real" }] });
        var resp = await iam.ListUserTagsAsync(new ListUserTagsRequest { UserName = user });
        Dictionary<string, string> tagMap = (resp.Tags ?? []).ToDictionary(t => t.Key, t => t.Value);
        Ensure(Py.Equal(tagMap, new Dictionary<string, string> { ["team"] = "sim2real" }), $"expected {{'team': 'sim2real'}}, got {Py.Repr(tagMap)}");

        await iam.DeleteUserAsync(new DeleteUserRequest { UserName = user });
        var (code, message) = await Error(() => iam.ListUserTagsAsync(new ListUserTagsRequest { UserName = user }));
        Ensure(code == "NoSuchEntity", $"expected NoSuchEntity after delete, got {code}");
        var expected = $"The user with name {user} cannot be found.";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");
    }

    private static async Task DeleteUserIfPresent(AmazonIdentityManagementServiceClient iam, string userName)
    {
        try
        {
            await iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName });
        }
        catch (AmazonServiceException exc)
        {
            if (exc.ErrorCode != "NoSuchEntity")
            {
                throw;
            }
        }
    }

    /// <summary>
    /// Call fn(); return the (code, message) of the ClientError it raises. A success raises.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected a ClientError, but the call SUCCEEDED and returned {Py.Repr(result)}");
}
