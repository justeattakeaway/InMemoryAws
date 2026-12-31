// Translated from behavioral/sts/check_decode_authorization_message_length_exceeds_max_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.decode-authorization-message-length-exceeds-max-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DecodeAuthorizationMessageLengthExceedsMaxRejected
{
    /// <summary>
    /// DecodeAuthorizationMessage refuses an EncodedMessage one character past the 10240-char maximum with
    /// a length ValidationError, distinct from the garbage-content refusal a message of the same text at
    /// the maximum length still receives.
    /// </summary>
    [Test]
    [DisplayName("sts.decode-authorization-message-length-exceeds-max-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);

        // Client-side parameter validation off, so STS's own input validation answers instead of a
        // local ParamValidationError.
        var sts = ctx.StsClient(maxAttempts: 1);

        // Neighbour control: the same non-genuine text, at the maximum allowed length, passes
        // length validation and is refused only for failing the integrity check — proving the
        // ValidationError below is specifically about the extra character, not about the content.
        var atMax = new string('A', 10240);
        var (controlCode, _) = await Refusal(() => sts.DecodeAuthorizationMessageAsync(new DecodeAuthorizationMessageRequest
        {
            EncodedMessage = atMax,
        }));
        Ensure(
            controlCode == "InvalidAuthorizationMessageException",
            $"expected a length-10240 message to pass length validation and fail on content, got {controlCode}");

        var overMax = new string('A', 10241);
        var (code, message) = await Refusal(() => sts.DecodeAuthorizationMessageAsync(new DecodeAuthorizationMessageRequest
        {
            EncodedMessage = overMax,
        }));
        Ensure(code == "ValidationError", $"expected ValidationError for an EncodedMessage one char past the max length, got {code}");
        Ensure(
            message == $"1 validation error detected: Value '{overMax}' at 'encodedMessage' failed to satisfy constraint: Member must have length less than or equal to 10240",
            message);
    }

    /// <summary>
    /// (code, message) of the error `fn` raises; raises AssertionError when it succeeds.
    /// </summary>
    private static Task<(string Code, string Message)> Refusal<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected a refusal, but the call SUCCEEDED: {Py.Repr(result)}");
}
