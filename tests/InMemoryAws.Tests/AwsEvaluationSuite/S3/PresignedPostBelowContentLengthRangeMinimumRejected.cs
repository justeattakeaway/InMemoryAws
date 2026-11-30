// Translated from behavioral/s3/check_presigned_post_below_content_length_range_minimum_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.presigned-post-below-content-length-range-minimum-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PresignedPostBelowContentLengthRangeMinimumRejected
{
    private const string Check = "presigned-post-below-content-length-range-minimum-rejected";
    private const int Floor = 48;
    private const int Ceiling = 4096;

    /// <summary>
    /// A browser POST upload one byte under the policy's content-length-range minimum is refused
    /// 400 EntityTooSmall naming both sizes and stores nothing, while an upload of exactly the minimum
    /// under the same conditions is stored byte for byte.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/sigv4-HTTPPOSTConstructPolicy.html
    /// </summary>
    [Test]
    [DisplayName("s3.presigned-post-below-content-length-range-minimum-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);

        // Path-style keeps the presigned form on the regional endpoint while a new bucket's DNS settles.
        var s3 = ctx.S3Client(pathStyle: true);

        // us-east-1 is the one Region whose CreateBucket takes no LocationConstraint.
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-postfloor-", s3);
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = bucket, TagSet = [new Tag { Key = "sim2real", Value = Check }] });

        const string shortKey = "uploads/short.bin";
        var shortForm = await S3Fidelity.PresignedPost(ctx, s3, bucket, shortKey, 600, S3PostCondition.ContentLengthRange(Floor, Ceiling));
        var shortPayload = S3Fidelity.Repeat('s', Floor - 1);
        var (status, body) = await Post(ctx, shortForm, shortPayload);
        Ensure(
            status == 400,
            $"a {shortPayload.Length}-byte POST under content-length-range [{Floor}, {Ceiling}] " +
            $"answered {status}, expected 400: {S3Fidelity.Head(body, 400)}");
        var err = S3Fidelity.XmlFields(body) ?? throw Fail($"the refusal is not an XML document: {S3Fidelity.Head(body, 400)}");
        var got = (err.GetValueOrDefault("Code"), err.GetValueOrDefault("Message"));
        Ensure(
            got == ("EntityTooSmall", "Your proposed upload is smaller than the minimum allowed size"),
            $"the undersized POST was refused with {S3Fidelity.Repr(got)}: {S3Fidelity.Head(body, 400)}");
        var sizes = (err.GetValueOrDefault("ProposedSize"), err.GetValueOrDefault("MinSizeAllowed"));
        var wantSizes = ((Floor - 1).ToString(CultureInfo.InvariantCulture), Floor.ToString(CultureInfo.InvariantCulture));
        Ensure(
            sizes == wantSizes,
            $"the refusal reported (ProposedSize, MinSizeAllowed) {S3Fidelity.Repr(sizes)}, " +
            $"expected {S3Fidelity.Repr(wantSizes)}");
        var code = await HeadCode(s3, bucket, shortKey);
        Ensure(code == "404", $"HEAD of the refused upload's key answered {Py.Repr(code)}, expected '404'");

        const string exactKey = "uploads/exact.bin";
        var exactForm = await S3Fidelity.PresignedPost(ctx, s3, bucket, exactKey, 600, S3PostCondition.ContentLengthRange(Floor, Ceiling));
        var exactPayload = Enumerable.Range(0, Floor).Select(i => (byte)i).ToArray();
        (status, body) = await Post(ctx, exactForm, exactPayload);
        Ensure(status == 204, $"a POST of exactly the {Floor}-byte minimum answered {status}, expected 204: {S3Fidelity.Head(body, 400)}");
        var stored = await S3Fidelity.GetBytes(s3, bucket, exactKey);
        Ensure(
            stored.SequenceEqual(exactPayload),
            $"the at-minimum upload stored {stored.Length} bytes {Py.Repr(stored.Take(16).ToArray())}..., " +
            $"expected the {Floor} bytes posted");
        var keys = (await S3CoreFidelity.ListAllKeys(s3, bucket, "uploads/")).Order(StringComparer.Ordinal).ToList();
        Ensure(keys.SequenceEqual([exactKey]), $"the bucket holds {Py.Repr(keys)}, expected only {Py.Repr(new[] { exactKey })}");
    }

    /// <summary><c>_post_form(url, fields, payload, verify)</c>: the fields then the payload as the file part.</summary>
    private static Task<(int Status, byte[] Body)> Post(FidelityContext ctx, (string Url, List<KeyValuePair<string, string>> Fields) form, byte[] payload) =>
        S3Fidelity.PostFormFiles(ctx, form.Url, form.Fields, [payload], "part", ".bin", "application/octet-stream", keyFirst: false);

    /// <summary><c>_head_code(s3, bucket, key)</c>: the error code HeadObject answers; a successful HEAD fails, naming the object found.</summary>
    private static async Task<string?> HeadCode(IAmazonS3 s3, string bucket, string key)
    {
        var (found, error) = await FidelityContext.Capture(() => s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = key }));
        if (error is not null)
        {
            return S3Fidelity.HeadError(error).Code;
        }

        throw Fail($"expected no object at {Py.Repr(key)}, but HEAD found {Py.Repr(found?.ContentLength)} bytes");
    }
}
