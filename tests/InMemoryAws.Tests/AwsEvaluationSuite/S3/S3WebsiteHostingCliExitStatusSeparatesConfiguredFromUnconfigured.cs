// Translated from behavioral/s3/check_s3_website_hosting_cli_exit_status_separates_configured_from_unconfigured.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3Fidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-website-hosting-cli-exit-status-separates-configured-from-unconfigured</summary>
/// <remarks>
/// <c>aws s3api get-bucket-website</c> is this GetBucketWebsite: the CLI exits 0 printing the body,
/// and 254 for a service error, writing
/// <c>\naws: [ERROR]: An error occurred (&lt;Code&gt;) when calling the GetBucketWebsite operation: &lt;Message&gt;\n</c>
/// to stderr. The refusal is read off the wire (the .NET SDK answers a missing configuration as an empty one).
/// </remarks>
[Category("AwsEvaluationSuite")]
public sealed class S3WebsiteHostingCliExitStatusSeparatesConfiguredFromUnconfigured
{
    private const string Check = "s3-website-hosting-cli-exit-status-separates-configured-from-unconfigured";

    /// <summary>
    /// `aws s3api get-bucket-website` exits 0 with the document for a configured bucket, and exits
    /// 254 with stderr naming the exact NoSuchWebsiteConfiguration message for an unconfigured one.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-website-hosting-cli-exit-status-separates-configured-from-unconfigured")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var site = await AclBucket(ctx, "sim2real-scn-web-site-", Check);
        var plain = await AclBucket(ctx, "sim2real-scn-web-plain-", Check);
        await PutWebsite(s3, site, IndexOnlyWebsite());

        var ok = await Cli(ctx, site);
        Ensure(ok.ReturnCode == 0, $"get-bucket-website on {Py.Repr(site)} must exit 0; rc={ok.ReturnCode} stderr={Py.Repr(ok.Stderr)}");
        Ensure(Py.Equal(ok.Document, IndexOnlyWebsite()), $"the CLI must print exactly the stored document; printed {Py.Repr(ok.Document)}");

        var no = await Cli(ctx, plain);
        Ensure(
            no.ReturnCode == 254,
            $"get-bucket-website on unconfigured {Py.Repr(plain)} must exit 254 (a service error); rc={no.ReturnCode} stderr={Py.Repr(no.Stderr)}");
        var expectedStderr =
            "\naws: [ERROR]: An error occurred (NoSuchWebsiteConfiguration) when calling the " +
            $"GetBucketWebsite operation: {NoWebsiteConfigurationMessage}\n";
        Ensure(no.Stderr == expectedStderr, $"the CLI's stderr must name the exact service error; got {Py.Repr(no.Stderr)}");
        Ensure(no.Document is null, $"a refused read must print nothing on stdout; got {Py.Repr(no.Document)}");
    }

    /// <summary>The CLI's exit status, the document it prints, and its stderr.</summary>
    private static async Task<(int ReturnCode, Dictionary<string, object?>? Document, string Stderr)> Cli(FidelityContext ctx, string bucket)
    {
        var (status, code, message) = await Raw(ctx, "GET", $"{bucket}?website");
        if (status >= 300)
        {
            return (254, null, $"\naws: [ERROR]: An error occurred ({code}) when calling the GetBucketWebsite operation: {message}\n");
        }

        return (0, await Website(ctx.S3, bucket), string.Empty);
    }
}
