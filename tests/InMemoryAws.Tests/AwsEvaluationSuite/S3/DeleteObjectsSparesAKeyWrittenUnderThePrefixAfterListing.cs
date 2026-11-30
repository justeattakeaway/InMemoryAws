// Translated from behavioral/s3/check_delete_objects_spares_a_key_written_under_the_prefix_after_listing.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.delete-objects-spares-a-key-written-under-the-prefix-after-listing</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteObjectsSparesAKeyWrittenUnderThePrefixAfterListing
{
    private const string Check = "delete-objects-spares-a-key-written-under-the-prefix-after-listing";
    private const string Prefix = "season/";
    private const string Late = Prefix + "late.txt";
    private const string Never = Prefix + "never-written.txt";
    private const string Outside = "elsewhere/kept.txt";

    private static readonly (string Key, string Body)[] Listed = [(Prefix + "alpha.txt", "alpha"), (Prefix + "beta.txt", "beta"), (Prefix + "deep/gamma.txt", "gamma")];

    /// <summary>
    /// DeleteObjects removes exactly the keys it names: an object written under the same prefix
    /// after the listing survives, a never-written key is reported deleted, and other prefixes stay.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_DeleteObjects.html
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/using-folders.html
    /// </summary>
    [Test]
    [DisplayName("s3.delete-objects-spares-a-key-written-under-the-prefix-after-listing")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-behav-delsel-");
        foreach (var (key, body) in Listed)
        {
            await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = body });
        }

        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Outside, ContentBody = "outside" });
        var listed = await KeysUnder(s3, bucket, Prefix);
        var expected = Listed.Select(l => l.Key).Order(StringComparer.Ordinal).ToList();
        Ensure(listed.SequenceEqual(expected), $"the prefix listed {Py.Repr(listed)}, expected {Py.Repr(expected)}");

        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Late, ContentBody = "written after the listing" });
        List<string> named = [.. listed, Never];
        var answer = await S3Fidelity.DeleteKeys(s3, bucket, named);
        var deleted = S3Fidelity.DeletedKeys(answer);
        var sortedNamed = named.Order(StringComparer.Ordinal).ToList();
        Ensure(deleted.SequenceEqual(sortedNamed), $"DeleteObjects reported {Py.Repr(deleted)} deleted, expected every named key {Py.Repr(sortedNamed)}");
        Ensure((answer.DeleteErrors ?? []).Count == 0, $"DeleteObjects reported per-key errors {S3Fidelity.DeleteErrorsRepr(answer)}");

        var remaining = await KeysUnder(s3, bucket, Prefix);
        Ensure(remaining.SequenceEqual([Late]), $"after the delete the prefix lists {Py.Repr(remaining)}, expected only the later key [{Py.Repr(Late)}]");
        var lateBody = await S3Fidelity.GetBytes(s3, bucket, Late);
        Ensure(lateBody.SequenceEqual("written after the listing"u8.ToArray()), $"the later key reads back {Py.Repr(lateBody)}");
        var outsideBody = await S3Fidelity.GetBytes(s3, bucket, Outside);
        Ensure(outsideBody.SequenceEqual("outside"u8.ToArray()), $"the key outside the prefix reads back {Py.Repr(outsideBody)}");
        const string gone = Prefix + "alpha.txt";
        var got = await S3Fidelity.ErrorPair(() => s3.GetObjectAsync(bucket, gone), "expected the call to be refused, but it succeeded");
        Ensure(got == ("NoSuchKey", "The specified key does not exist."), $"reading a deleted key gave {S3Fidelity.Repr(got)}");
        var never = await S3Fidelity.HeadErrorPair(() => s3.GetObjectMetadataAsync(bucket, Never), "expected the call to be refused, but it succeeded");
        Ensure(never == ("404", "Not Found"), $"the never-written key answered HEAD with {S3Fidelity.Repr(never)}, expected ('404', 'Not Found')");
    }

    private static async Task<List<string>> KeysUnder(IAmazonS3 s3, string bucket, string prefix) =>
        (await S3CoreFidelity.ListAllKeys(s3, bucket, prefix)).Order(StringComparer.Ordinal).ToList();
}
