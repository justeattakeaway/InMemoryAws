// Translated from behavioral/s3/check_s3_head_object_sibling_bucket_folder_key_rejected_not_found.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3BucketCompare;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-head-object-sibling-bucket-folder-key-rejected-not-found</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3HeadObjectSiblingBucketFolderKeyRejectedNotFound
{
    private const string Unexpected = "the call succeeded where real AWS rejects it";

    /// <summary>
    /// HeadObject for the first bucket's folder key in the second bucket fails with the bare code
    /// "404" (a bodiless HEAD cannot carry NoSuchKey); the second bucket's own key resolves.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-head-object-sibling-bucket-folder-key-rejected-not-found")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var b1 = await Bucket(ctx, "sim2real-scn-nf1-");
        var b2 = await Bucket(ctx, "sim2real-scn-nf2-");
        await Put(s3, b1, Dir1 + Leaf, Body);
        await Put(s3, b2, Dir2 + Leaf, Body);

        var control = await S3Fidelity.HeadObject(s3, b2, Dir2 + Leaf);
        Ensure(control.ContentLength == 14, $"the control key must resolve; got ContentLength={Py.Repr(control.ContentLength)}");

        var (code, message) = await S3Fidelity.ClientError(() => S3Fidelity.HeadObject(s3, b2, Dir1 + Leaf), Unexpected);
        Ensure(
            code == "404",
            $"{Py.Repr(Dir1 + Leaf)} lives only in the first bucket; HeadObject on the second must fail with the bare 404 code, got {Py.Repr(code)}");
        Ensure(message == "Not Found", $"a bodiless HeadObject 404 carries only the HTTP reason phrase; got {Py.Repr(message)}");
        (code, message) = await S3Fidelity.ClientError(() => S3Fidelity.GetObject(s3, b2, Dir1 + Leaf), Unexpected);
        Ensure(code == "NoSuchKey", $"GetObject's error body names NoSuchKey; got {Py.Repr(code)}");
        Ensure(message == "The specified key does not exist.", $"NoSuchKey must carry S3's own message; got {Py.Repr(message)}");
        Ensure(
            (await ListAll(s3, b2)).Select(o => o.Key).SequenceEqual([Dir2 + Leaf]),
            "the failed reads must not have created anything in the second bucket");
    }
}
