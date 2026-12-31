// Translated from behavioral/iam/check_op_contract_tag_user.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.op-contract-tag-user</summary>
[Category("AwsEvaluationSuite")]
public sealed class OpContractTagUser
{
    /// <summary>
    /// TagUser tags a user successfully, but rejects a call that supplies the same tag key twice.
    /// </summary>
    [Test]
    [DisplayName("iam.op-contract-tag-user")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var userName = FidelityContext.UniqueName("sim2real-user-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = userName });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName }));

        await iam.TagUserAsync(new TagUserRequest { UserName = userName, Tags = [new Tag { Key = "Team", Value = "payments" }] });
        var tagMap = ((await iam.ListUserTagsAsync(new ListUserTagsRequest { UserName = userName })).Tags ?? []).ToDictionary(t => t.Key, t => t.Value);
        Ensure(tagMap.GetValueOrDefault("Team") == "payments", Py.Repr(tagMap));

        // Rejection boundary: duplicate keys in the same TagUser call are invalid input, and must not
        // partially apply (the previously stored value survives untouched).
        var (code, message) = await Error(() => iam.TagUserAsync(new TagUserRequest
        {
            UserName = userName,
            Tags = [new Tag { Key = "Team", Value = "a" }, new Tag { Key = "Team", Value = "b" }],
        }));
        // Real IAM's wire error code for this shape has no "Exception" suffix.
        Ensure(code == "InvalidInput", $"expected InvalidInput, got {code}");
        var expected = "Duplicate tag keys found. Please note that Tag keys are case insensitive.";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");

        var tagMapAfter = ((await iam.ListUserTagsAsync(new ListUserTagsRequest { UserName = userName })).Tags ?? []).ToDictionary(t => t.Key, t => t.Value);
        Ensure(tagMapAfter.GetValueOrDefault("Team") == "payments", "rejected TagUser call must not mutate existing tags");
    }

    /// <summary>
    /// Call fn(); return its botocore (Error.Code, Error.Message). An unexpected SUCCESS raises, because an
    /// emulator ACCEPTING input real AWS refuses is the strongest signal available.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"real AWS rejects this call, but it SUCCEEDED and returned {Py.Repr(result)}");
}
