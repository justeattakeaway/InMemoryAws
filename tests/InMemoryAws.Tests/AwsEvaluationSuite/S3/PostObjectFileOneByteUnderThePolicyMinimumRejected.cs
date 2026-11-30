// Translated from behavioral/s3/check_post_object_file_one_byte_under_the_policy_minimum_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.post-object-file-one-byte-under-the-policy-minimum-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PostObjectFileOneByteUnderThePolicyMinimumRejected
{
    private const string Check = "post-object-file-one-byte-under-the-policy-minimum-rejected";
    private const int MinBytes = 16;
    private const int MaxBytes = 64;

    /// <summary>
    /// A browser POST upload one byte under the policy's content-length-range minimum is refused
    /// EntityTooSmall naming both sizes and stores nothing, while a file of exactly the minimum lands.
    /// </summary>
    [Test]
    [DisplayName("s3.post-object-file-one-byte-under-the-policy-minimum-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;

        // Virtual-hosted addressing names the bucket's Regional host, which a new bucket answers at once.
        var signer = ctx.S3;
        var bucket = await S3Fidelity.AclBucket(ctx, "sim2real-behav-postmin-", Check);

        // Positive control: exactly the minimum is inside the inclusive range.
        var atMin = S3Fidelity.Repeat('m', MinBytes);
        var form = await Form(ctx, signer, bucket, "sizes/at-minimum.bin");
        var (status, body) = await Submit(ctx, form, atMin);
        Ensure(status == 204, $"a {MinBytes}-byte upload got {status}: {S3Fidelity.Head(body, 300)}");
        var stored = await S3Fidelity.GetBytes(s3, bucket, "sizes/at-minimum.bin");
        Ensure(stored.SequenceEqual(atMin), $"the stored object is {Py.Repr(stored)}, expected {Py.Repr(atMin)}");

        // One byte under the minimum, same policy shape on its own key.
        var under = S3Fidelity.Repeat('u', MinBytes - 1);
        form = await Form(ctx, signer, bucket, "sizes/under-minimum.bin");
        (status, body) = await Submit(ctx, form, under);
        var err = S3Fidelity.XmlFields(body) ?? throw Fail($"the refusal is not an XML document: {S3Fidelity.Head(body, 300)}");
        var got = (status, err.GetValueOrDefault("Code"), err.GetValueOrDefault("Message"));
        var want = (400, "EntityTooSmall", "Your proposed upload is smaller than the minimum allowed size");
        Ensure(got == want, $"an under-minimum upload answered {Py.Repr(got)}, expected {Py.Repr(want)}");
        var sizes = (err.GetValueOrDefault("ProposedSize"), err.GetValueOrDefault("MinSizeAllowed"));
        var wantSizes = ((MinBytes - 1).ToString(System.Globalization.CultureInfo.InvariantCulture), MinBytes.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Ensure(
            sizes == wantSizes,
            $"the refusal reported (ProposedSize, MinSizeAllowed) {Py.Repr(sizes)}, expected {Py.Repr(wantSizes)}");
        var (code, _) = await S3Fidelity.HeadError(s3, bucket, "sizes/under-minimum.bin", "'sizes/under-minimum.bin' exists after a refused upload");
        Ensure(code == "404", $"HeadObject on the refused key answered {Py.Repr(code)}, expected '404'");

        // The refused key is not poisoned: the same key accepts a conforming file afterwards.
        form = await Form(ctx, signer, bucket, "sizes/under-minimum.bin");
        (status, body) = await Submit(ctx, form, atMin);
        Ensure(status == 204, $"a conforming retry on the refused key got {status}: {S3Fidelity.Head(body, 300)}");
        var head = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = "sizes/under-minimum.bin" });
        Ensure(head.ContentLength == MinBytes, $"the retried object holds {head.ContentLength} bytes, expected {MinBytes}");
    }

    /// <summary><c>_form(signer, bucket, key)</c>: a presigned POST bound to one key and a content-length-range of [16, 64].</summary>
    private static Task<(string Url, List<KeyValuePair<string, string>> Fields)> Form(FidelityContext ctx, Amazon.S3.IAmazonS3 signer, string bucket, string key) =>
        S3Fidelity.PresignedPost(ctx, signer, bucket, key, 600, S3PostCondition.ContentLengthRange(MinBytes, MaxBytes));

    /// <summary><c>_submit(ctx, url, fields, payload)</c>: the multipart upload whose last part is the file.</summary>
    private static Task<(int Status, byte[] Body)> Submit(FidelityContext ctx, (string Url, List<KeyValuePair<string, string>> Fields) form, byte[] payload) =>
        S3Fidelity.PostForm(ctx, form.Url, form.Fields, "blob.bin", payload, "application/octet-stream");
}
