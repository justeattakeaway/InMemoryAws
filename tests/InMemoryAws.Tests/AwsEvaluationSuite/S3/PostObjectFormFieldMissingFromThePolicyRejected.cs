// Translated from behavioral/s3/check_post_object_form_field_missing_from_the_policy_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.post-object-form-field-missing-from-the-policy-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PostObjectFormFieldMissingFromThePolicyRejected
{
    private const string Check = "post-object-form-field-missing-from-the-policy-rejected";
    private const string Uncovered = "x-amz-meta-reviewer";
    private const string Ignored = "x-ignore-reviewer";
    private static readonly byte[] Content = "draft chapter seven, second pass\n"u8.ToArray();

    /// <summary>
    /// A form carrying a metadata field no policy condition covers is refused with 403 AccessDenied
    /// naming that field and stores nothing, while the same field under the x-ignore- prefix is allowed.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/developerguide/sigv4-HTTPPOSTConstructPolicy.html
    /// </summary>
    [Test]
    [DisplayName("s3.post-object-form-field-missing-from-the-policy-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-postextra-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        var url = $"https://{bucket}.s3.{ctx.Region}.amazonaws.com/";

        async Task<List<KeyValuePair<string, string>>> Form(string key, string extra)
        {
            var (_, fields) = await S3Fidelity.PresignedPost(ctx, s3, bucket, key, 900);
            fields.Add(new KeyValuePair<string, string>(extra, "jane-doe"));
            return fields;
        }

        var (status, body) = await S3Fidelity.PostForm(ctx, url, await Form("drafts/ignored-field.txt", Ignored), "chapter.txt", Content, "text/plain");
        Ensure(status == 204, $"the form with an uncovered {Ignored} field answered {status}: {Py.Repr(body)}");
        using (var stored = await s3.GetObjectAsync(bucket, "drafts/ignored-field.txt"))
        {
            Ensure((await S3Fidelity.ReadBody(stored)).AsSpan().SequenceEqual(Content), "the accepted upload stored different bytes");
            var metadata = S3Fidelity.UserMetadata(stored.Metadata);
            Ensure(metadata.Count == 0, $"the {Ignored} field was stored as {Py.Repr(metadata)}");
        }

        (status, body) = await S3Fidelity.PostForm(ctx, url, await Form("drafts/uncovered-field.txt", Uncovered), "chapter.txt", Content, "text/plain");
        Ensure(status >= 300, $"the upload was expected to be refused but answered {status}: {Py.Repr(body)}");
        var error = S3Fidelity.XmlFields(body) ?? throw Fail($"the refusal is not an XML document: {Py.Repr(body)}");
        var got = (status, error.GetValueOrDefault("Code"), error.GetValueOrDefault("Message"));
        var expected = (403, "AccessDenied", $"Invalid according to Policy: Extra input fields: {Uncovered}");
        Ensure(got == expected, $"an uncovered {Uncovered} field was answered {Py.Repr(got)}, expected {Py.Repr(expected)}");
        var (code, _) = await S3Fidelity.HeadError(s3, bucket, "drafts/uncovered-field.txt", "'drafts/uncovered-field.txt' exists but should not");
        Ensure(code == "404", $"HeadObject on the refused key gave {Py.Repr(code)}, expected '404'");
    }
}
