// Translated from behavioral/sts/check_get_session_token_duration_exceeds_max_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.get-session-token-duration-exceeds-max-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetSessionTokenDurationExceedsMaxRejected
{
    // A field, not a literal: the SDK's analyzer refuses the literal.
    private static readonly int RefusedDurationSeconds = 129_601;

    /// <summary>
    /// GetSessionToken refuses a DurationSeconds above the 129600s maximum with the exact validation
    /// message, while the maximum value itself still mints usable credentials.
    /// </summary>
    [Test]
    [DisplayName("sts.get-session-token-duration-exceeds-max-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);

        // Client-side parameter validation off, so STS's own input validation answers instead of a
        // local ParamValidationError.
        var sts = ctx.StsClient(maxAttempts: 1);

        // Positive control: the boundary value itself is accepted and issues real credentials,
        // isolating "one second past the maximum" as the one thing the refusal below is about.
        var atMax = await sts.GetSessionTokenAsync(new GetSessionTokenRequest { DurationSeconds = 129_600 });
        Ensure(
            atMax.Credentials.AccessKeyId.StartsWith("ASIA", StringComparison.Ordinal),
            $"expected a temporary (ASIA-prefixed) access key at the boundary duration, got {Py.Repr(atMax.Credentials.AccessKeyId)}");

        var (code, message) = await Refusal(() => sts.GetSessionTokenAsync(new GetSessionTokenRequest { DurationSeconds = RefusedDurationSeconds }));
        Ensure(code == "ValidationError", $"expected ValidationError for DurationSeconds one past the max, got {code}");
        Ensure(
            message == "1 validation error detected: Value '129601' at 'durationSeconds' failed to satisfy constraint: Member must have value less than or equal to 129600",
            message);
    }

    /// <summary>
    /// (code, message) of the error `fn` raises; raises AssertionError when it succeeds.
    /// </summary>
    private static Task<(string Code, string Message)> Refusal<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected a refusal, but the call SUCCEEDED: {Py.Repr(result)}");
}
