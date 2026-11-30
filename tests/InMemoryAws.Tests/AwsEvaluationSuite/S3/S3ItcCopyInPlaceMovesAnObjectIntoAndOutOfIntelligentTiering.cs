// Translated from behavioral/s3/check_s3_itc_copy_in_place_moves_an_object_into_and_out_of_intelligent_tiering.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-itc-copy-in-place-moves-an-object-into-and-out-of-intelligent-tiering</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3ItcCopyInPlaceMovesAnObjectIntoAndOutOfIntelligentTiering
{
    /// <summary>
    /// CopyObject onto itself with StorageClass INTELLIGENT_TIERING moves an existing object into the class.
    /// The bytes and ETag survive and stay readable at once, and a second in-place copy to STANDARD moves it
    /// back, which Head reports by omitting StorageClass.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-itc-copy-in-place-moves-an-object-into-and-out-of-intelligent-tiering")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-itc-cpy-");
        var put = await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Key, InputStream = new MemoryStream(Body) });
        var before = await s3.GetObjectMetadataAsync(bucket, Key);
        Ensure(
            before.StorageClass is null,
            $"a default PUT lands in STANDARD, which Head omits; got {Py.Repr(before.StorageClass?.Value)}");

        await CopyInPlace(s3, bucket, "INTELLIGENT_TIERING");
        var head = await s3.GetObjectMetadataAsync(bucket, Key);
        var seen = (head.StorageClass?.Value, head.ETag, head.ContentLength);
        Ensure(
            seen == ("INTELLIGENT_TIERING", put.ETag, Body.Length),
            "after the in-place copy Head must report INTELLIGENT_TIERING with the original ETag and size " +
            $"{Py.Repr((put.ETag, Body.Length))}; got {Py.Repr(seen)}");
        using (var got = await s3.GetObjectAsync(bucket, Key))
        {
            var data = await S3Fidelity.ReadBody(got);
            Ensure(
                data.SequenceEqual(Body) && got.StorageClass?.Value == "INTELLIGENT_TIERING",
                $"the moved object must stay readable with its bytes; got {Py.Repr((data, got.StorageClass?.Value))}");
        }

        var listed = await Classes(s3, bucket);
        Ensure(
            listed.Count == 1 && listed.GetValueOrDefault(Key) == "INTELLIGENT_TIERING",
            $"ListObjectsV2 must name the new class; got {Py.Repr(listed)}");

        await CopyInPlace(s3, bucket, "STANDARD");
        var back = await s3.GetObjectMetadataAsync(bucket, Key);
        Ensure(
            back.StorageClass is null,
            $"an in-place copy to STANDARD must move it back, which Head reports by omission; got {Py.Repr(back.StorageClass?.Value)}");
        listed = await Classes(s3, bucket);
        Ensure(
            listed.Count == 1 && listed.GetValueOrDefault(Key) == "STANDARD",
            $"ListObjectsV2 must name STANDARD again; got {Py.Repr(listed)}");
    }

    private const string Key = "documents/report.txt";

    private static readonly byte[] Body = "quarterly report, moved between storage classes in place"u8.ToArray();

    /// <summary><c>s3.copy_object(Bucket=bucket, Key=_KEY, CopySource={"Bucket": bucket, "Key": _KEY}, StorageClass=storageClass)</c>.</summary>
    private static Task<CopyObjectResponse> CopyInPlace(IAmazonS3 s3, string bucket, string storageClass) =>
        s3.CopyObjectAsync(new CopyObjectRequest
        {
            SourceBucket = bucket,
            SourceKey = Key,
            DestinationBucket = bucket,
            DestinationKey = Key,
            StorageClass = new S3StorageClass(storageClass),
        });

    /// <summary><c>{o["Key"]: o["StorageClass"] for o in s3.list_objects_v2(Bucket=bucket).get("Contents") or []}</c>.</summary>
    private static async Task<Dictionary<string, string?>> Classes(IAmazonS3 s3, string bucket) =>
        ((await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket })).S3Objects ?? [])
            .ToDictionary(o => o.Key, o => o.StorageClass?.Value, StringComparer.Ordinal);
}
