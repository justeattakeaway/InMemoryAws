// Translated from behavioral/s3/check_complete_multipart_part_entry_without_part_number_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.complete-multipart-part-entry-without-part-number-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CompleteMultipartPartEntryWithoutPartNumberRejected
{
    private const string Check = "complete-multipart-part-entry-without-part-number-rejected";

    /// <summary>
    /// A part entry carrying the uploaded part's ETag but no PartNumber fails schema validation
    /// (MalformedXML): the key stays absent and the part stays listed until a numbered entry completes it.
    /// </summary>
    [Test]
    [DisplayName("s3.complete-multipart-part-entry-without-part-number-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-mpu-nonum-");
        const string key = "exports/2024/summary.csv";
        var content = S3Fidelity.RepeatText("region,units\nnorth,17\nsouth,23\n", 32);
        var upload = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = key, ContentType = "text/csv" })).UploadId;
        ctx.OnCleanup(S3Fidelity.AbortUnlessGone(s3, bucket, key, upload));
        var partEtag = await S3Fidelity.UploadPartETag(s3, bucket, key, upload, 1, content);
        var seen = await S3Fidelity.ListedPartSizes(s3, bucket, key, upload);
        Ensure(
            seen.Select(p => (p.PartNumber, p.Size)).SequenceEqual([((int?)1, (long?)content.Length)]),
            $"the uploaded part must be listed as part 1 of {content.Length} bytes; ListParts gave {Py.Repr(seen)}");

        // The .NET SDK writes every part's number; the entry boto3 sends without one goes raw.
        var refused = S3Fidelity.Refused(
            await S3Fidelity.CompleteRaw(ctx, bucket, key, upload, S3Fidelity.ManifestXml((null, partEtag))),
            "expected S3 to refuse the request");
        Ensure(
            refused == ("MalformedXML", S3Fidelity.MalformedXmlMessage, 400),
            $"a part entry with no PartNumber must be refused MalformedXML/400; got {S3Fidelity.Repr(refused)}");
        var keys = await S3Fidelity.SortedKeys(s3, bucket);
        Ensure(keys.Count == 0, $"the refused completion must not create an object; listed {Py.Repr(keys)}");
        var after = await S3Fidelity.ListedParts(s3, bucket, key, upload);
        Ensure(after.SequenceEqual([((int?)1, partEtag)]), $"part 1 must survive the refused completion unchanged; ListParts gave {Py.Repr(after)}");

        var done = await S3Fidelity.Complete(s3, bucket, key, upload, S3Fidelity.Part(1, partEtag));
        Ensure(done.Key == key, $"the numbered entry must complete {Py.Repr(key)}; the answer named {Py.Repr(done.Key)}");
        using var obj = await s3.GetObjectAsync(bucket, key);
        var data = await S3Fidelity.ReadBody(obj);
        Ensure(data.AsSpan().SequenceEqual(content), $"the object must equal the uploaded part; got {data.Length} bytes");
        Ensure(
            obj.Headers.ContentType == "text/csv",
            $"the completed object must keep the Content-Type set at initiation; got {Py.Repr(obj.Headers.ContentType)}");
    }
}
