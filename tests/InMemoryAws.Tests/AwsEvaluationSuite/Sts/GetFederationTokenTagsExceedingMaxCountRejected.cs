// Translated from behavioral/sts/check_get_federation_token_tags_exceeding_max_count_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.get-federation-token-tags-exceeding-max-count-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetFederationTokenTagsExceedingMaxCountRejected
{
    /// <summary>
    /// GetFederationToken refuses a Tags list one entry past the 50-tag maximum with the exact validation
    /// message, while 50 tags are still accepted and minted into real credentials.
    /// </summary>
    [Test]
    [DisplayName("sts.get-federation-token-tags-exceeding-max-count-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);

        // Client-side parameter validation off, so STS's own input validation answers instead of a
        // local ParamValidationError.
        var sts = ctx.StsClient(maxAttempts: 1);

        // Positive control: exactly the maximum of 50 tags is accepted and issues real credentials,
        // isolating the 51st tag below as the one thing the refusal is about.
        var atMax = await sts.GetFederationTokenAsync(new GetFederationTokenRequest
        {
            Name = FidelityContext.UniqueName("sim2real-behav-fed-"),
            Tags = TagList(50),
        });
        Ensure(
            atMax.Credentials.AccessKeyId.StartsWith("ASIA", StringComparison.Ordinal),
            $"expected 50 tags to still mint temporary credentials, got {Py.Repr(atMax.Credentials.AccessKeyId)}");

        var overMax = TagList(51);
        var (code, message) = await Refusal(() => sts.GetFederationTokenAsync(new GetFederationTokenRequest
        {
            Name = FidelityContext.UniqueName("sim2real-behav-fed-"),
            Tags = overMax,
        }));
        Ensure(code == "ValidationError", $"expected ValidationError for a Tags list one entry past the max, got {code}");
        Ensure(
            message == $"1 validation error detected: Value '{TagListRepr(
                overMax)}' at 'tags' failed to satisfy constraint: Member must have length less than or equal to 50",
            message);
    }

    private static List<Tag> TagList(int count)
    {
        return Enumerable.Range(0, count).Select(i => new Tag { Key = $"sim2real-tag-{i}", Value = "v" }).ToList();
    }

    /// <summary>
    /// The awsQuery validation error's rendering of a list of Tag structures.
    /// </summary>
    private static string TagListRepr(List<Tag> tagList)
    {
        var rendered = string.Join(", ", (tagList.Select(t => $"Tag(key={t.Key}, value={t.Value})")));
        return $"[{rendered}]";
    }

    /// <summary>
    /// (code, message) of the error `fn` raises; raises AssertionError when it succeeds.
    /// </summary>
    private static Task<(string Code, string Message)> Refusal<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected a refusal, but the call SUCCEEDED: {Py.Repr(result)}");
}
