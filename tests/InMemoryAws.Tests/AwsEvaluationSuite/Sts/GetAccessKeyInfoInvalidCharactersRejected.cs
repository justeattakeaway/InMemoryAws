// Translated from behavioral/sts/check_get_access_key_info_invalid_characters_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.get-access-key-info-invalid-characters-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetAccessKeyInfoInvalidCharactersRejected
{
    /// <summary>
    /// GetAccessKeyInfo refuses an AccessKeyId holding a character outside [A-Za-z0-9_], even at a length
    /// the id type otherwise allows, with the exact pattern-violation message.
    /// </summary>
    [Test]
    [DisplayName("sts.get-access-key-info-invalid-characters-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);

        // Client-side parameter validation off, so STS's own input validation answers instead of a
        // local ParamValidationError.
        var sts = ctx.StsClient(maxAttempts: 1);

        // Positive control: a real, well-formed temporary access key id of the same minted shape
        // resolves to this account, isolating the stray character below as the one thing that flips
        // the outcome.
        var minted = (await sts.GetSessionTokenAsync(new GetSessionTokenRequest())).Credentials.AccessKeyId;
        var control = await sts.GetAccessKeyInfoAsync(new GetAccessKeyInfoRequest { AccessKeyId = minted });
        Ensure(control.Account == ctx.Account, $"expected the minted key to resolve to {Py.Repr(ctx.Account)}, got {Py.Repr(control.Account)}");

        var badKeyId = minted[..^1] + "!";
        var (code, message) = await Refusal(() => sts.GetAccessKeyInfoAsync(new GetAccessKeyInfoRequest { AccessKeyId = badKeyId }));
        Ensure(code == "ValidationError", $"expected ValidationError for an AccessKeyId with a disallowed character, got {code}");
        Ensure(
            message == $"1 validation error detected: Value '{badKeyId}' at 'accessKeyId' failed to satisfy constraint: Member must satisfy regular expression pattern: [\\w]*",
            message);
    }

    /// <summary>
    /// (code, message) of the error `fn` raises; raises AssertionError when it succeeds.
    /// </summary>
    private static Task<(string Code, string Message)> Refusal<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected a refusal, but the call SUCCEEDED: {Py.Repr(result)}");
}
