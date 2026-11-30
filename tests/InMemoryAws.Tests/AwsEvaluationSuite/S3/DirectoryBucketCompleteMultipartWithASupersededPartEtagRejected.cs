// Translated from behavioral/s3/check_directory_bucket_complete_multipart_with_a_superseded_part_etag_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.directory-bucket-complete-multipart-with-a-superseded-part-etag-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DirectoryBucketCompleteMultipartWithASupersededPartEtagRejected
{
    /// <summary>Zone IDs are physical and the same in every account; these host S3 Express One Zone.</summary>
    private static readonly Dictionary<string, string[]> ZoneIdsByRegion = new(StringComparer.Ordinal)
    {
        ["us-west-2"] = ["usw2-az1", "usw2-az3", "usw2-az4"],
        ["us-east-1"] = ["use1-az4", "use1-az5", "use1-az6"],
        ["us-east-2"] = ["use2-az1", "use2-az2"],
        ["eu-west-1"] = ["euw1-az1", "euw1-az3"],
        ["ap-northeast-1"] = ["apne1-az1", "apne1-az4"],
    };

    private const int Mib = 1024 * 1024;

    /// <summary>A non-final part must be at least 5 MiB.</summary>
    private static readonly byte[] FirstDraft = S3Fidelity.Repeat('1', 5 * Mib);

    private static readonly byte[] SecondDraft = S3Fidelity.Repeat('2', 5 * Mib);

    private static readonly byte[] Tail = S3Fidelity.RepeatText("closing-part-bytes", 64);

    private const string Key = "uploads/assembled.bin";

    /// <summary>
    /// On a directory bucket each UploadPart answer carries an ETag naming that upload of the part:
    /// re-uploading part 1 replaces it, completing with the replaced ETag is refused, the current one succeeds.
    /// </summary>
    [Test]
    [DisplayName("s3.directory-bucket-complete-multipart-with-a-superseded-part-etag-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        Ensure(ZoneIdsByRegion.TryGetValue(ctx.Region, out var zones), $"no S3 Express One Zone zone IDs listed for region {Py.Repr(ctx.Region)}");
        var (bucket, _) = await S3Fidelity.CreateDirectoryBucket(ctx, ctx.S3Control, FidelityContext.UniqueName("sim2real-mpe"), zones);

        var uploadId = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = Key })).UploadId;
        ctx.OnCleanup(S3Fidelity.AbortUnlessGone(s3, bucket, Key, uploadId));

        var firstEtag = await S3Fidelity.UploadPartETag(s3, bucket, Key, uploadId, 1, FirstDraft);
        var secondEtag = await S3Fidelity.UploadPartETag(s3, bucket, Key, uploadId, 1, SecondDraft);
        var tailEtag = await S3Fidelity.UploadPartETag(s3, bucket, Key, uploadId, 2, Tail);
        Ensure(
            !string.IsNullOrEmpty(firstEtag) && !string.IsNullOrEmpty(secondEtag) && !string.IsNullOrEmpty(tailEtag),
            $"UploadPart answered an empty ETag: {Py.Repr(firstEtag)}, {Py.Repr(secondEtag)}, {Py.Repr(tailEtag)}");
        Ensure(firstEtag != secondEtag, $"two uploads of part 1 with different bytes answered the same ETag {Py.Repr(firstEtag)}");

        var listed = (await s3.ListPartsAsync(new ListPartsRequest { BucketName = bucket, Key = Key, UploadId = uploadId })).Parts ?? [];
        var seen = listed.ToDictionary(p => p.PartNumber ?? 0, p => (p.ETag, p.Size ?? 0));
        var want = new Dictionary<int, (string, long)> { [1] = (secondEtag, SecondDraft.Length), [2] = (tailEtag, Tail.Length) };
        Ensure(
            seen.Count == want.Count && want.All(w => seen.TryGetValue(w.Key, out var s) && s == w.Value),
            $"ListParts showed {Describe(seen)}, expected the latest upload of each part {Describe(want)}");

        var got = await S3Fidelity.ClientError(
            () => S3Fidelity.Complete(s3, bucket, Key, uploadId, S3Fidelity.Part(1, firstEtag), S3Fidelity.Part(2, tailEtag)),
            "expected a refusal, the call succeeded");
        var expected = (
            "InvalidPart",
            "One or more of the specified parts could not be found. The part might not have been uploaded, " +
            "or the specified entity tag might not have matched the part's entity tag.");
        Ensure(got == expected, $"completing with the replaced part-1 ETag answered {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(expected)}");

        var head = await FidelityContext.CaptureError(() => s3.GetObjectMetadataAsync(bucket, Key));
        var early = head is null ? "<object>" : S3Fidelity.Botocore(head).Code;
        Ensure(early == "404", $"after the refused completion HeadObject answered {Py.Repr(early)}, expected a 404");
        var stillOpen = ((await s3.ListPartsAsync(new ListPartsRequest { BucketName = bucket, Key = Key, UploadId = uploadId })).Parts ?? []).Select(p => p.PartNumber).ToList();
        Ensure(stillOpen.SequenceEqual([1, 2]), $"the refused completion changed the open upload's parts to {Py.Repr(stillOpen)}");

        await S3Fidelity.Complete(s3, bucket, Key, uploadId, S3Fidelity.Part(1, secondEtag), S3Fidelity.Part(2, tailEtag));
        var body = await S3Fidelity.GetBytes(s3, bucket, Key);
        Ensure(
            body.SequenceEqual([.. SecondDraft, .. Tail]),
            $"the completed object is {body.Length} bytes starting {Py.Repr(body.Take(4).ToArray())}; expected the second draft of " +
            $"part 1 then part 2 ({SecondDraft.Length + Tail.Length} bytes starting b'2222')");
    }

    private static string Describe(IReadOnlyDictionary<int, (string ETag, long Size)> parts) =>
        "{" + string.Join(", ", parts.OrderBy(p => p.Key).Select(p => $"{p.Key}: ({Py.Repr(p.Value.ETag)}, {p.Value.Size})")) + "}";
}
