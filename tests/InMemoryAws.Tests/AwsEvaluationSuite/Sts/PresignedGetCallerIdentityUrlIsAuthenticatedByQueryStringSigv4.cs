// Translated from behavioral/sts/check_presigned_get_caller_identity_url_is_authenticated_by_query_string_sigv4.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.RegularExpressions;
using Amazon.SecurityToken.Model;
using InMemoryAws.Http;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.presigned-get-caller-identity-url-is-authenticated-by-query-string-sigv4</summary>
[Category("AwsEvaluationSuite")]
public sealed class PresignedGetCallerIdentityUrlIsAuthenticatedByQueryStringSigv4
{
    private const int LongExpiresS = 900;
    private const int ShortExpiresS = 5;
    // Hold past the short URL's stated expiry; real STS keeps honouring it well beyond this.
    private const double PastExpiryWaitS = 30.0;

    /// <summary>
    /// STS honours presigned (query-string SigV4) GetCallerIdentity with the signed-POST identity, refuses
    /// a tampered signature with SignatureDoesNotMatch, and does not enforce X-Amz-Expires. Reference:
    /// https://docs.aws.amazon.com/IAM/latest/UserGuide/reference_sigv-authentication-methods.html
    /// </summary>
    [Test]
    [DisplayName("sts.presigned-get-caller-identity-url-is-authenticated-by-query-string-sigv4")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sts = ctx.Sts;

        // (status, body-text) for a plain HTTPS GET. An HTTP error status is an OBSERVATION here, not an exception, so
        // 403 bodies stay readable.
        Task<(int Status, string Text)> Get(string url) => GetUrl(ctx, AwsServiceType.Sts, url);

        // The text of the first <element> in `body`, or None. Deliberately returns None rather than "" so a missing
        // element can never compare equal to a real value.
        static string? Xml(string body, string element)
        {
            var found = Py.Search($@"<{element}>([^<]*)</{element}>", body);
            return found.Success ? found.Groups[1].Value : null;
        }

        static Dictionary<string, string?> IdentityFromXml(string body)
        {
            return new Dictionary<string, string?>
            {
                ["Arn"] = Xml(body, "Arn"),
                ["Account"] = Xml(body, "Account"),
                ["UserId"] = Xml(body, "UserId"),
            };
        }

        string Presign(int expiresIn) => PresignedUrl(ctx, AwsServiceType.Sts, "GetCallerIdentity", "2011-06-15", expiresIn);

        // Flip exactly one hex digit of X-Amz-Signature and change nothing else, so the ONLY difference between the
        // accepted and the refused request is the signature bytes.
        static string CorruptSignature(string url)
        {
            var found = Py.Search(@"X-Amz-Signature=([0-9a-fA-F]+)", url);
            Ensure(
                found.Success,
                $"the presigned URL carries no X-Amz-Signature query parameter, so query-string SigV4 was never applied: {url.Split("?").ToList()[0]}?<{url.Length} chars>");
            var sig = found.Groups[1].Value;
            Ensure(sig.Length >= 2, $"X-Amz-Signature is implausibly short ({sig.Length} chars)");
            var broken = sig[..^1] + (sig[^1].ToString() == "0" ? "1" : "0");
            Ensure(broken != sig, $"signature corruption was a no-op on a {sig.Length}-char signature");
            return url.Replace($"X-Amz-Signature={sig}", $"X-Amz-Signature={broken}", StringComparison.Ordinal);
        }

        // Read `url` across a `duration_s` window, asserting EVERY read is HTTP 200 with the expected identity, so a
        // mid-window refusal is caught where it happens.
        async Task ConfirmHonouredFor(string url, double durationS, double intervalS, Dictionary<string, string?> expectedIdentity)
        {
            var deadline = FidelityTime.Monotonic() + durationS;

            while (true)
            {
                var (status, body) = await Get(url);
                Ensure(
                    status == 200,
                    $"a presigned GetCallerIdentity URL was refused inside a {durationS:F0}s hold window: expected HTTP 200 (real STS does not enforce X-Amz-Expires on this operation), got {status} with body starting {Py.Repr(Py.Head(body, 200))}");
                Ensure(
                    Py.Equal(IdentityFromXml(body), expectedIdentity),
                    $"a still-honoured presigned GET returned a different identity mid-hold: expected {Py.Repr(expectedIdentity)}, got {Py.Repr(IdentityFromXml(body))}");

                if (FidelityTime.Monotonic() >= deadline)
                {
                    return;
                }

                await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
            }
        }

        // Expected identity comes from the ordinary signed-POST path in this run, never a literal.
        var sdkIdentity = await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest());
        var expected = new Dictionary<string, string?> { ["Arn"] = sdkIdentity.Arn, ["Account"] = sdkIdentity.Account, ["UserId"] = sdkIdentity.UserId };

        // --- BEAT 1: POSITIVE CONTROL. Query-string SigV4 is honoured and returns the SAME identity.
        var longUrl = Presign(LongExpiresS);
        Ensure(
            longUrl.Contains("X-Amz-Signature=", StringComparison.Ordinal),
            $"the presigned URL is not query-string signed: expected an X-Amz-Signature query parameter, got the parameter names {Py.Repr((Py.Partition(longUrl, "?").Item3.Split("&").ToList().Where(p => !string.IsNullOrEmpty(p)).Select(p => p.Split("=").ToList()[0])).Order(StringComparer.Ordinal).ToList())}");
        var (status, body) = await Get(longUrl);
        Ensure(
            status == 200,
            $"a freshly presigned GetCallerIdentity URL was not honoured: expected HTTP 200, got {status} with body starting {Py.Repr(Py.Head(body, 200))}");
        var presignedIdentity = IdentityFromXml(body);
        Ensure(
            Py.Equal(presignedIdentity, expected),
            $"the presigned GET returned a different identity than the signed POST: expected {Py.Repr(expected)}, got {Py.Repr(presignedIdentity)}");

        // --- BEAT 2 and 3: break EXACTLY ONE thing (one hex digit of the signature) and demand the
        // SPECIFIC refusal.
        var tamperedUrl = CorruptSignature(longUrl);
        var (tamperedStatus, tamperedBody) = await Get(tamperedUrl);
        Ensure(
            tamperedStatus == 403,
            $"a presigned URL with one corrupted signature digit was not refused: expected HTTP 403, got {tamperedStatus} with body starting {Py.Repr(Py.Head(tamperedBody, 200))}");
        var tamperedCode = Xml(tamperedBody, "Code");
        Ensure(
            tamperedCode == "SignatureDoesNotMatch",
            $"wrong error code for a corrupted query-string signature: expected 'SignatureDoesNotMatch', got {Py.Repr(tamperedCode)} (body {Py.Repr(Py.Head(tamperedBody, 200))})");

        // --- BEAT 4: the effect is ABSENT -- no part of the identity leaked into the refusal.
        var leaked = IdentityFromXml(tamperedBody);
        Ensure(leaked.Values.All(v => v is null), $"the refusal of a corrupted signature still disclosed identity fields: {Py.Repr(leaked)}");
        Ensure(!tamperedBody.Contains(sdkIdentity.Account, StringComparison.Ordinal), "the account id appeared in the body of a 403 for a corrupted signature");

        // --- BEAT 5: RESTORE. The identical, untampered URL is still honoured, which is what
        // separates "rejects a bad signature" from "rejects every presigned URL".
        var (restoredStatus, restoredBody) = await Get(longUrl);
        Ensure(
            restoredStatus == 200,
            $"the untampered presigned URL stopped being honoured after the tampered one was refused: expected HTTP 200, got {restoredStatus} with body starting {Py.Repr(Py.Head(restoredBody, 200))}");
        Ensure(
            Py.Equal(IdentityFromXml(restoredBody), expected),
            $"the restored presigned GET returned a different identity: expected {Py.Repr(expected)}, got {Py.Repr(IdentityFromXml(restoredBody))}");

        // --- BEAT 6: two URLs minted together differ ONLY in X-Amz-Expires. Real STS does not
        // enforce X-Amz-Expires on GetCallerIdentity, so the short one stays honoured past its window;
        // an S3-style expiry check diverges from AWS here.
        var shortUrl = Presign(ShortExpiresS);
        var twinLongUrl = Presign(LongExpiresS);

        var (shortStatus, shortBody) = await Get(shortUrl);
        Ensure(
            shortStatus == 200,
            $"the short-lived presigned URL was not honoured while still inside its {ShortExpiresS}s window: expected HTTP 200, got {shortStatus} with body starting {Py.Repr(Py.Head(shortBody, 200))}");

        await ConfirmHonouredFor(shortUrl, PastExpiryWaitS, intervalS: 2.0, expectedIdentity: expected);

        // --- The 900s twin minted alongside is still honoured, so the endpoint itself is healthy.
        var (twinStatus, twinBody) = await Get(twinLongUrl);
        Ensure(
            twinStatus == 200,
            $"the {LongExpiresS}s presigned URL minted at the same instant as the {ShortExpiresS}s one was refused: expected HTTP 200, got {twinStatus} with body starting {Py.Repr(Py.Head(twinBody, 200))}");
        Ensure(
            Py.Equal(IdentityFromXml(twinBody), expected),
            $"the still-valid presigned GET returned a different identity: expected {Py.Repr(expected)}, got {Py.Repr(IdentityFromXml(twinBody))}");
    }
}
