// Translated from behavioral/s3/check_post_object_sha256_checksum_field_mismatch_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text;
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.post-object-sha256-checksum-field-mismatch-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PostObjectSha256ChecksumFieldMismatchRejected
{
    private const string Check = "post-object-sha256-checksum-field-mismatch-rejected";
    private const string Boundary = "sha256formedge";

    /// <summary>
    /// A browser POST upload whose x-amz-checksum-sha256 field does not match the file is refused
    /// with BadDigest and stores nothing, while the same form with the file's own digest stores it.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/RESTObjectPOST.html
    /// </summary>
    [Test]
    [DisplayName("s3.post-object-sha256-checksum-field-mismatch-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-postsha-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        var payload = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("checksummed browser upload payload\n", 4)));
        var digest = S3Fidelity.Sha256B64(payload);

        Task<(int Status, byte[] Body)> Form(string key, string claimed) => S3FieldForms.Submit(
            ctx, s3, bucket, key, [("x-amz-checksum-algorithm", "SHA256"), ("x-amz-checksum-sha256", claimed)], payload, Boundary);

        const string goodKey = "uploads/matching-digest.bin";
        var (status, raw) = await Form(goodKey, digest);
        Ensure(status == 204, $"the form carrying the file's own SHA-256 got HTTP {status}: {S3Fidelity.Head(raw, 300)}");
        var head = await S3Fidelity.HeadObject(s3, bucket, goodKey, r => r.ChecksumMode = ChecksumMode.ENABLED);
        Ensure(head.ChecksumSHA256 == digest, $"stored SHA-256 is {Py.Repr(head.ChecksumSHA256)}, expected {Py.Repr(digest)}");
        Ensure(head.ContentLength == payload.Length, $"stored length {head.ContentLength}, expected {payload.Length}");

        const string badKey = "uploads/mismatched-digest.bin";
        var wrong = S3Fidelity.Sha256B64([.. payload, (byte)'!']);
        (status, raw) = await Form(badKey, wrong);
        Ensure(
            status == 400 && S3Fidelity.XmlCodeMessage(raw) == ("BadDigest", "The SHA256 you specified did not match the calculated checksum."),
            $"a form claiming another file's SHA-256 got HTTP {status}: {S3Fidelity.Head(raw, 400)}");

        var got = await S3FieldForms.ReadRefusal(s3, bucket, badKey);
        Ensure(
            got == ("NoSuchKey", "The specified key does not exist."),
            $"reading the refused upload's key gave {S3Fidelity.Repr(got)}; the refused form must store nothing");
        var body = await S3Fidelity.GetBytes(s3, bucket, goodKey);
        Ensure(body.SequenceEqual(payload), $"the accepted upload now reads {body.Length} bytes that differ from the file");
    }
}
