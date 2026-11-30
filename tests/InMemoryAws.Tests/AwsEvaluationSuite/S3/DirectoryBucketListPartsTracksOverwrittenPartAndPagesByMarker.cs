// Translated from behavioral/s3/check_directory_bucket_list_parts_tracks_overwritten_part_and_pages_by_marker.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using System.Text.RegularExpressions;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.directory-bucket-list-parts-tracks-overwritten-part-and-pages-by-marker</summary>
[Category("AwsEvaluationSuite")]
public sealed partial class DirectoryBucketListPartsTracksOverwrittenPartAndPagesByMarker
{
    private const string Key = "assembled/object.bin";

    /// <summary>A non-final part's minimum.</summary>
    private static readonly byte[] First = [.. Enumerable.Range(0, 5 * 1024 * 1024).Select(n => (byte)(((n * 31) + 7) % 256))];

    private static readonly byte[] SecondOld = Repeat("superseded-tail:", 64);

    private static readonly byte[] SecondNew = Repeat("replacement-tail:", 90);

    /// <summary>
    /// On a directory bucket ListParts reports the latest bytes sent for a re-uploaded part number,
    /// pages by part-number marker, and the completed object holds exactly the parts it listed.
    /// </summary>
    [Test]
    [DisplayName("s3.directory-bucket-list-parts-tracks-overwritten-part-and-pages-by-marker")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.DirectoryBucket(ctx, ctx.S3Control, "sim2real-dbparts");

        var uploadId = (await s3.InitiateMultipartUploadAsync(bucket, Key)).UploadId;
        Ensure(!string.IsNullOrEmpty(uploadId), $"CreateMultipartUpload returned UploadId {Py.Repr(uploadId)}, want a non-empty string");
        ctx.OnCleanup(S3Fidelity.AbortUnlessGone(s3, bucket, Key, uploadId));

        var etag1 = QuotedEtag(await S3Fidelity.UploadPartETag(s3, bucket, Key, uploadId, 1, First), "UploadPart 1");
        var old2 = QuotedEtag(await S3Fidelity.UploadPartETag(s3, bucket, Key, uploadId, 2, SecondOld), "the first UploadPart 2");
        var new2 = QuotedEtag(await S3Fidelity.UploadPartETag(s3, bucket, Key, uploadId, 2, SecondNew), "the second UploadPart 2");
        Ensure(old2 != new2, $"two different bodies for part 2 returned the same ETag {Py.Repr(new2)}");

        var listing = await s3.ListPartsAsync(new ListPartsRequest { BucketName = bucket, Key = Key, UploadId = uploadId });
        List<(int, long, string)> want = [(1, First.Length, etag1), (2, SecondNew.Length, new2)];
        var got = NumbersSizesEtags(listing);
        Ensure(got.SequenceEqual(want), $"ListParts parts were {Repr(got)}, want the latest upload per number {Repr(want)}");
        Ensure(listing.StorageClass == "EXPRESS_ONEZONE", $"ListParts StorageClass was {Py.Repr(listing.StorageClass)}, want 'EXPRESS_ONEZONE'");
        Ensure(listing.IsTruncated == false, $"a two-part listing reported IsTruncated={Py.Repr(listing.IsTruncated)}");

        var page1 = await s3.ListPartsAsync(new ListPartsRequest { BucketName = bucket, Key = Key, UploadId = uploadId, MaxParts = 1 });
        Ensure(NumbersSizesEtags(page1).SequenceEqual(want[..1]), $"MaxParts=1 returned {Repr(NumbersSizesEtags(page1))}, want {Repr(want[..1])}");
        Ensure(page1.IsTruncated == true, $"MaxParts=1 over two parts reported IsTruncated={Py.Repr(page1.IsTruncated)}");
        var marker = page1.NextPartNumberMarker?.ToString(CultureInfo.InvariantCulture);
        Ensure(marker == "1", $"NextPartNumberMarker after one part was {Py.Repr(page1.NextPartNumberMarker)}, want 1");

        var page2 = await s3.ListPartsAsync(new ListPartsRequest { BucketName = bucket, Key = Key, UploadId = uploadId, PartNumberMarker = marker });
        Ensure(NumbersSizesEtags(page2).SequenceEqual(want[1..]), $"the page after marker {Py.Repr(page1.NextPartNumberMarker)} returned {Repr(NumbersSizesEtags(page2))}, want {Repr(want[1..])}");
        Ensure(page2.IsTruncated == false, $"the final page reported IsTruncated={Py.Repr(page2.IsTruncated)}");

        await S3Fidelity.Complete(s3, bucket, Key, uploadId, [.. want.Select(p => new PartETag(p.Item1, p.Item3))]);
        var body = await S3Fidelity.GetBytes(s3, bucket, Key);
        Ensure(body.Length == First.Length + SecondNew.Length, $"completed object is {body.Length} bytes, want {First.Length + SecondNew.Length}");
        Ensure(
            body.AsSpan().SequenceEqual([.. First, .. SecondNew]),
            $"completed object is not part 1 followed by the replacement part 2 (tail {Py.Repr(body[^24..])})");

        var gotErr = await S3Fidelity.ErrorPair(
            () => s3.ListPartsAsync(new ListPartsRequest { BucketName = bucket, Key = Key, UploadId = uploadId }),
            "ListParts on a completed upload still answered");
        (string?, string?) wantErr = (
            "NoSuchUpload",
            "The specified multipart upload does not exist. The upload ID might be invalid, or the multipart upload might have been aborted or completed.");
        Ensure(gotErr == wantErr, $"ListParts after completion raised {S3Fidelity.Repr(gotErr)}, want {S3Fidelity.Repr(wantErr)}");
    }

    private static byte[] Repeat(string text, int times) => System.Text.Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat(text, times)));

    private static string QuotedEtag(string? etag, string what)
    {
        Ensure(etag is not null && QuotedHex().IsMatch(etag), $"{what} returned ETag {Py.Repr(etag)}, want 32 lowercase hex digits in double quotes");
        return etag;
    }

    private static List<(int, long, string)> NumbersSizesEtags(ListPartsResponse listing) =>
        [.. (listing.Parts ?? []).Select(p => (p.PartNumber ?? 0, p.Size ?? 0, p.ETag))];

    private static string Repr(IEnumerable<(int Number, long Size, string ETag)> parts) =>
        "[" + string.Join(", ", parts.Select(p => $"({p.Number}, {p.Size}, {Py.Repr(p.ETag)})")) + "]";

    [GeneratedRegex("^\"[0-9a-f]{32}\"$", RegexOptions.CultureInvariant)]
    private static partial Regex QuotedHex();
}
