// Translated from behavioral/s3/check_sseinv_default_encryption_with_zero_or_two_rules_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.sseinv-default-encryption-with-zero-or-two-rules-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class SseinvDefaultEncryptionWithZeroOrTwoRulesRejected
{
    /// <summary>The exact message real AWS returns for both cardinalities.</summary>
    private const string MalformedXmlMsg = "The XML you provided was not well-formed or did not validate against our published schema";

    /// <summary>
    /// A default-encryption configuration must hold exactly one rule: zero or two is MalformedXML,
    /// and a refused put leaves the existing single rule in place.
    /// </summary>
    [Test]
    [DisplayName("s3.sseinv-default-encryption-with-zero-or-two-rules-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3SseInv.Bucket(ctx, FidelityContext.UniqueName("sim2real-sseinv-rules-"));
        await S3SseInv.SetDefault(s3, bucket, "aws:kms"); // positive control: one rule is accepted
        var before = await S3SseInv.DefaultRule(s3, bucket);

        static ServerSideEncryptionRule Rule(ServerSideEncryptionMethod algorithm) => new()
        {
            ServerSideEncryptionByDefault = new ServerSideEncryptionByDefault { ServerSideEncryptionAlgorithm = algorithm },
        };

        foreach (var rules in new List<ServerSideEncryptionRule>[] { [], [Rule(ServerSideEncryptionMethod.AWSKMS), Rule(ServerSideEncryptionMethod.AES256)] })
        {
            var (code, message) = await S3Fidelity.ErrorPair(
                () => s3.PutBucketEncryptionAsync(new PutBucketEncryptionRequest
                {
                    BucketName = bucket,
                    ServerSideEncryptionConfiguration = new ServerSideEncryptionConfiguration { ServerSideEncryptionRules = rules },
                }),
                "the call succeeded; real AWS rejects it, so there is no error to read");
            Ensure(code == "MalformedXML", $"a configuration with {rules.Count} rules must be MalformedXML, got {Py.Repr(code)}");
            Ensure(
                message == MalformedXmlMsg,
                $"a configuration with {rules.Count} rules must carry the exact message {Py.Repr(MalformedXmlMsg)}; got {Py.Repr(message)}");
        }

        Ensure(Py.Equal(await S3SseInv.DefaultRule(s3, bucket), before), "a refused put changed the stored rule");
    }
}
