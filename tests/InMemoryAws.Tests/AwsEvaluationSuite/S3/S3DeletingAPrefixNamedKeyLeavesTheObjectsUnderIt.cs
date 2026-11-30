// Translated from behavioral/s3/check_s3_deleting_a_prefix_named_key_leaves_the_objects_under_it.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-deleting-a-prefix-named-key-leaves-the-objects-under-it</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3DeletingAPrefixNamedKeyLeavesTheObjectsUnderIt
{
    private const string Check = "s3-deleting-a-prefix-named-key-leaves-the-objects-under-it";

    private static readonly Dictionary<string, byte[]> Seeds = new()
    {
        ["mydocuments/sample.txt"] = "Hello, this is a sample text file!"u8.ToArray(),
        ["sample.csv"] = "id,name\n1,alpha\n"u8.ToArray(),
        ["yourdocuments/sample.txt"] = "Another sample text file."u8.ToArray(),
    };

    /// <summary>
    /// DeleteObject on a folder-style name ("mydocuments/") that is no object succeeds and removes
    /// nothing beneath it; the folder leaves a delimiter listing only once its last key is deleted.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-deleting-a-prefix-named-key-leaves-the-objects-under-it")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real-check", Check, "sim2real-pfxdel-");
        foreach (var (key, body) in Seeds)
        {
            await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(body) });
        }

        var resp = await s3.DeleteObjectAsync(bucket, "mydocuments/");
        var status = (int)resp.HttpStatusCode;
        Ensure(status == 204, $"deleting a key that does not exist must answer 204; got {Py.Repr(status)}");

        var flat = ((await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket })).S3Objects ?? []).Select(o => o.Key).ToList();
        Ensure(
            flat.SequenceEqual(Seeds.Keys.Order(StringComparer.Ordinal)),
            $"deleting the folder-style name must leave every key in place; listing is {Py.Repr(flat)}");
        var grouped = await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, Delimiter = "/" });
        var prefixes = grouped.CommonPrefixes ?? [];
        Ensure(prefixes.SequenceEqual(["mydocuments/", "yourdocuments/"]), $"both folders must still roll up as common prefixes; got {Py.Repr(prefixes)}");
        var rootContents = (grouped.S3Objects ?? []).Select(o => o.Key).ToList();
        Ensure(rootContents.SequenceEqual(["sample.csv"]), $"the one key with no delimiter must still be the sole root object; got {Py.Repr(rootContents)}");
        var nested = await S3Fidelity.GetBytes(s3, bucket, "mydocuments/sample.txt");
        Ensure(nested.AsSpan().SequenceEqual(Seeds["mydocuments/sample.txt"]), $"the nested file must still read back; got {Py.Repr(nested)}");

        await s3.DeleteObjectAsync(bucket, "mydocuments/sample.txt");
        var after = await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, Delimiter = "/" });
        var afterPrefixes = after.CommonPrefixes ?? [];
        var contents = (after.S3Objects ?? []).Select(o => o.Key).ToList();
        Ensure(
            afterPrefixes.SequenceEqual(["yourdocuments/"]) && contents.SequenceEqual(["sample.csv"]),
            $"with its only key deleted, mydocuments/ must leave the listing; got CommonPrefixes={Py.Repr(afterPrefixes)}, Contents={Py.Repr(contents)}");

        var got = await S3Fidelity.ErrorPair(
            () => s3.GetObjectAsync(bucket, "mydocuments/sample.txt"),
            "GetObject on the key just deleted must fail; it succeeded instead");
        Ensure(got == ("NoSuchKey", "The specified key does not exist."), $"the deleted key must read back NoSuchKey; got {S3Fidelity.Repr(got)}");
    }
}
