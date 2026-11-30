// Translated from behavioral/s3/check_copy_object_foreign_expected_source_bucket_owner_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.copy-object-foreign-expected-source-bucket-owner-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CopyObjectForeignExpectedSourceBucketOwnerRejected
{
    private const string Check = "copy-object-foreign-expected-source-bucket-owner-rejected";

    /// <summary>A documentation account id: never the owner of a bucket this check creates.</summary>
    private const string ForeignAccount = "111122223333";

    private static readonly byte[] SourceBody = "source object for an owner-conditioned copy\n"u8.ToArray();

    /// <summary>
    /// CopyObject naming a source-bucket owner other than the real one is refused with 403 and
    /// writes nothing, while the same copy naming the real owner lands the source bytes.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_CopyObject.html
    /// </summary>
    [Test]
    [DisplayName("s3.copy-object-foreign-expected-source-bucket-owner-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var source = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-eso-src-");
        var target = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-eso-dst-");
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = source, Key = "origin.txt", InputStream = new MemoryStream(SourceBody) });

        // Positive control: the real owner on both sides.
        await s3.CopyObjectAsync(Copy(source, target, "control.txt", ctx.Account, ctx.Account));
        var control = await S3Fidelity.GetBytes(s3, target, "control.txt");
        Ensure(control.SequenceEqual(SourceBody), $"the owner-matched copy read back {Py.Repr(control)}");

        // Break one thing: the expected source owner is another account.
        var got = await S3Fidelity.ErrorPair(() => s3.CopyObjectAsync(Copy(source, target, "refused.txt", ForeignAccount, ctx.Account)), "expected a refusal, but the call succeeded");
        Ensure(got == ("AccessDenied", "Access Denied"), $"a copy expecting a foreign source owner answered {S3Fidelity.Repr(got)}, not ('AccessDenied', 'Access Denied')");
        var absent = await S3Fidelity.HeadErrorPair(() => s3.GetObjectMetadataAsync(target, "refused.txt"), "expected a refusal, but the call succeeded");
        Ensure(absent.Code == "404", $"the refused copy left something at refused.txt: {S3Fidelity.Repr(absent)}");
        var src = await S3Fidelity.GetBytes(s3, source, "origin.txt");
        Ensure(src.SequenceEqual(SourceBody), $"the refused copy disturbed the source object: {Py.Repr(src)}");

        // Restore: the identical copy with the real source owner succeeds.
        await s3.CopyObjectAsync(Copy(source, target, "refused.txt", ctx.Account, ctx.Account));
        var landed = await S3Fidelity.GetBytes(s3, target, "refused.txt");
        Ensure(landed.SequenceEqual(SourceBody), $"the restored copy read back {Py.Repr(landed)}");
    }

    private static CopyObjectRequest Copy(string source, string target, string key, string expectedSourceOwner, string expectedOwner) => new()
    {
        SourceBucket = source,
        SourceKey = "origin.txt",
        DestinationBucket = target,
        DestinationKey = key,
        ExpectedSourceBucketOwner = expectedSourceOwner,
        ExpectedBucketOwner = expectedOwner,
    };
}
