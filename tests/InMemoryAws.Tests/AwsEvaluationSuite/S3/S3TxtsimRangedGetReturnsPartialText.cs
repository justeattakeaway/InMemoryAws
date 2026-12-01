// Translated from behavioral/s3/check_s3_txtsim_ranged_get_returns_partial_text.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3TxtSimEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-txtsim-ranged-get-returns-partial-text</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3TxtsimRangedGetReturnsPartialText
{
    private static byte[] Body => "sample text file uploaded to S3."u8.ToArray();

    private const string PreconditionMsg = "At least one of the pre-conditions you specified did not hold";

    /// <summary>
    /// A ranged GetObject on the seeded text still serves the partial bytes and Content-Range
    /// when IfMatch or IfNoneMatch is satisfied, and is rejected before the Range is ever applied
    /// -- with no Content-Range at all -- when the condition is not.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-txtsim-ranged-get-returns-partial-text")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var name = await MakeBucket(ctx, FidelityContext.UniqueName("sim2real-txtsim-") + "-target");
        var s3 = ctx.S3;
        const string key = "dev_data.txt";
        var etag = (await Put(s3, name, key, Body)).ETag;
        var n = Body.Length;
        const string rng = "bytes=12-";
        var want = (Py.Repr(Body[12..]), $"bytes 12-{n - 1}/{n}", (long)(n - 12), 206);
        const string staleEtag = "\"0123456789abcdef0123456789abcdef\"";

        var matched = await RangedSlice(S3Fidelity.GetObject(s3, name, key, r => { r.ByteRange = new ByteRange(rng); r.EtagToMatch = etag; }));
        Ensure(matched == want, $"a Range with a MATCHING IfMatch must still serve the partial bytes {Py.Repr(want)}; got {Py.Repr(matched)}");
        var notMatched = await RangedSlice(S3Fidelity.GetObject(s3, name, key, r => { r.ByteRange = new ByteRange(rng); r.EtagToNotMatch = staleEtag; }));
        Ensure(notMatched == want, $"a Range with a NON-matching IfNoneMatch must still serve the partial bytes {Py.Repr(want)}; got {Py.Repr(notMatched)}");

        var stale = await S3Fidelity.BotoError(() => S3Fidelity.GetObject(s3, name, key, r => { r.ByteRange = new ByteRange(rng); r.EtagToMatch = staleEtag; }), UnexpectedSuccess);
        var staleOutcome = (stale.Code, stale.Message, stale.Status, await HasContentRange(ctx, name, key, rng, "If-Match", staleEtag));
        Ensure(
            staleOutcome == ("PreconditionFailed", PreconditionMsg, 412, false),
            "a Range with a STALE IfMatch must be PreconditionFailed/412 with no Content-Range -- the "
            + $"Range is never evaluated once the precondition fails; got {Py.Repr(staleOutcome)}");

        var current = await S3Fidelity.BotoError(() => S3Fidelity.GetObject(s3, name, key, r => { r.ByteRange = new ByteRange(rng); r.EtagToNotMatch = etag; }), UnexpectedSuccess);
        var currentOutcome = (current.Code, current.Status, await HasContentRange(ctx, name, key, rng, "If-None-Match", etag));
        Ensure(
            currentOutcome == ("304", 304, false),
            "a Range with a MATCHING IfNoneMatch must be 304 with no Content-Range -- the Range is "
            + $"never evaluated once the precondition fails; got {Py.Repr(currentOutcome)}");
    }

    /// <summary><c>_ranged_slice(resp)</c>: (bytes, Content-Range, Content-Length, HTTP status) of a ranged GetObject.</summary>
    private static async Task<(string, string?, long, int)> RangedSlice(Task<GetObjectResponse> call)
    {
        using var resp = await call;
        return (Py.Repr(await S3Fidelity.ReadBody(resp)), resp.ContentRange, resp.ContentLength, (int)resp.HttpStatusCode);
    }

    /// <summary>
    /// <c>_has_content_range(err)</c>: whether a Content-Range header leaked into the refusal. botocore
    /// keeps an error response's headers and the .NET SDK doesn't, so the request is sent again over raw HTTP.
    /// </summary>
    private static async Task<bool> HasContentRange(FidelityContext ctx, string bucket, string key, string range, string condition, string etag)
    {
        var raw = await S3Fidelity.RawObject(ctx, HttpMethod.Get, bucket, key, headers: new Dictionary<string, string> { ["Range"] = range, [condition] = etag });
        Ensure(raw.Status >= 300, $"the raw resend of the refused GET answered {raw.Status}");
        return raw.Headers.ContainsKey("content-range");
    }
}
