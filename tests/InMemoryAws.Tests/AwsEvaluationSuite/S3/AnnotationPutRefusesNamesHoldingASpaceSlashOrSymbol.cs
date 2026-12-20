// Translated from behavioral/s3/check_annotation_put_refuses_names_holding_a_space_slash_or_symbol.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.annotation-put-refuses-names-holding-a-space-slash-or-symbol</summary>
[Category("AwsEvaluationSuite")]
public sealed class AnnotationPutRefusesNamesHoldingASpaceSlashOrSymbol
{
    private const string Key = "docs/contract.txt";

    private static readonly (string Name, string Payload)[] Accepted =
    [
        ("2nd.legal-review", "cleared by counsel"),
        ("ελεγχος_01", "checked twice"),
    ];

    private static readonly string[] RefusedNames = ["legal review", "legal/review", "legal-review✓"];

    private static readonly (string? Code, string? Message, int Status) BadCharacters =
        ("InvalidAnnotation", "Your annotation name contains invalid characters.", 400);

    /// <summary>
    /// Annotation names take letters of any script, digits, underscore, period and hyphen, even as the
    /// first character; a space, a slash or a non-letter symbol is refused and nothing is stored for it.
    /// </summary>
    [Test]
    [DisplayName("s3.annotation-put-refuses-names-holding-a-space-slash-or-symbol")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-annchar-");
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Key, ContentBody = "terms of the signed agreement" });

        foreach (var (name, payload) in Accepted)
        {
            var echoed = (await S3Fidelity.PutAnnotation(s3, bucket, Key, name, Encoding.UTF8.GetBytes(payload))).AnnotationName;
            Ensure(echoed == name, $"writing {Py.Repr(name)} echoed the name {Py.Repr(echoed)}");
        }

        foreach (var name in RefusedNames)
        {
            var got = await S3Fidelity.RefusalWithStatus(
                () => S3Fidelity.PutAnnotation(s3, bucket, Key, name, "cleared by counsel"u8.ToArray()),
                "S3 stored an annotation it should refuse");
            Ensure(got == BadCharacters, $"the name {Py.Repr(name)} was answered with {S3Fidelity.Repr(got)}");
        }

        var listed = await S3Fidelity.AllAnnotationNames(s3, bucket, Key);
        List<string> expected = [.. Accepted.Select(a => a.Name).Order(StringComparer.Ordinal)];
        Ensure(listed.SequenceEqual(expected), $"the object lists annotations {Py.Repr(listed)}, expected {Py.Repr(expected)}");
        foreach (var (name, payload) in Accepted)
        {
            var text = Encoding.UTF8.GetString(await S3Fidelity.AnnotationPayload(s3, bucket, Key, name));
            Ensure(text == payload, $"annotation {Py.Repr(name)} read back {Py.Repr(text)}, expected {Py.Repr(payload)}");
        }
    }
}
