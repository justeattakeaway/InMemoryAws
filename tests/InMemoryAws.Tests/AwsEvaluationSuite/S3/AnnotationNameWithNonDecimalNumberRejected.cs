// Translated from behavioral/s3/check_annotation_name_with_non_decimal_number_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.annotation-name-with-non-decimal-number-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class AnnotationNameWithNonDecimalNumberRejected
{
    private const string Check = "annotation-name-with-non-decimal-number-rejected";
    private const string Key = "scans/page.tif";
    private static readonly (string? Code, string? Message, int Status) BadChars = ("InvalidAnnotation", "Your annotation name contains invalid characters.", 400);

    /// <summary>Decimal digits of other scripts: ARABIC-INDIC DIGIT THREE, BENGALI DIGIT SEVEN, FULLWIDTH DIGIT FIVE.</summary>
    private static readonly Dictionary<string, byte[]> Decimal = new()
    {
        ["page٣"] = "arabic-indic"u8.ToArray(),
        ["page৭"] = "bengali"u8.ToArray(),
        ["page５"] = "fullwidth"u8.ToArray(),
    };

    /// <summary>Numbers that are not decimal digits: VULGAR FRACTION ONE HALF, SUPERSCRIPT TWO, ROMAN NUMERAL EIGHT.</summary>
    private static readonly string[] NonDecimal = ["page½", "page²", "pageⅧ"];

    /// <summary>
    /// An annotation name may hold decimal digits of any script, but a fraction, superscript or
    /// Roman numeral is refused as an invalid character and nothing is stored under it.
    /// </summary>
    [Test]
    [DisplayName("s3.annotation-name-with-non-decimal-number-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-ann-digits-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Key, InputStream = new MemoryStream("II*\0scan"u8.ToArray()) });

        foreach (var (name, payload) in Decimal)
        {
            var output = await S3Fidelity.PutAnnotation(s3, bucket, Key, name, payload);
            Ensure(output.AnnotationName == name, $"the put of {Py.Repr(name)} echoed {Py.Repr(output.AnnotationName)}");
        }

        foreach (var name in NonDecimal)
        {
            var got = await S3Fidelity.RefusalWithStatus(() => S3Fidelity.PutAnnotation(s3, bucket, Key, name, "refused"u8.ToArray()));
            Ensure(got == BadChars, $"a put named {Py.Repr(name)} answered {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(BadChars)}");
        }

        var names = await S3Fidelity.SortedAnnotationNames(s3, bucket, Key);
        var expected = Decimal.Keys.Order(StringComparer.Ordinal).ToList();
        Ensure(names.SequenceEqual(expected), $"the object lists {Py.Repr(names)}, expected only {Py.Repr(expected)}");
        foreach (var (name, payload) in Decimal)
        {
            var read = await S3Fidelity.AnnotationPayload(s3, bucket, Key, name);
            Ensure(read.SequenceEqual(payload), $"annotation {Py.Repr(name)} reads {Py.Repr(read)}, expected {Py.Repr(payload)}");
        }
    }
}
