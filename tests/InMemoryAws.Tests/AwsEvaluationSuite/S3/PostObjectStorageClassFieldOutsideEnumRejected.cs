// Translated from behavioral/s3/check_post_object_storage_class_field_outside_enum_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.post-object-storage-class-field-outside-enum-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PostObjectStorageClassFieldOutsideEnumRejected
{
    private const string Check = "post-object-storage-class-field-outside-enum-rejected";
    private const string Boundary = "classformedge";

    /// <summary>
    /// A browser POST upload whose x-amz-storage-class field names no storage class is refused with
    /// InvalidStorageClass and stores nothing; STANDARD_IA in that field lands in STANDARD_IA.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/RESTObjectPOST.html
    /// </summary>
    [Test]
    [DisplayName("s3.post-object-storage-class-field-outside-enum-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-postclass-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        var payload = "infrequently read form upload\n"u8.ToArray();

        const string goodKey = "tiers/infrequent.txt";
        var (status, raw) = await S3FieldForms.Submit(ctx, s3, bucket, goodKey, [("x-amz-storage-class", "STANDARD_IA")], payload, Boundary);
        Ensure(status == 204, $"the form asking for STANDARD_IA got HTTP {status}: {S3Fidelity.Head(raw, 300)}");
        var storedClass = (await s3.GetObjectMetadataAsync(bucket, goodKey)).StorageClass?.Value;
        Ensure(storedClass == "STANDARD_IA", $"the STANDARD_IA upload is stored in {Py.Repr(storedClass)}");

        const string badKey = "tiers/unknown.txt";
        const string asked = "STANDARD_WARM";
        (status, raw) = await S3FieldForms.Submit(ctx, s3, bucket, badKey, [("x-amz-storage-class", asked)], payload, Boundary);
        var root = S3Fidelity.XmlFields(raw);
        var got = (status, root?.GetValueOrDefault("Code"), root?.GetValueOrDefault("Message"), root?.GetValueOrDefault("StorageClassRequested"));
        Ensure(
            got == (400, "InvalidStorageClass", "The storage class you specified is not valid", asked),
            $"a form asking for {Py.Repr(asked)} got {Py.Repr(got)}: {S3Fidelity.Head(raw, 400)}");

        var missing = await S3FieldForms.ReadRefusal(s3, bucket, badKey);
        Ensure(
            missing == ("NoSuchKey", "The specified key does not exist."),
            $"reading the refused upload's key gave {S3Fidelity.Repr(missing)}; the refused form must store nothing");
        var listed = (await S3Fidelity.ListObjectEntries(s3, bucket, "tiers/")).Select(o => (o.Key, o.StorageClass?.Value)).ToList();
        Ensure(
            listed.SequenceEqual([(goodKey, "STANDARD_IA")]),
            $"the bucket lists {Py.Repr(listed)}; expected only the accepted upload, in STANDARD_IA");
    }
}
