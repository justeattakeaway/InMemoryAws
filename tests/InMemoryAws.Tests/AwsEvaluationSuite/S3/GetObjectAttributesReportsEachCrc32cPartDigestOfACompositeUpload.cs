// Translated from behavioral/s3/check_get_object_attributes_reports_each_crc32c_part_digest_of_a_composite_upload.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.get-object-attributes-reports-each-crc32c-part-digest-of-a-composite-upload</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetObjectAttributesReportsEachCrc32cPartDigestOfACompositeUpload
{
    private const string Check = "get-object-attributes-reports-each-crc32c-part-digest-of-a-composite-upload";
    private const int Mib = 1024 * 1024;

    /// <summary>The names of the digests an <c>ObjectParts</c> entry carries besides its CRC32C.</summary>
    private static IEnumerable<string> ForeignDigests(ObjectPart part) =>
        new (string Name, string? Value)[]
        {
            ("ChecksumCRC32", part.ChecksumCRC32),
            ("ChecksumCRC64NVME", part.ChecksumCRC64NVME),
            ("ChecksumMD5", part.ChecksumMD5),
            ("ChecksumSHA1", part.ChecksumSHA1),
            ("ChecksumSHA256", part.ChecksumSHA256),
            ("ChecksumSHA512", part.ChecksumSHA512),
            ("ChecksumXXHASH128", part.ChecksumXXHASH128),
            ("ChecksumXXHASH3", part.ChecksumXXHASH3),
            ("ChecksumXXHASH64", part.ChecksumXXHASH64),
        }.Where(d => d.Value is not null).Select(d => d.Name);

    /// <summary>
    /// A COMPOSITE CRC32C multipart object lists each part's CRC-32C and size in ObjectParts; its
    /// checksum, the CRC-32C of the joined part digests, has no part-count suffix in
    /// GetObjectAttributes and a "-2" suffix on HeadObject.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/checking-object-integrity-upload.html
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_GetObjectAttributes.html
    /// </summary>
    [Test]
    [DisplayName("s3.get-object-attributes-reports-each-crc32c-part-digest-of-a-composite-upload")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-c32cparts-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        const string key = "archive/segments.dat";
        byte[] segment = [.. "segment-one:"u8, .. Enumerable.Range(0, 200).Select(i => (byte)i)];
        var first = new byte[5 * Mib];
        for (var i = 0; i < first.Length; i++)
        {
            first[i] = segment[i % segment.Length];
        }

        var second = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("segment-two tail ", 700)));
        byte[][] parts = [first, second];
        var digests = parts.Select(S3Fidelity.Crc32CB64).ToArray();
        Ensure(digests[0] != digests[1], "the two parts share a CRC-32C; choose other bytes");

        var created = await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest
        {
            BucketName = bucket,
            Key = key,
            ChecksumAlgorithm = ChecksumAlgorithm.CRC32C,
            ChecksumType = ChecksumType.COMPOSITE,
        });
        var uploadId = created.UploadId;
        Ensure(uploadId is { Length: >= 1 and <= 2048 }, $"CreateMultipartUpload answered UploadId={Py.Repr(uploadId)}, want a non-empty opaque token");
        ctx.OnCleanup(S3Fidelity.AbortUnlessGone(s3, bucket, key, uploadId));
        var opened = (created.ChecksumAlgorithm?.Value, created.ChecksumType?.Value);
        Ensure(opened == ("CRC32C", "COMPOSITE"), $"CreateMultipartUpload answered {Py.Repr(opened)}");

        var finished = new List<PartETag>();
        for (var number = 1; number <= parts.Length; number++)
        {
            var digest = digests[number - 1];
            var sent = await s3.UploadPartAsync(new UploadPartRequest
            {
                BucketName = bucket,
                Key = key,
                UploadId = uploadId,
                PartNumber = number,
                InputStream = new MemoryStream(parts[number - 1]),
                ChecksumCRC32C = digest,
            });
            Ensure(
                sent.ChecksumCRC32C == digest,
                $"UploadPart {number} answered ChecksumCRC32C={Py.Repr(sent.ChecksumCRC32C)}, its bytes give {Py.Repr(digest)}");
            finished.Add(new PartETag { PartNumber = number, ETag = sent.ETag, ChecksumCRC32C = digest });
        }

        await S3Fidelity.Complete(s3, bucket, key, uploadId, [.. finished]);

        var attrs = await s3.GetObjectAttributesAsync(new GetObjectAttributesRequest
        {
            BucketName = bucket,
            Key = key,
            ObjectAttributes = [ObjectAttributes.ObjectParts, ObjectAttributes.Checksum, ObjectAttributes.ObjectSize],
        });
        var joined = S3Fidelity.Crc32CB64([.. digests.SelectMany(Convert.FromBase64String)]);
        var got = (attrs.Checksum?.ChecksumCRC32C, attrs.Checksum?.ChecksumType?.Value, attrs.ObjectSize);
        var want = (joined, "COMPOSITE", (long?)(first.Length + second.Length));
        Ensure(got == want, $"GetObjectAttributes Checksum/ObjectSize answered {Py.Repr(got)}, want {Py.Repr(want)}");
        var head = await S3Fidelity.HeadObject(s3, bucket, key, r => r.ChecksumMode = ChecksumMode.ENABLED);
        Ensure(
            head.ChecksumCRC32C == $"{joined}-{parts.Length}",
            $"HeadObject answered ChecksumCRC32C={Py.Repr(head.ChecksumCRC32C)}, want {Py.Repr($"{joined}-{parts.Length}")}");

        var listing = attrs.ObjectParts;
        Ensure(listing?.TotalPartsCount == parts.Length, $"ObjectParts TotalPartsCount is {Py.Repr(listing?.TotalPartsCount)}, want {parts.Length}");
        var listed = listing?.Parts ?? [];
        var seen = listed.Select(p => (p.PartNumber, p.Size, p.ChecksumCRC32C)).ToList();
        var expect = parts.Select((b, i) => ((int?)(i + 1), (long?)b.Length, digests[i])).ToList();
        Ensure(seen.SequenceEqual(expect), $"ObjectParts listed {Py.Repr(seen)}, want {Py.Repr(expect)}");
        var foreign = listed.SelectMany(ForeignDigests).Order(StringComparer.Ordinal).ToList();
        Ensure(foreign.Count == 0, $"ObjectParts reported digests of other algorithms: {Py.Repr(foreign)}");

        var whole = await S3Fidelity.GetBytes(s3, bucket, key);
        Ensure(
            whole.SequenceEqual(first.Concat(second)),
            $"GetObject returned {whole.Length} bytes that differ from the {first.Length + second.Length} uploaded");
    }
}
