// Translated from behavioral/s3/check_directory_bucket_website_configuration_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.directory-bucket-website-configuration-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DirectoryBucketWebsiteConfigurationRejected
{
    /// <summary>
    /// Directory buckets do not host static websites: PutBucketWebsite and GetBucketWebsite are
    /// refused on one, while the same configuration round-trips on a general purpose bucket.
    /// </summary>
    [Test]
    [DisplayName("s3.directory-bucket-website-configuration-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var ctl = ctx.S3Control;
        var general = await S3Fidelity.CreateBucket(ctx, "sim2real-gpsite-");
        await s3.PutBucketWebsiteAsync(new PutBucketWebsiteRequest { BucketName = general, WebsiteConfiguration = Site() });
        ctx.OnCleanup(() => FidelityContext.CaptureError(() => s3.DeleteBucketWebsiteAsync(general)));
        var site = (await s3.GetBucketWebsiteAsync(new GetBucketWebsiteRequest { BucketName = general })).WebsiteConfiguration;
        Ensure(site?.IndexDocumentSuffix == "home.html", $"general purpose bucket website index read back as {Py.Repr(site?.IndexDocumentSuffix)}");
        Ensure(site?.ErrorDocument == "missing.html", $"general purpose bucket website error document read back as {Py.Repr(site?.ErrorDocument)}");

        var (directory, _) = await S3Fidelity.FirstZoneDirectoryBucket(ctx, "sim2real-dirsite-");
        var (putCode, putMessage) = await S3Fidelity.ErrorPair(
            () => ctl.PutBucketWebsiteAsync(new PutBucketWebsiteRequest { BucketName = directory, WebsiteConfiguration = Site() }),
            "the call was expected to be refused but returned a success");
        Ensure(putCode == "NotImplemented", $"PutBucketWebsite on a directory bucket gave {Py.Repr(putCode)}");
        Ensure(
            putMessage == "The information you provided implies functionality that is not implemented.",
            $"PutBucketWebsite on a directory bucket said {Py.Repr(putMessage)}");

        var (getCode, getMessage) = await S3Fidelity.ErrorPair(
            () => ctl.GetBucketWebsiteAsync(new GetBucketWebsiteRequest { BucketName = directory }),
            "the call was expected to be refused but returned a success");
        Ensure(getCode == "MethodNotAllowed", $"GetBucketWebsite on a directory bucket gave {Py.Repr(getCode)}");
        Ensure(getMessage == "The specified method is not allowed against this resource.", $"GetBucketWebsite on a directory bucket said {Py.Repr(getMessage)}");

        var names = await S3Fidelity.DirectoryBucketNames(ctl);
        Ensure(names.Contains(directory), $"the refused directory bucket is missing from ListDirectoryBuckets ({names.Count} listed)");
    }

    private static WebsiteConfiguration Site() => new() { IndexDocumentSuffix = "home.html", ErrorDocument = "missing.html" };
}
