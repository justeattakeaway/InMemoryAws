// Translated from behavioral/sts/check_get_session_token_credentials_invalid_after_expiration_boundary.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.get-session-token-credentials-invalid-after-expiration-boundary</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetSessionTokenCredentialsInvalidAfterExpirationBoundary
{
    // A field, not a literal: the SDK's analyzer refuses the literal.
    private static readonly int RefusedDurationSeconds = 899;

    /// <summary>
    /// GetSessionToken credentials call GetCallerIdentity immediately, Expiration is ~900 s out, and
    /// DurationSeconds=899 fails ValidationError with the exact minimum-900 message.
    /// </summary>
    [Test]
    [DisplayName("sts.get-session-token-credentials-invalid-after-expiration-boundary")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sts = ctx.Sts;
        var resp = await sts.GetSessionTokenAsync(new GetSessionTokenRequest { DurationSeconds = 900 });
        var creds = resp.Credentials;
        var expiration = At(creds.Expiration);
        var sessionSts = ctx.StsClient(credentials: creds);

        await sessionSts.GetCallerIdentityAsync(new GetCallerIdentityRequest());

        var now = FidelityTime.UtcNow;
        var observedTtl = (expiration - now).TotalSeconds;
        Ensure(Math.Abs(observedTtl - 900) < 30, $"unexpected Expiration offset: {observedTtl}s");

        // botocore validates min=900 locally; disable client-side validation so 899 reaches STS.
        var unvalidated = ctx.Sts;
        var (floorCode, floorMessage) = await Refusal(() => unvalidated.GetSessionTokenAsync(new GetSessionTokenRequest { DurationSeconds = RefusedDurationSeconds }));
        Ensure(floorCode == "ValidationError", $"unexpected code: {floorCode}");
        var expectedMessage = "1 validation error detected: Value '899' at 'durationSeconds' failed to satisfy constraint: Member must have value greater than or equal to 900";
        Ensure(floorMessage == expectedMessage, $"expected the refusal message {Py.Repr(expectedMessage)}, got {Py.Repr(floorMessage)}");
    }

    /// <summary>
    /// The (code, message) of a refused call; raises when the call succeeds.
    /// </summary>
    private static Task<(string Code, string Message)> Refusal<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected a rejection, but the call succeeded: {Py.Repr(result)}");
}
