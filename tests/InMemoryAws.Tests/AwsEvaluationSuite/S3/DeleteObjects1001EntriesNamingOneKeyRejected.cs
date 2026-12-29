// Translated from behavioral/s3/check_delete_objects_1001_entries_naming_one_key_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.delete-objects-1001-entries-naming-one-key-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteObjects1001EntriesNamingOneKeyRejected
{
    private const string Check = "delete-objects-1001-entries-naming-one-key-rejected";
    private const string Key = "inbox/message.eml";
    private const int Limit = 1000;

    private static async Task<bool> Present(IAmazonS3 s3, string bucket)
    {
        var error = await FidelityContext.CaptureError(() => s3.GetObjectMetadataAsync(bucket, Key));
        return error is null || ((int)error.StatusCode == 404 ? false : throw error.Exception);
    }

    /// <summary>
    /// DeleteObjects counts the entries it is sent, not the distinct keys: 1001 entries naming one
    /// key are refused as MalformedXML and delete nothing, while 1000 such entries delete the key.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_DeleteObjects.html
    /// </summary>
    [Test]
    [DisplayName("s3.delete-objects-1001-entries-naming-one-key-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-cap1k-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        await S3BucketCompare.Put(s3, bucket, Key, "kept until the accepted batch"u8.ToArray());
        Ensure(await Present(s3, bucket), $"{Py.Repr(Key)} is not readable after its put");

        var got = await S3Fidelity.ErrorPair(
            () => S3Fidelity.DeleteKeys(s3, bucket, Enumerable.Repeat(Key, Limit + 1)), "expected the request to be refused, it succeeded");
        Ensure(
            got == ("MalformedXML", "The XML you provided was not well-formed or did not validate against our published schema"),
            $"1001 entries for one key drew {S3Fidelity.Repr(got)}");
        Ensure(await Present(s3, bucket), "the refused batch still deleted the key");

        var answer = await S3Fidelity.DeleteKeys(s3, bucket, Enumerable.Repeat(Key, Limit));
        Ensure(S3VersionedBatchDeletes.NoErrors(answer), $"1000 entries drew errors: {S3Fidelity.DeleteErrorsRepr(answer)}");
        var keys = S3Fidelity.DeletedKeys(answer);
        Ensure(keys.SequenceEqual([Key]), $"1000 entries for one key reported {keys.Count} deletions");
        Ensure(!await Present(s3, bucket), "the accepted batch left the key readable");
    }
}
