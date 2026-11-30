// Translated from behavioral/s3/check_delimiter_listing_of_the_seeded_estate_names_its_one_subdirectory.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.delimiter-listing-of-the-seeded-estate-names-its-one-subdirectory</summary>
[Category("AwsEvaluationSuite")]
public sealed class DelimiterListingOfTheSeededEstateNamesItsOneSubdirectory
{
    private const string Check = "delimiter-listing-of-the-seeded-estate-names-its-one-subdirectory";

    /// <summary>The estate's one seeded object; the subdirectory is derived from its key.</summary>
    private const string EstateKey = "documents/sample.txt";

    private static readonly byte[] EstateBody = "Hello world!!."u8.ToArray();

    /// <summary>
    /// A Delimiter='/' listing of a bucket holding one nested object rolls it up into one prefix.
    /// The object is omitted from Contents, KeyCount counts the rolled-up prefix rather than a key,
    /// and the prefix then leads back to the object's own bytes.
    /// </summary>
    [Test]
    [DisplayName("s3.delimiter-listing-of-the-seeded-estate-names-its-one-subdirectory")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-subdir-", s3);
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = bucket, TagSet = [new Tag { Key = "sim2real:check", Value = Check }] });
        await S3Fidelity.SetVersioning(s3, bucket, VersionStatus.Enabled);
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = EstateKey, InputStream = new MemoryStream(EstateBody) });

        var resp = await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, Delimiter = "/" });
        var subdirs = resp.CommonPrefixes ?? [];
        Ensure(
            subdirs.SequenceEqual(["documents/"]),
            $"a Delimiter='/' listing of a bucket holding only {Py.Repr(EstateKey)} reported prefixes {Py.Repr(subdirs)}, expected exactly ['documents/']");
        var keys = Keys(resp);
        Ensure(keys.Count == 0, $"the only object lives under documents/, so no key belongs at the root; got {Py.Repr(keys)}");
        Ensure(resp.KeyCount == 1, $"KeyCount must count the rolled-up prefix (1 prefix + 0 keys); got {Py.Repr(resp.KeyCount)}");
        Ensure(resp.IsTruncated == false, $"a 1-entry listing reported IsTruncated={Py.Repr(resp.IsTruncated)}");
        Ensure(resp.Delimiter == "/", $"the response echoes Delimiter={Py.Repr(resp.Delimiter)}");

        // The derived prefix leads back to the object: listing under it yields the key and its bytes.
        var inner = await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, Prefix = subdirs[0], Delimiter = "/" });
        Ensure(Keys(inner).SequenceEqual([EstateKey]), $"listing under {Py.Repr(subdirs[0])} returned keys {Py.Repr(Keys(inner))}, expected [{Py.Repr(EstateKey)}]");
        Ensure((inner.CommonPrefixes ?? []).Count == 0, $"documents/ has no sub-subdirectory; got {Py.Repr(inner.CommonPrefixes ?? [])}");
        var body = await S3Fidelity.GetBytes(s3, bucket, Keys(inner)[0]);
        Ensure(body.SequenceEqual(EstateBody), $"the listed object holds {Py.Repr(body)}, expected {Py.Repr(EstateBody)}");
    }

    /// <summary>The object keys of one listing page, in the order the service returned them.</summary>
    private static List<string> Keys(ListObjectsV2Response response) => [.. (response.S3Objects ?? []).Select(o => o.Key)];
}
