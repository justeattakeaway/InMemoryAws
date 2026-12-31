// Translated from behavioral/iam/check_op_contract_list_user_tags_exact_set.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.op-contract-listUserTags-exact-set</summary>
[Category("AwsEvaluationSuite")]
public sealed class OpContractListUserTagsExactSet
{
    /// <summary>
    /// Success path returns exactly the tags the user was created with; a missing user yields
    /// NoSuchEntityException.
    /// </summary>
    [Test]
    [DisplayName("iam.op-contract-listUserTags-exact-set")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var userName = FidelityContext.UniqueName("sim2real-batch09-user-");
        await iam.CreateUserAsync(new CreateUserRequest
        {
            UserName = userName,
            Tags = [new Tag { Key = "sim2real-batch", Value = "09" }, new Tag { Key = "team", Value = "iam-checks" }],
        });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName }));

        var resp = await iam.ListUserTagsAsync(new ListUserTagsRequest { UserName = userName });
        Dictionary<string, string> tagMap = (resp.Tags ?? []).ToDictionary(t => t.Key, t => t.Value);
        Ensure(Py.Equal(tagMap, new Dictionary<string, string> { ["sim2real-batch"] = "09", ["team"] = "iam-checks" }), Py.Repr(tagMap));
        Ensure(resp.IsTruncated!.Value == false, $"expected IsTruncated False, got {Py.Repr(resp.IsTruncated)}");

        // Error boundary: UserName that does not exist.
        var bogusUser = FidelityContext.UniqueName("sim2real-batch09-missing-user-");
        var (code, message) = await Error(() => iam.ListUserTagsAsync(new ListUserTagsRequest { UserName = bogusUser }));
        Ensure(code == "NoSuchEntity", $"expected NoSuchEntity, got {code}");
        var expected = $"The user with name {bogusUser} cannot be found.";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");
    }

    /// <summary>
    /// Call fn(); return its botocore error (code, message). An unexpected SUCCESS raises.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected NoSuchEntity, but the call succeeded and returned {Py.Repr(result)}");
}
