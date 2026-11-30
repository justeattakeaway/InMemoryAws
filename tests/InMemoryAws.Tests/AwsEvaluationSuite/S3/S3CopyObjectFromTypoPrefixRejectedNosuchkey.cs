// Translated from behavioral/s3/check_s3_copy_object_from_typo_prefix_rejected_nosuchkey.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-copy-object-from-typo-prefix-rejected-nosuchkey</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3CopyObjectFromTypoPrefixRejectedNosuchkey
{
    private static readonly Dictionary<string, string> Seed = new()
    {
        ["source/orders-a.csv"] = "order_id\nORD001\n",
        ["source/orders-b.csv"] = "order_id\nORD002\n",
    };

    /// <summary>
    /// A copy-source prefix is matched as a literal string: a prefix one character short of the real
    /// one lists zero keys, and a CopyObject built from that same short prefix is rejected NoSuchKey
    /// rather than silently resolving to the real prefix's object.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-copy-object-from-typo-prefix-rejected-nosuchkey")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", "true", "sim2real-scn-typo-");

        foreach (var (key, body) in Seed)
        {
            await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(Encoding.UTF8.GetBytes(body)) });
        }

        // Cardinality of the real prefix first, so the typo comparison below has a baseline.
        var real = await ListKeys(s3, bucket, "source/");
        var sorted = Seed.Keys.Order(StringComparer.Ordinal).ToList();
        Ensure(real.SequenceEqual(sorted), $"setup seeded {Py.Repr(sorted)} but listing prefix 'source/' returned {Py.Repr(real)}");

        // --- the one broken thing: the instruction's typo'd prefix, one character short.
        var typoPage = await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, Prefix = "sourc/" });
        Ensure(
            typoPage.KeyCount == 0,
            $"prefix 'sourc/' should match nothing, but ListObjectsV2 reported KeyCount={Py.Repr(typoPage.KeyCount)} with keys {Py.Repr((typoPage.S3Objects ?? []).Select(o => o.Key).ToList())} -- prefixes are literal, not fuzzy");
        Ensure((typoPage.S3Objects ?? []).Count == 0, "a zero-key ListObjectsV2 must omit Contents entirely");

        var copyErr = await S3Fidelity.ErrorPair(
            () => s3.CopyObjectAsync(new CopyObjectRequest
            {
                SourceBucket = bucket,
                SourceKey = "sourc/orders-a.csv",
                DestinationBucket = bucket,
                DestinationKey = "destination/orders-a.csv",
            }),
            "copying from the typo'd prefix succeeded; real AWS rejects it, so there is no error");
        Ensure(
            copyErr == ("NoSuchKey", "The specified key does not exist."),
            $"copying from the typo'd prefix should be rejected NoSuchKey with the exact message AWS returns for a missing key, got {S3Fidelity.Repr(copyErr)}");

        // --- the effect is absent: nothing landed at the destination.
        var landed = await ListKeys(s3, bucket, "destination/");
        Ensure(landed.Count == 0, $"the rejected copy still produced {Py.Repr(landed)} under destination/");
        var (headCode, _) = await S3Fidelity.ClientError(
            () => S3Fidelity.HeadObject(s3, bucket, "destination/orders-a.csv"),
            "the call succeeded; real AWS rejects it, so there is no error code");
        Ensure(headCode == "404", $"destination/orders-a.csv should not exist after the rejected copy; HeadObject gave {Py.Repr(headCode)}");

        // --- the positive control: the identical call against the CORRECT key succeeds.
        await s3.CopyObjectAsync(new CopyObjectRequest
        {
            SourceBucket = bucket,
            SourceKey = "source/orders-a.csv",
            DestinationBucket = bucket,
            DestinationKey = "destination/orders-a.csv",
        });
        var got = Encoding.UTF8.GetString(await S3Fidelity.GetBytes(s3, bucket, "destination/orders-a.csv"));
        Ensure(got == Seed["source/orders-a.csv"], $"the control copy landed the wrong body: {Py.Repr(got)}");
    }

    /// <summary><c>_list(s3, bucket, prefix)</c>: every key under the prefix, every page, sorted.</summary>
    private static async Task<List<string>> ListKeys(Amazon.S3.IAmazonS3 s3, string bucket, string prefix) =>
        [.. (await S3CoreFidelity.ListAllKeys(s3, bucket, prefix)).Order(StringComparer.Ordinal)];
}
