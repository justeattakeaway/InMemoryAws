// Translated from behavioral/s3/check_create_bucket_unknown_namespace_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.create-bucket-unknown-namespace-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateBucketUnknownNamespaceRejected
{
    /// <summary>
    /// CreateBucket refuses an x-amz-bucket-namespace value other than global or account-regional
    /// and creates nothing; the same name with the global namespace is created and holds an object.
    /// </summary>
    [Test]
    [DisplayName("s3.create-bucket-unknown-namespace-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = FidelityContext.UniqueName("sim2real-bktns-");
        // Registered first: a wrongly accepted create must not leak the bucket.
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDelete(s3, bucket));

        var regional = S3Fidelity.CreateBucketRequest(ctx, bucket); // us-east-1 takes no LocationConstraint
        regional.BucketNamespace = new BucketNamespace("regional");
        var got = await S3Fidelity.ErrorPair(() => s3.PutBucketAsync(regional), "the call was expected to be refused but returned a response");
        (string?, string?) expected = ("InvalidNamespaceHeader",
            "The x-amz-bucket-namespace header value regional is not valid. Only account-regional or global is supported.");
        Ensure(got == expected, $"BucketNamespace 'regional' was refused with {S3Fidelity.Repr(got)}");

        var absent = await S3Fidelity.HeadErrorPair(() => s3.HeadBucketAsync(new HeadBucketRequest { BucketName = bucket }), "the call was expected to be refused but returned a response");
        Ensure(absent.Code == "404", $"the refused create left a bucket: HeadBucket gave {S3Fidelity.Repr(absent)}");

        var global = S3Fidelity.CreateBucketRequest(ctx, bucket);
        global.BucketNamespace = new BucketNamespace("global");
        await s3.PutBucketAsync(global);
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "probe.txt", InputStream = new MemoryStream("namespace global"u8.ToArray()) });
        var body = await S3Fidelity.GetBytes(s3, bucket, "probe.txt");
        Ensure(body.AsSpan().SequenceEqual("namespace global"u8), $"the global-namespace bucket returned {Py.Repr(body)}");
        var where = await S3Fidelity.BucketLocation(s3, bucket);
        var expectedRegion = ctx.Region == "us-east-1" ? null : ctx.Region;
        Ensure(where == expectedRegion, $"GetBucketLocation reports {Py.Repr(where)}, expected {Py.Repr(expectedRegion)}");
    }
}
