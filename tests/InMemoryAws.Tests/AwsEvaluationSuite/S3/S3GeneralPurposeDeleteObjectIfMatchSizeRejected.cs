// Translated from behavioral/s3/check_s3_general_purpose_delete_object_if_match_size_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-general-purpose-delete-object-if-match-size-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3GeneralPurposeDeleteObjectIfMatchSizeRejected
{
    private const string Check = "s3-general-purpose-delete-object-if-match-size-rejected";
    private const string UnsupportedHeader = "A header you provided implies functionality that is not implemented";
    private const string Unexpected = "the call was expected to be refused but succeeded";

    /// <summary>
    /// x-amz-if-match-size is a directory-bucket precondition: a general purpose bucket refuses a
    /// DeleteObject carrying it, even with the object's true size, and keeps the object.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_DeleteObject.html
    /// </summary>
    [Test]
    [DisplayName("s3.s3-general-purpose-delete-object-if-match-size-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-gsz");

        const string key = "notes/memo.txt";
        var body = "quarterly memo\n"u8.ToArray();
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(body) });

        var got = await S3Fidelity.ClientError(
            () => s3.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = key, IfMatchSize = body.Length }),
            Unexpected);
        Ensure(got == ("NotImplemented", UnsupportedHeader), $"DeleteObject with x-amz-if-match-size gave {S3Fidelity.Repr(got)}");

        var kept = await S3Fidelity.GetBytes(s3, bucket, key);
        Ensure(kept.AsSpan().SequenceEqual(body), $"the refused delete altered the object: read back {Py.Repr(kept)}");

        var plain = await s3.DeleteObjectAsync(bucket, key);
        var status = (int)plain.HttpStatusCode;
        Ensure(status == 204, $"the same delete without the header answered HTTP {Py.Repr(status)}, expected 204");
        var gone = await S3Fidelity.ClientError(() => S3Fidelity.HeadObject(s3, bucket, key), Unexpected);
        Ensure(gone.Code == "404", $"HeadObject after the plain delete gave {S3Fidelity.Repr(gone)}, expected code '404'");
    }
}
