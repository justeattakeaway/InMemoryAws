// Translated from behavioral/s3/check_post_object_content_length_range_maximum_stored_one_byte_over_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Globalization;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.post-object-content-length-range-maximum-stored-one-byte-over-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PostObjectContentLengthRangeMaximumStoredOneByteOverRejected
{
    private const string Check = "post-object-content-length-range-maximum-stored-one-byte-over-rejected";
    private const int Ceiling = 2048;
    private const string AtLimitKey = "ledger/at-ceiling.bin";
    private const string OverKey = "ledger/over-ceiling.bin";

    /// <summary>
    /// A form upload of exactly the policy's content-length-range maximum is stored, and one byte more
    /// is refused with EntityTooLarge naming both sizes and stores nothing.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/developerguide/sigv4-HTTPPOSTConstructPolicy.html
    /// </summary>
    [Test]
    [DisplayName("s3.post-object-content-length-range-maximum-stored-one-byte-over-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-postceil-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        // _form_url: the bucket's own Regional address, which a form posts to.
        var url = $"https://{bucket}.s3.{ctx.Region}.amazonaws.com/";
        var atLimit = Enumerable.Range(0, Ceiling).Select(i => (byte)(i % 251)).ToArray();
        var (status, body) = await S3Fidelity.PostForm(ctx, url, await SignedFields(ctx, s3, bucket, AtLimitKey), "ledger.bin", atLimit, "application/octet-stream");
        Ensure(status == 204, $"a {Ceiling}-byte file under a {Ceiling}-byte cap answered {status}: {Py.Repr(body)}");
        var stored = await S3Fidelity.GetBytes(s3, bucket, AtLimitKey);
        Ensure(stored.AsSpan().SequenceEqual(atLimit), $"the stored object is {stored.Length} bytes, expected the {Ceiling} sent");

        byte[] over = [.. atLimit, 0];
        (status, body) = await S3Fidelity.PostForm(ctx, url, await SignedFields(ctx, s3, bucket, OverKey), "ledger.bin", over, "application/octet-stream");
        Ensure(status >= 300, $"the upload was expected to be refused but answered {status}: {Py.Repr(body)}");
        var error = S3Fidelity.XmlFields(body) ?? throw Fail($"the refusal is not an XML document: {Py.Repr(body)}");
        var got = (status, error.GetValueOrDefault("Code"), error.GetValueOrDefault("Message"));
        Ensure(got == (400, "EntityTooLarge", "Your proposed upload exceeds the maximum allowed size"), $"a file one byte over the cap was refused with {Py.Repr(got)}");
        var sizes = (error.GetValueOrDefault("ProposedSize"), error.GetValueOrDefault("MaxSizeAllowed"));
        var wantSizes = ((Ceiling + 1).ToString(CultureInfo.InvariantCulture), Ceiling.ToString(CultureInfo.InvariantCulture));
        Ensure(
            sizes == wantSizes,
            $"the refusal reported ProposedSize/MaxSizeAllowed {Py.Repr(sizes)}, expected ({Py.Repr(wantSizes.Item1)}, {Py.Repr(wantSizes.Item2)})");
        var (code, _) = await S3Fidelity.HeadError(s3, bucket, OverKey, $"{Py.Repr(OverKey)} exists but should not");
        Ensure(code == "404", $"HeadObject on the refused key gave {Py.Repr(code)}, expected '404'");
        var kept = (await s3.GetObjectMetadataAsync(bucket, AtLimitKey)).ContentLength;
        Ensure(kept == Ceiling, $"the at-limit object now reports {kept} bytes, expected {Ceiling}");
    }

    /// <summary><c>_signed_fields</c>: form fields for <paramref name="key"/> under a policy capping the file at the ceiling.</summary>
    private static async Task<List<KeyValuePair<string, string>>> SignedFields(FidelityContext ctx, IAmazonS3 s3, string bucket, string key) =>
        (await S3Fidelity.PresignedPost(ctx, s3, bucket, key, 900, S3PostCondition.ContentLengthRange(0, Ceiling))).Fields;
}
