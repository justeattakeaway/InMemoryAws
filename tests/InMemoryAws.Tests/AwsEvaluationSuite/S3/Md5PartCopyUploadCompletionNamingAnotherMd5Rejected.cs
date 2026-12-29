// Translated from behavioral/s3/check_md5_part_copy_upload_completion_naming_another_md5_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.md5-part-copy-upload-completion-naming-another-md5-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class Md5PartCopyUploadCompletionNamingAnotherMd5Rejected
{
    private const string Check = "md5-part-copy-upload-completion-naming-another-md5-rejected";
    private const int HeadSpan = 5 * 1024 * 1024;
    private const int TailSpan = 41_337;

    private static string B64Md5(byte[] data) => S3Fidelity.B64(S3Fidelity.Md5(data));

    private static byte[] ArchiveBytes()
    {
        var bytes = new byte[HeadSpan + TailSpan];
        for (var (i, at) = (0, 0); at < bytes.Length; i++, at += 20)
        {
            var digest = Convert.FromBase64String(S3Fidelity.Sha1B64(Encoding.UTF8.GetBytes(string.Create(CultureInfo.InvariantCulture, $"archive-chunk:{i}"))));
            digest.AsSpan(0, Math.Min(20, bytes.Length - at)).CopyTo(bytes.AsSpan(at));
        }

        return bytes;
    }

    /// <summary>
    /// Completing an MD5 multipart upload of copied parts with a part's ChecksumMD5 naming other
    /// bytes is refused with 400 InvalidPart and creates no object; the copied parts' own MD5s complete.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/mpuoverview.html
    /// </summary>
    [Test]
    [DisplayName("s3.md5-part-copy-upload-completion-naming-another-md5-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-pcmd5-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        const string src = "staging/archive.dat";
        var data = ArchiveBytes();
        await S3BucketCompare.Put(s3, bucket, src, data);

        const string dest = "published/archive.dat";
        var upload = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest
        {
            BucketName = bucket,
            Key = dest,
            ChecksumAlgorithm = ChecksumAlgorithm.MD5,
        })).UploadId;
        ctx.OnCleanup(S3Fidelity.AbortUnlessGone(s3, bucket, dest, upload));
        Ensure(
            !string.IsNullOrEmpty(upload) && Encoding.UTF8.GetByteCount(upload) <= 1024,
            $"the MD5 upload was opened with UploadId {Py.Repr(upload)}; expected 1 to 1024 bytes");

        (int Lo, int Hi)[] spans = [(0, HeadSpan - 1), (HeadSpan, data.Length - 1)];
        var parts = new List<PartETag>();
        for (var number = 1; number <= spans.Length; number++)
        {
            var (lo, hi) = spans[number - 1];
            var copied = await S3Fidelity.CopyPart(s3, bucket, dest, upload, number, src, r =>
            {
                r.FirstByte = lo;
                r.LastByte = hi;
            });
            var expected = B64Md5(data[lo..(hi + 1)]);
            Ensure(copied.ChecksumMD5 == expected, $"part {number} came back with ChecksumMD5 {Py.Repr(copied.ChecksumMD5)}, expected {Py.Repr(expected)}");
            var tag = copied.ETag;
            Ensure(
                tag is not null && Regex.IsMatch(tag, "\\A\"[0-9a-f]{32}\"\\z", RegexOptions.None, TimeSpan.FromSeconds(1)),
                $"part {number} came back with ETag {Py.Repr(tag)}, not a quoted 32-hex-digit value");
            parts.Add(new PartETag { PartNumber = number, ETag = tag, ChecksumMD5 = copied.ChecksumMD5 });
        }

        // Break exactly one thing: part 1 names the MD5 of the second span's bytes.
        var foreign = parts[1].ChecksumMD5;
        Ensure(foreign != parts[0].ChecksumMD5, "the two spans share an MD5");
        var tampered = new PartETag { PartNumber = 1, ETag = parts[0].ETag, ChecksumMD5 = foreign };
        var got = await S3Fidelity.RefusalWithStatus(
            () => S3Fidelity.Complete(s3, bucket, dest, upload, tampered, parts[1]), "the completion naming a foreign MD5 was accepted");
        var want = (
            "InvalidPart",
            "One or more of the specified parts could not be found.  The part may not have been uploaded, or the specified entity tag may not match the part's entity tag.",
            400);
        Ensure(got == want, $"the foreign-MD5 completion drew {Py.Repr(got)}, expected {Py.Repr(want)}");

        var missing = await S3Fidelity.HeadObjectHttpStatus(s3, bucket, dest);
        Ensure(missing == 404, $"after the refused completion HeadObject on the key gave {missing}");
        var listed = await s3.ListPartsAsync(new ListPartsRequest { BucketName = bucket, Key = dest, UploadId = upload });
        var still = (listed.Parts ?? []).Select(p => (p.PartNumber, p.ChecksumMD5)).ToList();
        Ensure(still.SequenceEqual(parts.Select(p => (p.PartNumber, p.ChecksumMD5))), $"after the refusal the open upload lists parts {Py.Repr(still)}");

        // Positive control: the parts' own MD5s complete the same upload.
        var done = await S3Fidelity.Complete(s3, bucket, dest, upload, [.. parts]);
        byte[] raw = [.. parts.SelectMany(p => Convert.FromBase64String(p.ChecksumMD5))];
        var completed = (done.ChecksumMD5, done.ChecksumType?.Value);
        var composite = ($"{B64Md5(raw)}-{parts.Count}", "COMPOSITE");
        Ensure(completed == composite, $"the completion returned {Py.Repr(completed)}, expected {Py.Repr(composite)}");
        var body = await S3Fidelity.GetBytes(s3, bucket, dest);
        Ensure(body.SequenceEqual(data), $"the completed object is {body.Length} bytes, expected {data.Length}");
    }
}
