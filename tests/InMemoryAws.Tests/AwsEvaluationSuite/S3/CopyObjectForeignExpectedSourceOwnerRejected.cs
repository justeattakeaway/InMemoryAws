// Translated from behavioral/s3/check_copy_object_foreign_expected_source_owner_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.copy-object-foreign-expected-source-owner-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CopyObjectForeignExpectedSourceOwnerRejected
{
    private const string Check = "copy-object-foreign-expected-source-owner-rejected";
    private static readonly byte[] Original = "source bytes guarded by an owner assertion\n"u8.ToArray();

    /// <summary>
    /// CopyObject naming an ExpectedSourceBucketOwner other than the source bucket's owner is
    /// refused with 403 AccessDenied and writes no copy; naming the real owner copies the bytes.
    /// </summary>
    [Test]
    [DisplayName("s3.copy-object-foreign-expected-source-owner-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = FidelityContext.UniqueName("sim2real-cpowner-");
        await s3.PutBucketAsync(S3Fidelity.CreateBucketRequest(ctx, bucket, alwaysLocate: true));
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDelete(s3, bucket));
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = bucket, TagSet = [new Tag { Key = "sim2real", Value = Check }] });
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "origin.bin", InputStream = new MemoryStream(Original) });

        const string stranger = "111122223333"; // the documentation placeholder account
        var error = await S3Fidelity.ExpectError(() => s3.CopyObjectAsync(Copy(bucket, stranger)), "the call should have been refused but returned a response");
        var refused = (error.Code, error.Message, (int)error.StatusCode);
        Ensure(refused == ("AccessDenied", "Access Denied", 403),
            $"a copy expecting another account to own the source answered ({Py.Repr(refused.Code)}, {Py.Repr(refused.Message)}, {refused.Item3}), expected ('AccessDenied', 'Access Denied', 403)");
        var headError = await S3Fidelity.ExpectError(() => s3.GetObjectMetadataAsync(bucket, "mirror.bin"), "the call should have been refused but returned a response");
        var (headCode, headMessage) = S3Fidelity.HeadError(headError);
        Ensure((headCode, headMessage, (int)headError.StatusCode) == ("404", "Not Found", 404),
            $"after the refused copy the destination key answered ({Py.Repr(headCode)}, {Py.Repr(headMessage)}, {(int)headError.StatusCode}), expected a 404");
        var listed = await Keys(s3, bucket);
        Ensure(listed.SequenceEqual(["origin.bin"]), $"the bucket lists {Py.Repr(listed)} after the refusal");

        await s3.CopyObjectAsync(Copy(bucket, ctx.Account));
        var copied = await S3Fidelity.GetBytes(s3, bucket, "mirror.bin");
        Ensure(copied.SequenceEqual(Original), $"the copy naming the true owner holds {Py.Repr(copied)}, expected {Py.Repr(Original)}");
        listed = await Keys(s3, bucket);
        Ensure(listed.SequenceEqual(["mirror.bin", "origin.bin"]), $"the bucket lists {Py.Repr(listed)} after the allowed copy");
    }

    private static CopyObjectRequest Copy(string bucket, string expectedSourceOwner) => new()
    {
        SourceBucket = bucket,
        SourceKey = "origin.bin",
        DestinationBucket = bucket,
        DestinationKey = "mirror.bin",
        ExpectedSourceBucketOwner = expectedSourceOwner,
    };

    private static async Task<List<string>> Keys(IAmazonS3 s3, string bucket) =>
        (await S3CoreFidelity.ListAllKeys(s3, bucket)).Order(StringComparer.Ordinal).ToList();
}
