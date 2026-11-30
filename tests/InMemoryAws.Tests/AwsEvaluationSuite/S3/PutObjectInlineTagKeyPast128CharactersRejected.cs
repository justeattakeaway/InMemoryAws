// Translated from behavioral/s3/check_put_object_inline_tag_key_past_128_characters_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-object-inline-tag-key-past-128-characters-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutObjectInlineTagKeyPast128CharactersRejected
{
    private const int MaxKeyChars = 128;
    private static readonly (string? Code, string? Message) BadKey = ("InvalidTag", "The TagKey you have provided is invalid");

    /// <summary>
    /// PutObject whose x-amz-tagging key runs to 129 characters is refused InvalidTag and stores
    /// nothing, while a key of exactly 128 characters, counted as characters not bytes, is stored.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/tagging-managing.html
    /// </summary>
    [Test]
    [DisplayName("s3.put-object-inline-tag-key-past-128-characters-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-tagkeylen-");

        var cases = new (string Label, string Letter, string Key)[]
        {
            ("ascii", "q", "reports/ascii.txt"),

            // a two-byte UTF-8 letter: 128 of them are 256 bytes but 128 Unicode characters
            ("multibyte", "é", "reports/multibyte.txt"),
        };
        foreach (var (label, letter, key) in cases)
        {
            var tooLong = string.Concat(Enumerable.Repeat(letter, MaxKeyChars + 1));
            var got = await S3Fidelity.ErrorPair(
                () => S3Fidelity.PutWithInlineTags(s3, bucket, key, "payload"u8.ToArray(), (tooLong, "kept")),
                "S3 accepted a request it should refuse");
            Ensure(got == BadKey, $"a {MaxKeyChars + 1}-character {label} tag key gave {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(BadKey)}");
            var left = await S3CoreFidelity.ListAllKeys(s3, bucket, key);
            Ensure(left.Count == 0, $"the refused {label} PutObject still stored {Py.Repr(left)}");

            var atLimit = string.Concat(Enumerable.Repeat(letter, MaxKeyChars));
            var body = Encoding.UTF8.GetBytes($"{label} body");
            await S3Fidelity.PutWithInlineTags(s3, bucket, key, body, (atLimit, "kept"));
            var stored = S3Fidelity.TagSetAsMap(await S3Fidelity.ReadObjectTagSet(s3, bucket, key));
            Ensure(
                Py.Equal(stored, new Dictionary<string, object?> { [atLimit] = "kept" }),
                $"a {MaxKeyChars}-character {label} tag key read back as {Py.Repr(stored.ToDictionary(kv => kv.Key.Length, kv => kv.Value))} (key length: value)");
            var read = await S3Fidelity.GetBytes(s3, bucket, key);
            Ensure(read.AsSpan().SequenceEqual(body), $"the {label} object read back {Py.Repr(read)}, expected {Py.Repr(body)}");
        }
    }
}
