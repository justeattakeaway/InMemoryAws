// Translated from behavioral/s3/check_copy_object_replace_tagging_over_length_value_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.copy-object-replace-tagging-over-length-value-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CopyObjectReplaceTaggingOverLengthValueRejected
{
    private const int ValueLimit = 256;
    private static readonly (string? Code, string? Message, int Status) ValueInvalid = ("InvalidTag", "The TagValue you have provided is invalid", 400);

    /// <summary>
    /// CopyObject with TaggingDirective REPLACE and a 257-character tag value is refused InvalidTag
    /// and writes no copy; a 256-character value copies the bytes and leaves the source's tags alone.
    /// </summary>
    [Test]
    [DisplayName("s3.copy-object-replace-tagging-over-length-value-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-copy-tagval-");
        const string sourceKey = "originals/invoice-17.json";
        var sourceBytes = "{\"invoice\": 17, \"amount\": \"12.50\"}"u8.ToArray();
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = sourceKey, InputStream = new MemoryStream(sourceBytes), TagSet = [new Tag { Key = "tier", Value = "gold" }] });
        const string targetKey = "copies/invoice-17.json";

        var error = await S3Fidelity.ExpectError(() => s3.CopyObjectAsync(Copy(bucket, sourceKey, targetKey, new string('v', ValueLimit + 1))), "the copy should have been refused but returned a response");
        var got = (error.Code, error.Message, (int)error.StatusCode);
        Ensure(got == ValueInvalid, $"a {ValueLimit + 1}-character tag value gave ({Py.Repr(got.Code)}, {Py.Repr(got.Message)}, {got.Item3}), expected ({Py.Repr(ValueInvalid.Code)}, {Py.Repr(ValueInvalid.Message)}, {ValueInvalid.Status})");
        Ensure((await S3CoreFidelity.ListAllKeys(s3, bucket, "copies/")).Count == 0, "the refused copy wrote a destination object");

        var longest = new string('v', ValueLimit);
        await s3.CopyObjectAsync(Copy(bucket, sourceKey, targetKey, longest));
        var copiedTags = (await s3.GetObjectTaggingAsync(new GetObjectTaggingRequest { BucketName = bucket, Key = targetKey })).Tagging;
        Ensure(S3Fidelity.TagsAre(copiedTags, ("note", longest)), $"the copy's tag set is {S3Fidelity.TagRepr(copiedTags)}, expected only the {ValueLimit}-character note");
        var sourceTags = (await s3.GetObjectTaggingAsync(new GetObjectTaggingRequest { BucketName = bucket, Key = sourceKey })).Tagging;
        Ensure(S3Fidelity.TagsAre(sourceTags, ("tier", "gold")), $"replacing the copy's tags changed the source's to {S3Fidelity.TagRepr(sourceTags)}");
        var copied = await S3Fidelity.GetBytes(s3, bucket, targetKey);
        Ensure(copied.SequenceEqual(sourceBytes), $"the copy's bytes are {Py.Repr(copied)}, not the source's");
    }

    private static CopyObjectRequest Copy(string bucket, string sourceKey, string targetKey, string note) => new()
    {
        SourceBucket = bucket,
        SourceKey = sourceKey,
        DestinationBucket = bucket,
        DestinationKey = targetKey,
        TaggingDirective = TaggingDirective.REPLACE,
        TagSet = [new Tag { Key = "note", Value = note }],
    };
}
