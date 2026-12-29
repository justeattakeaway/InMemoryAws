// Translated from behavioral/s3/check_multipart_upload_event_hold_carries_to_the_completed_object.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text;
using System.Text.RegularExpressions;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.multipart-upload-event-hold-carries-to-the-completed-object</summary>
[Category("AwsEvaluationSuite")]
public sealed class MultipartUploadEventHoldCarriesToTheCompletedObject
{
    private const string Check = "multipart-upload-event-hold-carries-to-the-completed-object";
    private static readonly byte[] Part = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("0123456789abcdef", 4096)));

    /// <summary>
    /// Object Lock event hold settings given to CreateMultipartUpload are applied to the object the
    /// upload completes, read back by HeadObject and GetObjectRetention; an unheld key gets none.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_CreateMultipartUpload.html
    /// </summary>
    [Test]
    [DisplayName("s3.multipart-upload-event-hold-carries-to-the-completed-object")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateObjectLockBucket(ctx, "sim2real-evhold-mpu-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        const string key = "held/assembled.bin";
        var retain = S3Fidelity.WholeSeconds(FidelityTime.UtcNow.UtcDateTime.AddDays(4));
        var upload = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest
        {
            BucketName = bucket,
            Key = key,
            ObjectLockMode = ObjectLockMode.Governance,
            ObjectLockRetainUntilDate = retain,
            ObjectLockEventHold = "ON",
            ObjectLockEventHoldDurationDays = 2,
        })).UploadId;
        ctx.OnCleanup(S3Fidelity.AbortUnlessGone(s3, bucket, key, upload));
        Ensure(!string.IsNullOrEmpty(upload), $"CreateMultipartUpload returned an upload id of {Py.Repr(upload)}");

        var pending = await S3Fidelity.HeadError(s3, bucket, key, "the key already holds an object");
        Ensure(pending.Code == "404", $"HeadObject of a key with only an open upload answered {Py.Repr(pending.Code)}");

        var etag = await S3Fidelity.UploadPartETag(s3, bucket, key, upload, 1, Part);
        var version = (await S3Fidelity.Complete(s3, bucket, key, upload, S3Fidelity.Part(1, etag))).VersionId;
        Ensure(
            version is not null && version != "null" && Regex.IsMatch(version, "^[A-Za-z0-9._-]+$", RegexOptions.None, TimeSpan.FromSeconds(1)),
            "CompleteMultipartUpload in a versioned bucket returned no well-formed version id");

        var head = await S3Fidelity.HeadObject(s3, bucket, key, r => r.VersionId = version);
        var carried = (head.ObjectLockMode?.Value, head.ObjectLockEventHold?.Value, head.ObjectLockEventHoldDurationDays, head.ContentLength);
        Ensure(
            carried == ("GOVERNANCE", "ON", 2, Part.Length),
            $"the completed object reads back (mode, hold, days, length) = {Py.Repr(carried)}");
        var until = S3Fidelity.Utc(head.ObjectLockRetainUntilDate);
        Ensure(until == retain, $"the completed object retains until {until:O}, not the {retain:O} the upload named");

        var ret = (await s3.GetObjectRetentionAsync(new GetObjectRetentionRequest { BucketName = bucket, Key = key, VersionId = version })).Retention;
        var held = (ret.Mode?.Value, ret.EventHold?.Value);
        Ensure(held == ("GOVERNANCE", "ON"), $"GetObjectRetention of the completed object reports {Py.Repr(held)}");
        using (var read = await S3Fidelity.GetObject(s3, bucket, key, r => r.VersionId = version))
        {
            var body = await S3Fidelity.ReadBody(read);
            Ensure(body.SequenceEqual(Part), $"the completed object read back {body.Length} bytes, not its one part");
        }

        await S3BucketCompare.Put(s3, bucket, "unheld.bin", "no lock headers"u8.ToArray());
        var plain = await s3.GetObjectMetadataAsync(bucket, "unheld.bin");
        var unheld = (plain.ObjectLockMode?.Value, plain.ObjectLockEventHold?.Value);
        Ensure(unheld == (null, null), $"an upload with no lock headers in a bucket with no default reads back {Py.Repr(unheld)}");
    }
}
