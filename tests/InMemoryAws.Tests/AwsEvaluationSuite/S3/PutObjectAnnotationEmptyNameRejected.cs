// Translated from behavioral/s3/check_put_object_annotation_empty_name_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-object-annotation-empty-name-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutObjectAnnotationEmptyNameRejected
{
    private static readonly (string? Code, string? Message, int Status) NameRequired =
        ("UserAnnotationNameMustBeSpecified", "You must specify a user annotation name.", 400);

    /// <summary>
    /// PutObjectAnnotation with an empty annotation name is refused with 400
    /// UserAnnotationNameMustBeSpecified and stores nothing, while a one-character name is accepted.
    /// </summary>
    [Test]
    [DisplayName("s3.put-object-annotation-empty-name-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-annot-empty-");

        const string key = "reports/quarterly.csv";
        var body = "region,total\nwest,42\n"u8.ToArray();
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(body) });

        // The shortest legal name is the neighbour of the empty one.
        var kept = await S3Fidelity.PutAnnotation(s3, bucket, key, "q", "reviewed"u8.ToArray());
        Ensure((int)kept.HttpStatusCode == 200, $"a one-character annotation name was not accepted: HTTP {(int)kept.HttpStatusCode}");

        // The .NET SDK refuses an empty AnnotationName before sending: the request boto3 sends goes out raw.
        var raw = await S3Fidelity.SignedRaw(ctx, "PUT", bucket, key, [("annotation", ""), ("annotationName", "")], body: "orphan"u8.ToArray());
        var got = raw.Status < 300
            ? throw Fail($"the call was expected to be refused but returned HTTP {raw.Status}")
            : (raw.Code, raw.Message, raw.Status);
        Ensure(got == NameRequired, $"an empty annotation name gave {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(NameRequired)}");

        var listed = await S3Fidelity.ListAnnotations(s3, bucket, key);
        var names = S3Fidelity.AnnotationNames(listed);
        Ensure(names.SequenceEqual(["q"]), $"the object's annotations are {Py.Repr(names)}, expected only 'q'");
        Ensure(listed.AnnotationCount == 1, $"AnnotationCount is {Py.Repr(listed.AnnotationCount)} after one accepted and one refused put");

        var payload = await S3Fidelity.AnnotationPayload(s3, bucket, key, "q");
        Ensure(payload.SequenceEqual("reviewed"u8.ToArray()), $"the kept annotation's payload is {Py.Repr(payload)}");

        var content = await S3Fidelity.GetBytes(s3, bucket, key);
        Ensure(content.SequenceEqual(body), $"the annotated object's bytes changed to {Py.Repr(content)}");
    }
}
