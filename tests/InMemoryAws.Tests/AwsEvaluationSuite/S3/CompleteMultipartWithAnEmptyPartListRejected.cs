// Translated from behavioral/s3/check_complete_multipart_with_an_empty_part_list_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.complete-multipart-with-an-empty-part-list-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CompleteMultipartWithAnEmptyPartListRejected
{
    private const string Check = "complete-multipart-with-an-empty-part-list-rejected";

    /// <summary>
    /// Completing an upload whose request names no parts is refused, creates no object and
    /// keeps the uploaded part; naming that part then completes the object with its bytes.
    /// </summary>
    [Test]
    [DisplayName("s3.complete-multipart-with-an-empty-part-list-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var payload = S3Fidelity.RepeatText("a single short part that is also the last one\n", 9);
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-emptyparts-");
        const string key = "empty-list/object.txt";
        var uploadId = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = key })).UploadId;
        ctx.OnCleanup(S3Fidelity.AbortUnlessGone(s3, bucket, key, uploadId));
        var etag = await S3Fidelity.UploadPartETag(s3, bucket, key, uploadId, 1, payload);

        // MultipartUpload={"Parts": []}: a CompleteMultipartUpload element holding no Part, sent raw.
        var answer = S3Fidelity.Refused(
            await S3Fidelity.CompleteRaw(ctx, bucket, key, uploadId, S3Fidelity.ManifestXml()),
            "expected a refusal, but the call succeeded");
        (string?, string?) got = (answer.Code, answer.Message);
        (string?, string?) want = ("MalformedXML", S3Fidelity.MalformedXmlMessage);
        Ensure(got == want, $"a completion naming no parts gave {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(want)}");
        var missing = await S3Fidelity.ClientError(() => s3.GetObjectMetadataAsync(bucket, key), "expected a refusal, but the call succeeded");
        Ensure(missing == ("404", "Not Found"), $"HeadObject after the refused completion gave {S3Fidelity.Repr(missing)}, expected ('404', 'Not Found')");
        var held = (await S3Fidelity.ListedPartSizes(s3, bucket, key, uploadId)).Select(p => (p.PartNumber, p.Size)).ToList();
        Ensure(held.SequenceEqual([((int?)1, (long?)payload.Length)]), $"the refused completion must leave part 1 in the open upload; ListParts shows {Py.Repr(held)}");

        await S3Fidelity.Complete(s3, bucket, key, uploadId, S3Fidelity.Part(1, etag));
        var body = await S3Fidelity.GetBytes(s3, bucket, key);
        Ensure(body.AsSpan().SequenceEqual(payload), $"the completed object holds {body.Length} bytes, not the uploaded part");
    }
}
