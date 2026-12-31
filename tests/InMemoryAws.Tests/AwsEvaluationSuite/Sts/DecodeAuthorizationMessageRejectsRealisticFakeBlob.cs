// Translated from behavioral/sts/check_decode_authorization_message_rejects_realistic_fake_blob.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.decode-authorization-message-rejects-realistic-fake-blob</summary>
[Category("AwsEvaluationSuite")]
public sealed class DecodeAuthorizationMessageRejectsRealisticFakeBlob
{
    /// <summary>
    /// A long base64url blob shaped like a genuine encoded message is rejected with
    /// InvalidAuthorizationMessageException, so only real integrity checking can refuse it.
    /// </summary>
    [Test]
    [DisplayName("sts.decode-authorization-message-rejects-realistic-fake-blob")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);

        var sts = ctx.Sts;

        // The (code, message) of the refusal `fn` raises; raises AssertionError on success.
        static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
            IamFidelity.Error(fn, resp => $"expected a refusal, but the fake blob decoded: {Py.Repr(resp)}");

        var blob = string.Join("", (Enumerable.Range(0, 24).Select(_ => Convert.ToBase64String(Guid.NewGuid().ToByteArray()).Replace("+", "-", StringComparison.Ordinal).Replace("/", "_", StringComparison.Ordinal).TrimEnd("=".ToCharArray()))));
        Ensure(blob.Length > 400, Py.Repr(blob.Length));

        var refusal = await Error(() => sts.DecodeAuthorizationMessageAsync(new DecodeAuthorizationMessageRequest { EncodedMessage = blob }));
        // STS echoes the base64-decoded payload back as signed bytes.
        var raw = Convert.FromBase64String(blob.Replace('-', '+').Replace('_', '/').PadRight((blob.Length + 3) / 4 * 4, '='));
        var expected = "Message is not valid: [" + string.Join(", ", (raw.Select(b => $"{(b > 127 ? b - 256 : b)}"))) + "]";
        Ensure(refusal == ("InvalidAuthorizationMessageException", expected), Py.Repr((refusal, expected)));
    }
}
