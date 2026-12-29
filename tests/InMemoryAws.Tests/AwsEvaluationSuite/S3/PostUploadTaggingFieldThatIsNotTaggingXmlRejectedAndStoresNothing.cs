// Translated from behavioral/s3/check_post_upload_tagging_field_that_is_not_tagging_xml_rejected_and_stores_nothing.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.post-upload-tagging-field-that-is-not-tagging-xml-rejected-and-stores-nothing</summary>
[Category("AwsEvaluationSuite")]
public sealed class PostUploadTaggingFieldThatIsNotTaggingXmlRejectedAndStoresNothing
{
    private const string Check = "post-upload-tagging-field-that-is-not-tagging-xml-rejected-and-stores-nothing";

    /// <summary>
    /// A browser POST upload whose tagging field is a query string rather than a Tagging XML document
    /// is refused as malformed XML and stores no object; the same form with the XML stores the tags.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/object-tagging.html
    /// </summary>
    [Test]
    [DisplayName("s3.post-upload-tagging-field-that-is-not-tagging-xml-rejected-and-stores-nothing")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-posttag-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        // A POST policy that permits exactly this tagging value, so only its content can fail.
        var payload = "form payload with tags"u8.ToArray();
        Task<(int Status, byte[] Body)> Form(string key, string tagging) =>
            S3FieldForms.Submit(ctx, s3, bucket, key, [("tagging", tagging)], payload, $"form{Guid.NewGuid():N}", "upload.bin");

        const string badKey = "uploads/query-string-tags.bin";
        var (status, body) = await Form(badKey, "team=blue&tier=gold");
        Ensure(status == 400, $"a query-string tagging field got HTTP {status}: {S3Fidelity.Head(body, 300)}");
        var got = S3Fidelity.XmlCodeMessage(body);
        Ensure(
            got == ("MalformedXML", "The XML you provided was not well-formed or did not validate against our published schema"),
            $"a query-string tagging field was refused with {S3Fidelity.Repr(got)}");
        var absent = (await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, Prefix = badKey })).KeyCount;
        Ensure(absent == 0, $"the refused upload left {Py.Repr(absent)} object(s) under {Py.Repr(badKey)}");

        const string goodKey = "uploads/xml-tags.bin";
        const string document =
            "<Tagging><TagSet><Tag><Key>team</Key><Value>blue</Value></Tag>" +
            "<Tag><Key>tier</Key><Value>gold</Value></Tag></TagSet></Tagging>";
        (status, body) = await Form(goodKey, document);
        Ensure(status == 204, $"a Tagging XML field got HTTP {status}: {S3Fidelity.Head(body, 300)}");
        var stored = await S3Fidelity.GetBytes(s3, bucket, goodKey);
        Ensure(stored.SequenceEqual(payload), $"the accepted upload stored {Py.Repr(stored)}");
        var tagSet = (await S3Fidelity.ReadObjectTagSet(s3, bucket, goodKey)).Select(t => (t.Key, t.Value)).Order().ToList();
        Ensure(tagSet.SequenceEqual([("team", "blue"), ("tier", "gold")]), $"the stored object carries {Py.Repr(tagSet)}");
        var listed = await S3Fidelity.SortedKeys(s3, bucket);
        Ensure(listed.SequenceEqual([goodKey]), $"the bucket lists {Py.Repr(listed)}, expected only {Py.Repr(goodKey)}");
    }
}
