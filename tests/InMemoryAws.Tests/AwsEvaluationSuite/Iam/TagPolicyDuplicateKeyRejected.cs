// Translated from behavioral/iam/check_tag_policy_duplicate_key_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.tag-policy-duplicate-key-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class TagPolicyDuplicateKeyRejected
{
    private const string PolicyDoc = "{\"Version\":\"2012-10-17\",\"Statement\":[{\"Effect\":\"Deny\",\"Action\":\"s3:DeleteBucket\",\"Resource\":\"*\"}]}";

    /// <summary>
    /// TagPolicy rejects a call that supplies the exact same tag key twice and never partially applies it;
    /// two keys differing only by case are distinct tags and both are stored.
    /// </summary>
    [Test]
    [DisplayName("iam.tag-policy-duplicate-key-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var policyArn = (await iam.CreatePolicyAsync(new CreatePolicyRequest
        {
            PolicyName = FidelityContext.UniqueName("sim2real-behav-tpd-"),
            PolicyDocument = PolicyDoc,
            Tags = [new Tag { Key = "Team", Value = "payments" }],
        })).Policy.Arn;
        ctx.OnCleanup(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = policyArn }));

        async Task<Dictionary<string, string>> Tags()
        {
            return ((await iam.ListPolicyTagsAsync(new ListPolicyTagsRequest { PolicyArn = policyArn })).Tags ?? []).ToDictionary(t => t.Key, t => t.Value);
        }

        Ensure(Py.Equal(await Tags(), new Dictionary<string, string> { ["Team"] = "payments" }), $"unexpected initial tags {Py.Repr(await Tags())}");

        var (code, message) = await Error(() => iam.TagPolicyAsync(new TagPolicyRequest
        {
            PolicyArn = policyArn,
            Tags = [new Tag { Key = "Team", Value = "a" }, new Tag { Key = "Team", Value = "b" }],
        }));
        Ensure(code == "InvalidInput", $"expected InvalidInput for an exact duplicate key, got {Py.Repr(code)}: {Py.Repr(message)}");
        var expected = "Duplicate tag keys found.";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");
        Ensure(
            Py.Equal(await Tags(), new Dictionary<string, string> { ["Team"] = "payments" }),
            "a rejected TagPolicy call must not mutate existing tags");

        await iam.TagPolicyAsync(new TagPolicyRequest
        {
            PolicyArn = policyArn,
            Tags = [new Tag { Key = "Region", Value = "x" }, new Tag { Key = "region", Value = "y" }],
        });
        Ensure(
            Py.Equal(await Tags(), new Dictionary<string, string> { ["Team"] = "payments", ["Region"] = "x", ["region"] = "y" }),
            $"keys differing only by case must be stored as distinct tags, got {Py.Repr(await Tags())}");
    }

    /// <summary>
    /// (Error.Code, Error.Message) of the ClientError fn() raises; an unexpected success raises.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected the call to be rejected, but it succeeded: {Py.Repr(result)}");
}
