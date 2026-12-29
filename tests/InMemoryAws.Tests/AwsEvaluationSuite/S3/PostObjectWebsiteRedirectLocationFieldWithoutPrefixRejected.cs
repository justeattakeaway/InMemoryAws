// Translated from behavioral/s3/check_post_object_website_redirect_location_field_without_prefix_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.post-object-website-redirect-location-field-without-prefix-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PostObjectWebsiteRedirectLocationFieldWithoutPrefixRejected
{
    private const string Check = "post-object-website-redirect-location-field-without-prefix-rejected";
    private const string Boundary = "redirformedge";

    /// <summary>
    /// A browser POST upload whose x-amz-website-redirect-location field lacks a '/', 'http://' or
    /// 'https://' prefix is refused with InvalidRedirectLocation; a '/'-prefixed value is stored.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/RESTObjectPOST.html
    /// </summary>
    [Test]
    [DisplayName("s3.post-object-website-redirect-location-field-without-prefix-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-postredir-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        var payload = "<html><body>moved</body></html>"u8.ToArray();

        const string goodKey = "pages/old.html";
        const string target = "/pages/new.html";
        var (status, raw) = await S3FieldForms.Submit(ctx, s3, bucket, goodKey, [("x-amz-website-redirect-location", target)], payload, Boundary);
        Ensure(status == 204, $"the form redirecting to {Py.Repr(target)} got HTTP {status}: {S3Fidelity.Head(raw, 300)}");
        var redirect = (await s3.GetObjectMetadataAsync(bucket, goodKey)).WebsiteRedirectLocation;
        Ensure(redirect == target, $"stored redirect is {Py.Repr(redirect)}, expected {Py.Repr(target)}");

        const string badKey = "pages/relative.html";
        (status, raw) = await S3FieldForms.Submit(ctx, s3, bucket, badKey, [("x-amz-website-redirect-location", "pages/new.html")], payload, Boundary);
        var error = S3Fidelity.XmlCodeMessage(raw);
        var got = (status, error.Code, error.Message);
        Ensure(
            got == (400, "InvalidRedirectLocation", "The website redirect location must have a prefix of 'http://' or 'https://' or '/'."),
            $"a form with an unprefixed redirect location got {Py.Repr(got)}: {S3Fidelity.Head(raw, 400)}");

        var missing = await S3FieldForms.ReadRefusal(s3, bucket, badKey);
        Ensure(
            missing == ("NoSuchKey", "The specified key does not exist."),
            $"reading the refused upload's key gave {S3Fidelity.Repr(missing)}; the refused form must store nothing");
        var body = await S3Fidelity.GetBytes(s3, bucket, goodKey);
        Ensure(body.SequenceEqual(payload), $"the redirecting object reads back as {Py.Repr(body)}, expected {Py.Repr(payload)}");
    }
}
