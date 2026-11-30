// Translated from behavioral/s3/check_sseinv_unknown_sse_algorithm_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.sseinv-unknown-sse-algorithm-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class SseinvUnknownSseAlgorithmRejected
{
    /// <summary>The exact message real AWS returns for every SSEAlgorithm outside the enum.</summary>
    private const string MalformedXmlMsg = "The XML you provided was not well-formed or did not validate against our published schema";

    /// <summary>
    /// An SSEAlgorithm outside the enum is MalformedXML and leaves the stored rule unchanged; the
    /// validation is an exact-value enum, not a prefix match: `aws:kms:foo` looks KMS-shaped and is
    /// still refused.
    /// </summary>
    [Test]
    [DisplayName("s3.sseinv-unknown-sse-algorithm-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3SseInv.Bucket(ctx, FidelityContext.UniqueName("sim2real-sseinv-alg-"));

        foreach (var algorithm in new[] { "aws:kms:dsse", "aws:kms", "AES256" }) // positive controls, in turn
        {
            await S3SseInv.SetDefault(s3, bucket, algorithm);
            var got = ((Dictionary<string, object?>)(await S3SseInv.DefaultRule(s3, bucket))["ApplyServerSideEncryptionByDefault"]!)["SSEAlgorithm"];
            Ensure(got as string == algorithm, $"{Py.Repr(algorithm)} round-tripped as {Py.Repr(got)}");
        }

        var before = await S3SseInv.DefaultRule(s3, bucket);

        foreach (var bogus in new[] { "aws:foo", "aws:kms:foo" })
        {
            var (code, message) = await S3Fidelity.ErrorPair(
                () => S3SseInv.SetDefault(s3, bucket, bogus),
                "the call succeeded; real AWS rejects it, so there is no error to read");
            Ensure(code == "MalformedXML", $"SSEAlgorithm {Py.Repr(bogus)} must be MalformedXML, got {Py.Repr(code)}");
            Ensure(message == MalformedXmlMsg, $"SSEAlgorithm {Py.Repr(bogus)} must carry the exact message {Py.Repr(MalformedXmlMsg)}; got {Py.Repr(message)}");
        }

        Ensure(Py.Equal(await S3SseInv.DefaultRule(s3, bucket), before), "a refused put changed the stored rule");
    }
}
