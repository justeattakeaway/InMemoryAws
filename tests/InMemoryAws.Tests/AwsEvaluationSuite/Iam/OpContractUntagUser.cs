// Translated from behavioral/iam/check_op_contract_untag_user.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.op-contract-untag-user</summary>
[Category("AwsEvaluationSuite")]
public sealed class OpContractUntagUser
{
    /// <summary>
    /// UntagUser removes only the named keys, leaves siblings intact, and is a no-op for an absent key; a
    /// missing user is NoSuchEntity with the exact message.
    /// </summary>
    [Test]
    [DisplayName("iam.op-contract-untag-user")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var userName = FidelityContext.UniqueName("sim2real-user-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = userName });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName }));

        await iam.TagUserAsync(new TagUserRequest
        {
            UserName = userName,
            Tags = [new Tag { Key = "A", Value = "1" }, new Tag { Key = "B", Value = "2" }],
        });

        await iam.UntagUserAsync(new UntagUserRequest { UserName = userName, TagKeys = ["A"] });
        var remaining = ((await iam.ListUserTagsAsync(new ListUserTagsRequest { UserName = userName })).Tags ?? []).ToDictionary(t => t.Key, t => t.Value);
        Ensure(Py.Equal(remaining, new Dictionary<string, string> { ["B"] = "2" }), Py.Repr(remaining));

        // Removing an already-absent key is idempotent, not an error.
        await iam.UntagUserAsync(new UntagUserRequest { UserName = userName, TagKeys = ["A"] });
        var remaining2 = ((await iam.ListUserTagsAsync(new ListUserTagsRequest { UserName = userName })).Tags ?? []).ToDictionary(t => t.Key, t => t.Value);
        Ensure(Py.Equal(remaining2, new Dictionary<string, string> { ["B"] = "2" }), Py.Repr(remaining2));

        // Error boundary: the target user does not exist.
        var ghost = FidelityContext.UniqueName("sim2real-ghost-user-");
        var (code, message) = await Error(() => iam.UntagUserAsync(new UntagUserRequest { UserName = ghost, TagKeys = ["A"] }));
        // Real IAM's wire error code for this shape has no "Exception" suffix.
        Ensure(code == "NoSuchEntity", $"expected NoSuchEntity, got {code}");
        var expected = $"The user with name {ghost} cannot be found.";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");
    }

    /// <summary>
    /// Call fn(); return its error (Code, Message). An unexpected SUCCESS raises.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected a ClientError, but the call SUCCEEDED and returned {Py.Repr(result)}");
}
