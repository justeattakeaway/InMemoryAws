// Translated from behavioral/s3/check_get_part_refuses_a_part_number_past_the_completed_object.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.get-part-refuses-a-part-number-past-the-completed-object</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetPartRefusesAPartNumberPastTheCompletedObject
{
    private const string Check = "get-part-refuses-a-part-number-past-the-completed-object";
    private const int MinPart = 5 * 1024 * 1024; // every part but the last must be at least 5 MiB

    private static string PartPath(string bucket, string key, string uploadId, int number) =>
        $"/{bucket}/{key}?part&uploadId={Uri.EscapeDataString(uploadId)}&partNumber={number}";

    /// <summary>
    /// After a two-part upload completes, GetPart for part 3 is refused as NoSuchPart naming the
    /// upload and part, while part 2 still serves its bytes; an aborted upload answers NoSuchUpload.
    /// </summary>
    [Test]
    [DisplayName("s3.get-part-refuses-a-part-number-past-the-completed-object")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-gpno-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        const string key = "two-parts.bin";
        byte[] first = [.. Enumerable.Repeat((byte)'a', MinPart)];
        var second = "tail of the object"u8.ToArray();
        var uploadId = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = key })).UploadId;
        var etags = new List<string>();
        foreach (var (n, b) in new[] { (1, first), (2, second) })
        {
            etags.Add(await S3Fidelity.UploadPartETag(s3, bucket, key, uploadId, n, b));
        }

        await S3Fidelity.Complete(s3, bucket, key, uploadId, [.. etags.Select((e, i) => new PartETag(i + 1, e))]);

        var (_, data) = await S3Fidelity.GetPart(s3, bucket, key, uploadId, 2);
        Ensure(data.SequenceEqual(second), $"part 2 returned {Py.Repr(data)}, expected {Py.Repr(second)}");

        var refused = await S3Fidelity.Error(
            () => S3Fidelity.GetPart(s3, bucket, key, uploadId, 3),
            "expected the call to be refused, but it succeeded");
        // The .NET SDK drops the error's UploadId and PartNumber members: read them raw.
        var err = await S3Fidelity.RawErrorMembers(ctx, HttpMethod.Get, PartPath(bucket, key, uploadId, 3));
        Ensure(refused.Code == "NoSuchPart", $"part 3 of a two-part object gave {Py.Repr(refused.Code)}");
        Ensure(refused.Message == "The specified part does not exist.", $"NoSuchPart message was {Py.Repr(refused.Message)}");
        Ensure(err.GetValueOrDefault("UploadId") == uploadId, "the NoSuchPart error did not name the upload id");
        Ensure(err.GetValueOrDefault("PartNumber") == "3", $"the NoSuchPart error named part {Py.Repr(err.GetValueOrDefault("PartNumber"))}");
        var (_, again) = await S3Fidelity.GetPart(s3, bucket, key, uploadId, 2);
        Ensure(again.SequenceEqual(second), "part 2 stopped serving its bytes after the refused read");

        const string droppedKey = "dropped.bin";
        var dropped = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = droppedKey })).UploadId;
        await S3Fidelity.UploadPartETag(s3, bucket, droppedKey, dropped, 1, second);
        await s3.AbortMultipartUploadAsync(new AbortMultipartUploadRequest { BucketName = bucket, Key = droppedKey, UploadId = dropped });
        var gone = await S3Fidelity.Error(
            () => S3Fidelity.GetPart(s3, bucket, droppedKey, dropped, 1),
            "expected the call to be refused, but it succeeded");
        Ensure(gone.Code == "NoSuchUpload", $"GetPart on an aborted upload gave {Py.Repr(gone.Code)}");
        Ensure(
            gone.Message == "The specified upload does not exist. The upload ID may be invalid, "
                + "or the upload may have been aborted or deleted.",
            $"NoSuchUpload message was {Py.Repr(gone.Message)}");
    }
}
