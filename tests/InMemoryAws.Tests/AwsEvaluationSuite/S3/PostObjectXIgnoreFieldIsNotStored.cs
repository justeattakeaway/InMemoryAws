// Translated from behavioral/s3/check_post_object_x_ignore_field_is_not_stored.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.post-object-x-ignore-field-is-not-stored</summary>
[Category("AwsEvaluationSuite")]
public sealed class PostObjectXIgnoreFieldIsNotStored
{
    private const string Check = "post-object-x-ignore-field-is-not-stored";

    /// <summary>
    /// A POST upload form field prefixed x-ignore- is dropped: it is stored neither as user metadata
    /// nor as a tag, while the user metadata and tag set the same form carries are stored.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/sigv4-HTTPPOSTConstructPolicy.html
    /// </summary>
    [Test]
    [DisplayName("s3.post-object-x-ignore-field-is-not-stored")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;

        // Virtual-hosted addressing names the bucket's Regional host, which a new bucket answers at once.
        var presigner = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-behav-postign-");

        const string key = "forms/with-ignored-field.txt";
        var content = "body sent beside an ignored form field"u8.ToArray();
        const string tagging = "<Tagging><TagSet><Tag><Key>stage</Key><Value>draft</Value></Tag></TagSet></Tagging>";

        // The form stores one metadata entry and one tag; the x-ignore- field rides beside them.
        var signed = await presigner.CreatePresignedPostAsync(new CreatePresignedPostRequest
        {
            BucketName = bucket,
            Key = key,
            Fields = new Dictionary<string, string> { ["x-amz-meta-origin"] = "form", ["tagging"] = tagging },
            Conditions = [S3PostCondition.ExactMatch("x-amz-meta-origin", "form"), S3PostCondition.ExactMatch("tagging", tagging)],
            Expires = ctx.Time.GetUtcNow().UtcDateTime.AddSeconds(600),
        });
        List<KeyValuePair<string, string>> fields = [.. signed.Fields, new("x-ignore-client-trace", "trace-0001")];
        var (status, body) = await S3Fidelity.PostForm(ctx, signed.Url, fields, "note.txt", content, "text/plain");
        Ensure(status == 204, $"a form carrying the field x-ignore-client-trace got {status}: {S3Fidelity.Head(body, 300)}");

        using var got = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key });
        var stored = await S3Fidelity.ReadBody(got);
        Ensure(stored.SequenceEqual(content), $"the stored object is {Py.Repr(stored)}, expected {Py.Repr(content)}");
        var metadata = S3Fidelity.UserMetadata(got.Metadata);
        Ensure(
            metadata.Count == 1 && metadata.GetValueOrDefault("origin") == "form",
            $"stored user metadata is {Py.Repr(metadata)}; expected only the form's " +
            "{'origin': 'form'}, with nothing from the x-ignore- field");
        var tagSet = (await s3.GetObjectTaggingAsync(new GetObjectTaggingRequest { BucketName = bucket, Key = key })).Tagging;
        Ensure(
            S3Fidelity.TagsAre(tagSet, ("stage", "draft")),
            $"the uploaded object carries tags {S3Fidelity.TagRepr(tagSet)}; expected only the form's stage=draft, " +
            "with nothing from the x-ignore- field");
    }
}
