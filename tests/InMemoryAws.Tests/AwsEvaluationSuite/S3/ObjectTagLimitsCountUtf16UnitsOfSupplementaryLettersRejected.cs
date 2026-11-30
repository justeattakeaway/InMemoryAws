// Translated from behavioral/s3/check_object_tag_limits_count_utf16_units_of_supplementary_letters_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.object-tag-limits-count-utf16-units-of-supplementary-letters-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ObjectTagLimitsCountUtf16UnitsOfSupplementaryLettersRejected
{
    /// <summary>
    /// U+20000 is a CJK ideograph (a letter) outside the Basic Multilingual Plane: one code point,
    /// two UTF-16 code units. U+4E00 is a letter inside it: one code point, one code unit.
    /// </summary>
    private static readonly string Wide = char.ConvertFromUtf32(0x20000);

    private const string Narrow = "一";

    /// <summary>
    /// Object tag key and value limits (128 and 256) count UTF-16 code units, so a supplementary
    /// letter costs two: 64 and 128 of them fit, 65 and 129 are refused while 129 BMP letters fit.
    /// </summary>
    [Test]
    [DisplayName("s3.object-tag-limits-count-utf16-units-of-supplementary-letters-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-tagu16-");
        await S3Fidelity.TagBucket(s3, bucket, "object-tag-limits-count-utf16-units-of-supplementary-letters-rejected");

        const string key = "docs/report.txt";
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = "tag limit subject" });

        var fullKey = Repeat(Wide, 64);
        var fullValue = Repeat(Wide, 128);
        Ensure((fullKey.Length, fullValue.Length) == (128, 256), "setup: unit counts are off");

        // At the limit, measured in UTF-16 units: accepted and stored exactly.
        await PutTags(s3, bucket, key, (fullKey, "k"), ("v", fullValue));
        var stored = await TagMap(s3, bucket, key);
        Ensure(
            Same(stored, (fullKey, "k"), ("v", fullValue)),
            $"tags at 128 key units and 256 value units did not round-trip; read back {CodePoints(stored)} as (code points key, value)");

        // Legal neighbour: 129 BMP letters are 129 code points and 129 units, well inside the limit.
        var narrowValue = Repeat(Narrow, 129);
        await PutTags(s3, bucket, key, ("narrow", narrowValue));
        stored = await TagMap(s3, bucket, key);
        Ensure(Same(stored, ("narrow", narrowValue)), $"129 BMP letters were not stored as the tag value; read back {CodePoints(stored)} as code points per key");

        // One supplementary letter past the value limit: 129 code points but 258 units.
        var got = await Refusal(() => PutTags(s3, bucket, key, ("wide", Repeat(Wide, 129))));
        Ensure(
            got == ("InvalidTag", "The TagValue you have provided is invalid"),
            $"a tag value of 129 supplementary letters (258 UTF-16 units) answered {S3Fidelity.Repr(got)}");

        // One supplementary letter past the key limit: 65 code points but 130 units.
        got = await Refusal(() => PutTags(s3, bucket, key, (Repeat(Wide, 65), "x")));
        Ensure(
            got == ("InvalidTag", "The TagKey you have provided is invalid"),
            $"a tag key of 65 supplementary letters (130 UTF-16 units) answered {S3Fidelity.Repr(got)}");

        // Neither refusal replaced the tag set the neighbour wrote.
        var after = await TagMap(s3, bucket, key);
        Ensure(Same(after, ("narrow", narrowValue)), $"a refused PutObjectTagging changed the stored tags; now {CodePoints(after)} as code points per key");

        // The same limits apply to tags sent with the upload itself.
        const string uploadKey = "docs/tagged-at-upload.txt";
        got = await Refusal(() => PutTagged(ctx, bucket, uploadKey, "wide=" + string.Concat(Enumerable.Repeat("%F0%A0%80%80", 129))));
        Ensure(got == ("InvalidTag", "The TagValue you have provided is invalid"), $"PutObject with a 258-unit tag value answered {S3Fidelity.Repr(got)}");
        var listed = await S3CoreFidelity.ListAllKeys(s3, bucket, uploadKey);
        Ensure(listed.Count == 0, $"the refused upload left an object behind: {Py.Repr(listed)}");
        await PutTagged(ctx, bucket, uploadKey, "wide=" + string.Concat(Enumerable.Repeat("%F0%A0%80%80", 128)));
        stored = await TagMap(s3, bucket, uploadKey);
        Ensure(Same(stored, ("wide", fullValue)), $"PutObject with a 256-unit tag value stored {CodePoints(stored)} as code points per key");
    }

    private static string Repeat(string text, int count) => string.Concat(Enumerable.Repeat(text, count));

    private static Task PutTags(IAmazonS3 s3, string bucket, string key, params (string Key, string Value)[] tags) =>
        s3.PutObjectTaggingAsync(new PutObjectTaggingRequest
        {
            BucketName = bucket,
            Key = key,
            Tagging = new Tagging { TagSet = [.. tags.Select(t => new Tag { Key = t.Key, Value = t.Value })] },
        });

    /// <summary>
    /// <c>s3.put_object(Bucket=bucket, Key=key, Body=b"x", Tagging=header)</c>, the <c>x-amz-tagging</c>
    /// header sent exactly as written (the .NET SDK builds the header from a tag set itself).
    /// </summary>
    private static Task PutTagged(FidelityContext ctx, string bucket, string key, string header)
    {
        var client = ctx.S3ClientBeforeSign(request =>
        {
            if (request.OriginalRequest is PutObjectRequest)
            {
                S3Fidelity.SetRequestHeader(request, "x-amz-tagging", header);
            }
        });
        return client.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = "x" });
    }

    /// <summary><c>_tag_map(s3, bucket, key)</c>.</summary>
    private static async Task<Dictionary<string, string>> TagMap(IAmazonS3 s3, string bucket, string key) =>
        ((await s3.GetObjectTaggingAsync(new GetObjectTaggingRequest { BucketName = bucket, Key = key })).Tagging ?? [])
            .ToDictionary(t => t.Key, t => t.Value, StringComparer.Ordinal);

    private static bool Same(Dictionary<string, string> got, params (string Key, string Value)[] want) =>
        got.Count == want.Length && want.All(w => got.TryGetValue(w.Key, out var v) && v == w.Value);

    /// <summary>Each tag as (code points in its key, code points in its value).</summary>
    private static string CodePoints(Dictionary<string, string> tags) =>
        Py.Repr(tags.Select(t => (new StringInfo(t.Key).LengthInTextElements, new StringInfo(t.Value).LengthInTextElements)).ToList());

    private static async Task<(string? Code, string? Message)> Refusal(Func<Task> call)
    {
        var error = await S3Fidelity.Error(call, "the call was expected to be refused but returned");
        return (error.Code, error.Message);
    }
}
