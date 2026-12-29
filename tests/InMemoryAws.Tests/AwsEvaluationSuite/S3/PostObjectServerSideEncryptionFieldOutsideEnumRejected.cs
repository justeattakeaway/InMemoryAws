// Translated from behavioral/s3/check_post_object_server_side_encryption_field_outside_enum_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.post-object-server-side-encryption-field-outside-enum-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PostObjectServerSideEncryptionFieldOutsideEnumRejected
{
    private const string Check = "post-object-server-side-encryption-field-outside-enum-rejected";
    private const string Boundary = "sseformedge";

    /// <summary>
    /// A browser POST upload whose x-amz-server-side-encryption field names no supported algorithm
    /// is refused with InvalidArgument and stores nothing, while AES256 in that field is stored.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/RESTObjectPOST.html
    /// </summary>
    [Test]
    [DisplayName("s3.post-object-server-side-encryption-field-outside-enum-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-postsse-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        var payload = "form upload asking for server-side encryption\n"u8.ToArray();

        const string goodKey = "enc/aes256.txt";
        var (status, raw) = await S3FieldForms.Submit(ctx, s3, bucket, goodKey, [("x-amz-server-side-encryption", "AES256")], payload, Boundary);
        Ensure(status == 204, $"the form asking for AES256 got HTTP {status}: {S3Fidelity.Head(raw, 300)}");
        var encryption = (await s3.GetObjectMetadataAsync(bucket, goodKey)).ServerSideEncryptionMethod?.Value;
        Ensure(encryption == "AES256", $"the AES256 upload is stored with ServerSideEncryption {Py.Repr(encryption)}");

        const string badKey = "enc/unsupported.txt";
        const string asked = "AES512";
        (status, raw) = await S3FieldForms.Submit(ctx, s3, bucket, badKey, [("x-amz-server-side-encryption", asked)], payload, Boundary);
        var root = S3Fidelity.XmlFields(raw);
        var got = (status, root?.GetValueOrDefault("Code"), root?.GetValueOrDefault("Message"), root?.GetValueOrDefault("ArgumentName"), root?.GetValueOrDefault("ArgumentValue"));
        Ensure(
            got == (400, "InvalidArgument", "The encryption method specified is not supported", "x-amz-server-side-encryption", asked),
            $"a form asking for {Py.Repr(asked)} got {Py.Repr(got)}: {S3Fidelity.Head(raw, 400)}");

        var missing = await S3FieldForms.ReadRefusal(s3, bucket, badKey);
        Ensure(
            missing == ("NoSuchKey", "The specified key does not exist."),
            $"reading the refused upload's key gave {S3Fidelity.Repr(missing)}; the refused form must store nothing");
        var body = await S3Fidelity.GetBytes(s3, bucket, goodKey);
        Ensure(body.SequenceEqual(payload), $"the AES256 upload reads back as {Py.Repr(body)}, expected {Py.Repr(payload)}");
    }
}
