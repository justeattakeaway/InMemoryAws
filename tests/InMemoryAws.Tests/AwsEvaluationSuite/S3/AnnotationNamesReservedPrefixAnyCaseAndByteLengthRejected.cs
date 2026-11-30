// Translated from behavioral/s3/check_annotation_names_reserved_prefix_any_case_and_byte_length_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.annotation-names-reserved-prefix-any-case-and-byte-length-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class AnnotationNamesReservedPrefixAnyCaseAndByteLengthRejected
{
    private const string Key = "names/subject.txt";
    private const string Reserved = "Your annotation name cannot start with 'aws' or 's3'.";
    private const string BadChars = "Your annotation name contains invalid characters.";
    private const string TooLong = "Your annotation name is too long.";

    /// <summary>One character, two UTF-8 bytes.</summary>
    private const string TwoByte = "é";

    /// <summary>
    /// The aws/s3 name prefixes are reserved in any letter case and a whitespace-only name is
    /// refused, while the length limit counts UTF-8 bytes: 256 two-byte letters fit, 257 do not.
    /// Only the accepted names are stored and listed.
    /// </summary>
    [Test]
    [DisplayName("s3.annotation-names-reserved-prefix-any-case-and-byte-length-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-annname-");
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Key, ContentBody = "parent object for annotation names" });

        Task<PutObjectAnnotationResponse> Put(string name, string payload) =>
            S3Fidelity.PutAnnotation(s3, bucket, Key, name, System.Text.Encoding.UTF8.GetBytes(payload));

        // Accepted neighbours: the reserved word away from the start, letters of other scripts,
        // and a name of exactly 512 bytes made of 256 characters.
        const string trailing = "label.s3";
        const string letters = "étiquette-文書";
        var fits = string.Concat(Enumerable.Repeat(TwoByte, 256));
        var accepted = new Dictionary<string, string>
        {
            [trailing] = "reserved word at the end",
            [letters] = "letters of any script",
            [fits] = "512 bytes",
        };
        foreach (var (name, payload) in accepted)
        {
            var output = await Put(name, payload);
            Ensure(output.AnnotationName == name, $"PutObjectAnnotation echoed {Py.Repr(output.AnnotationName)}");
        }

        foreach (var name in new[] { "S3Label", "Aws-owner" })
        {
            var err = await S3Fidelity.ErrorPair(() => Put(name, "reserved prefix"), "expected the annotation name to be refused, but it was stored");
            Ensure(err == ("InvalidAnnotation", Reserved), $"name {Py.Repr(name)} was refused with {S3Fidelity.Repr(err)}");
        }

        var blank = await S3Fidelity.ErrorPair(() => Put("   ", "whitespace only"), "expected the annotation name to be refused, but it was stored");
        Ensure(blank == ("InvalidAnnotation", BadChars), $"a whitespace-only name was refused with {S3Fidelity.Repr(blank)}");

        var over = string.Concat(Enumerable.Repeat(TwoByte, 257));
        var longErr = await S3Fidelity.ErrorPair(() => Put(over, "514 bytes"), "expected the annotation name to be refused, but it was stored");
        Ensure(longErr == ("AnnotationNameTooLong", TooLong), $"a 514-byte name was refused with {S3Fidelity.Repr(longErr)}");

        // The .NET SDK keeps no error members beyond Code and Message: the same request, sent raw, gives them.
        var path = $"{bucket}/{Key}?annotation&annotationName={Uri.EscapeDataString(over)}";
        var sizes = (
            await S3CoreFidelity.RawErrorDetail(ctx, HttpMethod.Put, path, "514 bytes", "Size"),
            await S3CoreFidelity.RawErrorDetail(ctx, HttpMethod.Put, path, "514 bytes", "MaxSizeAllowed"));
        Ensure(sizes == ("514", "512"), $"the refusal reported Size/MaxSizeAllowed ({Py.Repr(sizes.Item1)}, {Py.Repr(sizes.Item2)}), not bytes");

        // A reserved name is refused on read as well, before any lookup.
        var readErr = await S3Fidelity.ErrorPair(() => S3Fidelity.GetAnnotation(s3, bucket, Key, "S3Label"), "expected the annotation name to be refused, but it was stored");
        Ensure(readErr == ("InvalidAnnotation", Reserved), $"reading a reserved name gave {S3Fidelity.Repr(readErr)}");

        foreach (var (name, payload) in accepted)
        {
            var data = System.Text.Encoding.UTF8.GetString(await S3Fidelity.AnnotationPayload(s3, bucket, Key, name));
            Ensure(data == payload, $"annotation {Py.Repr(name[..Math.Min(20, name.Length)])} read back {Py.Repr(data)}, expected {Py.Repr(payload)}");
        }

        var names = await S3Fidelity.SortedAnnotationNames(s3, bucket, Key);
        var expected = accepted.Keys.Order(StringComparer.Ordinal).ToList();
        Ensure(names.SequenceEqual(expected), $"listed annotation names {Py.Repr(names)}, expected only the accepted three");
    }
}
