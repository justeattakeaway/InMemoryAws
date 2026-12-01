// Translated from behavioral/s3/check_put_object_tag_value_of_257_two_byte_letters_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-object-tag-value-of-257-two-byte-letters-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutObjectTagValueOf257TwoByteLettersRejected
{
    private const string Check = "put-object-tag-value-of-257-two-byte-letters-rejected";
    private const int Limit = 256;
    private const char Letter = 'é'; // one character, two bytes in UTF-8
    private static readonly (string? Code, string? Message) Refusal = ("InvalidTag", "The TagValue you have provided is invalid");

    /// <summary>
    /// PutObject limits an x-amz-tagging value by characters, not bytes: 256 two-byte letters are
    /// stored exactly, and 257 of them are refused InvalidTag with no object written.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/tagging-managing.html
    /// </summary>
    [Test]
    [DisplayName("s3.put-object-tag-value-of-257-two-byte-letters-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-tagchars-");

        var longest = new string(Letter, Limit);
        await S3Fidelity.PutWithInlineTags(s3, bucket, "notes/longest.txt", "longest"u8.ToArray(), ("remark", longest));
        var stored = S3Fidelity.TagSetAsDicts(await S3Fidelity.ReadObjectTagSet(s3, bucket, "notes/longest.txt"));
        var want = new List<Dictionary<string, object?>> { new() { ["Key"] = "remark", ["Value"] = longest } };
        Ensure(Py.Equal(stored, want), $"a value of {Limit} two-byte letters came back as {Py.Repr(stored)}");

        var got = await S3Fidelity.ErrorPair(
            () => S3Fidelity.PutWithInlineTags(s3, bucket, "notes/over.txt", "over"u8.ToArray(), ("remark", new string(Letter, Limit + 1))),
            "the request was accepted");
        Ensure(got == Refusal, $"a value of {Limit + 1} two-byte letters gave {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(Refusal)}");
        var status = await S3Fidelity.HeadObjectHttpStatus(s3, bucket, "notes/over.txt");
        Ensure(status == 404, $"the refused upload left an object behind: HeadObject answered {status}");

        var listed = (await S3CoreFidelity.ListAllKeys(s3, bucket, "notes/")).Order(StringComparer.Ordinal).ToList();
        Ensure(listed.SequenceEqual(["notes/longest.txt"]), $"the bucket lists {Py.Repr(listed)}; expected only the accepted upload");
    }
}
