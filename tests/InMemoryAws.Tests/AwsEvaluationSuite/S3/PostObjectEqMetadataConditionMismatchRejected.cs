// Translated from behavioral/s3/check_post_object_eq_metadata_condition_mismatch_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.post-object-eq-metadata-condition-mismatch-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PostObjectEqMetadataConditionMismatchRejected
{
    private const string Check = "post-object-eq-metadata-condition-mismatch-rejected";
    private const string Field = "x-amz-meta-shipment";
    private const string Required = "shipment-0419";
    private const string Other = "shipment-0420";
    private static readonly byte[] Content = "packing list: 3 crates, 1 pallet\n"u8.ToArray();

    /// <summary>
    /// A form whose metadata field differs from the policy's eq condition is refused with 403
    /// AccessDenied quoting that condition and stores nothing; the matching value is stored with it.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/developerguide/sigv4-HTTPPOSTConstructPolicy.html
    /// </summary>
    [Test]
    [DisplayName("s3.post-object-eq-metadata-condition-mismatch-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-posteq-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        var url = $"https://{bucket}.s3.{ctx.Region}.amazonaws.com/";

        async Task<List<KeyValuePair<string, string>>> Form(string key, string value)
        {
            var (_, fields) = await S3Fidelity.PresignedPost(ctx, s3, bucket, key, 900, S3PostCondition.ExactMatch(Field, Required));
            fields.RemoveAll(f => f.Key == Field);
            fields.Add(new KeyValuePair<string, string>(Field, value));
            return fields;
        }

        var (status, body) = await S3Fidelity.PostForm(ctx, url, await Form("manifests/matching.txt", Required), "packing.txt", Content, "text/plain");
        Ensure(status == 204, $"the form with the required {Field} answered {status}: {Py.Repr(body)}");
        var head = await s3.GetObjectMetadataAsync(bucket, "manifests/matching.txt");
        var metadata = S3Fidelity.UserMetadata(head.Metadata);
        Ensure(
            metadata.Count == 1 && metadata.GetValueOrDefault("shipment") == Required,
            $"the accepted upload stored metadata {Py.Repr(metadata)}, expected shipment={Py.Repr(Required)}");

        (status, body) = await S3Fidelity.PostForm(ctx, url, await Form("manifests/mismatched.txt", Other), "packing.txt", Content, "text/plain");
        Ensure(status >= 300, $"the upload was expected to be refused but answered {status}: {Py.Repr(body)}");
        var error = S3Fidelity.XmlFields(body) ?? throw Fail($"the refusal is not an XML document: {Py.Repr(body)}");
        var got = (status, error.GetValueOrDefault("Code"), error.GetValueOrDefault("Message"));
        var expected = (403, "AccessDenied", $"Invalid according to Policy: Policy Condition failed: [\"eq\", \"${Field}\", \"{Required}\"]");
        Ensure(got == expected, $"a {Field} of {Py.Repr(Other)} was answered {Py.Repr(got)}, expected {Py.Repr(expected)}");
        var (code, _) = await S3Fidelity.HeadError(s3, bucket, "manifests/mismatched.txt", "'manifests/mismatched.txt' exists but should not");
        Ensure(code == "404", $"HeadObject on the refused key gave {Py.Repr(code)}, expected '404'");
    }
}
