// Translated from behavioral/s3/check_complete_multipart_upload_assembles_only_listed_parts_at_their_latest_bytes.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Security.Cryptography;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.complete-multipart-upload-assembles-only-listed-parts-at-their-latest-bytes</summary>
[Category("AwsEvaluationSuite")]
public sealed class CompleteMultipartUploadAssemblesOnlyListedPartsAtTheirLatestBytes
{
    private const string Check = "complete-multipart-upload-assembles-only-listed-parts-at-their-latest-bytes";
    private const int FiveMib = 5 * 1024 * 1024;

    /// <summary>
    /// CompleteMultipartUpload builds the object from exactly the listed parts, each at the bytes of
    /// its latest upload: a re-uploaded part number replaces its earlier bytes, and an unlisted part
    /// is discarded with the upload.
    /// </summary>
    [Test]
    [DisplayName("s3.complete-multipart-upload-assembles-only-listed-parts-at-their-latest-bytes")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-mpasm-");
        const string key = "assembled/object.bin";
        var uploadId = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = key })).UploadId;
        ctx.OnCleanup(S3Fidelity.AbortUnlessGone(s3, bucket, key, uploadId));

        var firstDraft = S3Fidelity.Repeat('\x41', FiveMib);
        var finalOne = new byte[FiveMib];
        for (var i = 0; i < finalOne.Length; i++)
        {
            finalOne[i] = (byte)(i % 256);
        }

        var two = S3Fidelity.RepeatText("second part, the last one listed\n", 7);
        var three = S3Fidelity.RepeatText("third part, uploaded but never listed\n", 5);
        var draftTag = await S3Fidelity.UploadPartETag(s3, bucket, key, uploadId, 1, firstDraft);
        var oneTag = await S3Fidelity.UploadPartETag(s3, bucket, key, uploadId, 1, finalOne);
        var twoTag = await S3Fidelity.UploadPartETag(s3, bucket, key, uploadId, 2, two);
        await S3Fidelity.UploadPartETag(s3, bucket, key, uploadId, 3, three);
        Ensure(draftTag == $"\"{S3Fidelity.Md5Hex(firstDraft)}\"", $"draft part ETag {Py.Repr(draftTag)}");
        Ensure(oneTag == $"\"{S3Fidelity.Md5Hex(finalOne)}\"", $"re-uploaded part ETag {Py.Repr(oneTag)}");

        var seen = await S3Fidelity.ListedPartSizes(s3, bucket, key, uploadId);
        var numbers = seen.Select(p => p.PartNumber ?? 0).ToList();
        Ensure(numbers.SequenceEqual([1, 2, 3]), $"ListParts part numbers {Py.Repr(numbers)}");
        Ensure(
            (seen[0].ETag, seen[0].Size) == (oneTag, finalOne.Length),
            $"part 1 lists as {Py.Repr((seen[0].ETag, seen[0].Size))}, expected the re-upload {Py.Repr((oneTag, finalOne.Length))}");

        var done = await S3Fidelity.Complete(s3, bucket, key, uploadId, S3Fidelity.Part(1, oneTag), S3Fidelity.Part(2, twoTag));
        var composite = $"\"{S3Fidelity.Md5Hex([.. S3Fidelity.Md5(finalOne), .. S3Fidelity.Md5(two)])}-2\"";
        Ensure(done.ETag == composite, $"completed ETag {Py.Repr(done.ETag)}, expected {Py.Repr(composite)}");

        byte[] whole = [.. finalOne, .. two];
        var body = await S3Fidelity.GetBytes(s3, bucket, key);
        Ensure(body.Length == whole.Length, $"object is {body.Length} bytes, expected {whole.Length}");
        Ensure(
            SHA256.HashData(body).AsSpan().SequenceEqual(SHA256.HashData(whole)),
            "object bytes differ from re-uploaded part 1 followed by part 2");
        Ensure(
            body.AsSpan().IndexOf(three) < 0 && !body.AsSpan(0, 16).SequenceEqual(firstDraft.AsSpan(0, 16)),
            "object carries bytes of the replaced draft or of the unlisted part 3");

        var head = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = key, PartNumber = 2 });
        Ensure(
            (head.PartsCount, head.ContentLength) == (2, two.Length),
            $"HeadObject part 2 reports {Py.Repr((head.PartsCount, head.ContentLength))}, expected {Py.Repr((2, two.Length))}");
        using var tailResponse = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key, PartNumber = 2 });
        var tail = await S3Fidelity.ReadBody(tailResponse);
        Ensure(tail.AsSpan().SequenceEqual(two), $"GetObject PartNumber=2 returned {tail.Length} bytes not equal to part 2");
        var got = await S3Fidelity.ClientError(
            () => s3.ListPartsAsync(new ListPartsRequest { BucketName = bucket, Key = key, UploadId = uploadId }),
            "expected a refusal, the call succeeded");
        Ensure(got == ("NoSuchUpload", S3Fidelity.NoSuchUploadMessage), $"ListParts on the completed upload gave {S3Fidelity.Repr(got)}");
    }
}
