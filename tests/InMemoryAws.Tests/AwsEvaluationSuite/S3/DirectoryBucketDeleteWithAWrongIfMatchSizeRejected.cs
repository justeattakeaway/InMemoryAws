// Translated from behavioral/s3/check_directory_bucket_delete_with_a_wrong_if_match_size_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.directory-bucket-delete-with-a-wrong-if-match-size-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DirectoryBucketDeleteWithAWrongIfMatchSizeRejected
{
    /// <summary>Directory buckets are zonal; these are AZ IDs where S3 Express One Zone is offered.</summary>
    private static readonly Dictionary<string, string> ExpressZone = new(StringComparer.Ordinal)
    {
        ["us-east-1"] = "use1-az4",
        ["us-east-2"] = "use2-az1",
        ["us-west-2"] = "usw2-az1",
    };

    private const string PreconditionMessage = "At least one of the pre-conditions you specified did not hold";

    /// <summary>
    /// In a directory bucket, DeleteObject whose x-amz-if-match-size differs from the object's size
    /// is refused with 412 and the object survives; the same delete with the true size removes it.
    /// </summary>
    [Test]
    [DisplayName("s3.directory-bucket-delete-with-a-wrong-if-match-size-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var data = ctx.S3;
        var bucket = await S3Fidelity.ZonalDirectoryBucket(ctx, "sim2real-szdel-", ExpressZone);

        const string key = "reports/size-guarded.txt";
        var body = "size guarded payload for a conditional delete"u8.ToArray();
        await data.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(body) });

        var refused = await S3Fidelity.ErrorWithStatus(
            () => data.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = key, IfMatchSize = body.Length + 1 }),
            "the conditional delete was expected to be refused but returned a success");
        Ensure(
            refused == ("PreconditionFailed", 412, PreconditionMessage),
            $"a delete conditioned on size {body.Length + 1} for a {body.Length}-byte object answered " +
            $"{S3Fidelity.Repr(refused)}, expected PreconditionFailed/412 with the precondition message");

        var head = await data.GetObjectMetadataAsync(bucket, key);
        Ensure(
            head.ContentLength == body.Length,
            $"after the refused delete HeadObject reports {head.ContentLength} bytes, expected the object to survive with {body.Length}");
        var stored = await S3Fidelity.GetBytes(data, bucket, key);
        Ensure(stored.SequenceEqual(body), $"after the refused delete the object reads {Py.Repr(stored)}, expected {Py.Repr(body)}");

        var done = await data.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = key, IfMatchSize = body.Length });
        var status = (int)done.HttpStatusCode;
        Ensure(status == 204, $"the delete conditioned on the true size answered {status}, expected 204");

        var after = await FidelityContext.CaptureError(() => data.GetObjectMetadataAsync(bucket, key));
        var afterStatus = after is null ? 200 : (int)after.StatusCode;
        Ensure(afterStatus == 404, $"HeadObject after the matching conditional delete answered {afterStatus}, expected 404");
    }
}
