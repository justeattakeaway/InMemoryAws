// Translated from behavioral/s3/check_create_bucket_unlisted_bucket_type_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.create-bucket-unlisted-bucket-type-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateBucketUnlistedBucketTypeRejected
{
    private const string SchemaRefusal = "The XML you provided was not well-formed or did not validate against our published schema";

    /// <summary>
    /// CreateBucket refuses a Bucket.Type outside its enum with MalformedXML and creates nothing,
    /// while the same request without the Bucket element creates a usable bucket.
    /// </summary>
    [Test]
    [DisplayName("s3.create-bucket-unlisted-bucket-type-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;

        var refusedName = FidelityContext.UniqueName("sim2real-cbtype-");
        var refused = S3Fidelity.CreateBucketRequest(ctx, refusedName);
        refused.PutBucketConfiguration ??= new PutBucketConfiguration();
        refused.PutBucketConfiguration.BucketInfo = new BucketInfo { Type = new BucketType("GeneralPurpose") };
        var error = await FidelityContext.CaptureError(() => s3.PutBucketAsync(refused));
        if (error is null)
        {
            ctx.OnCleanup(() => S3Fidelity.EmptyAndDelete(s3, refusedName));
            throw Fail("CreateBucket with an unlisted bucket type was accepted");
        }

        var (code, message) = (error.Code, error.Message);
        Ensure((code, message) == ("MalformedXML", SchemaRefusal), $"expected MalformedXML with the schema message, got {Py.Repr(code)}: {Py.Repr(message)}");

        var headError = await FidelityContext.CaptureError(() => s3.HeadBucketAsync(new HeadBucketRequest { BucketName = refusedName }));
        var absent = headError is null ? null : S3Fidelity.HeadError(headError).Code;
        Ensure(absent == "404", $"the refused bucket name should not exist; HeadBucket gave {Py.Repr(absent)}");

        var control = FidelityContext.UniqueName("sim2real-cbtype-");
        var created = await s3.PutBucketAsync(S3Fidelity.CreateBucketRequest(ctx, control));
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDelete(s3, control));
        Ensure((int)created.HttpStatusCode == 200, $"control CreateBucket answered {(int)created.HttpStatusCode}");

        await s3.PutObjectAsync(new PutObjectRequest { BucketName = control, Key = "probe.txt", InputStream = new MemoryStream("bucket-type-control"u8.ToArray()) });
        var body = await S3Fidelity.GetBytes(s3, control, "probe.txt");
        Ensure(body.AsSpan().SequenceEqual("bucket-type-control"u8), $"control bucket returned {Py.Repr(body)} for its object");

        var located = await S3Fidelity.BucketLocation(s3, control);
        var expected = ctx.Region == "us-east-1" ? null : ctx.Region;
        Ensure(located == expected, $"control bucket location {Py.Repr(located)}, expected {Py.Repr(expected)}");
    }
}
