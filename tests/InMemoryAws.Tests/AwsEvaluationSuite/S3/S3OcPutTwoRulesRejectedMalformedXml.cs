// Translated from behavioral/s3/check_s3_oc_put_two_rules_rejected_malformed_xml.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-oc-put-two-rules-rejected-malformed-xml</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3OcPutTwoRulesRejectedMalformedXml
{
    /// <summary>
    /// An OwnershipControls document with two rules is MalformedXML, whether the values differ or
    /// repeat: Rules is modeled as an unbounded list, but the service accepts exactly one, and the
    /// refused put must leave the single existing rule unchanged.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-oc-put-two-rules-rejected-malformed-xml")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.NewBucket(ctx, "sim2real-oc-two-", r => r.ObjectOwnership = ObjectOwnership.BucketOwnerPreferred);
        var docs = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["distinct"] = ["ObjectWriter", "BucketOwnerEnforced"],
            ["repeated"] = ["ObjectWriter", "ObjectWriter"],
        };
        var results = new Dictionary<string, (string? Code, string? Message)>(StringComparer.Ordinal);
        foreach (var (name, values) in docs)
        {
            results[name] = await S3Fidelity.ErrorPair(() => PutRules(s3, bucket, values), "the call succeeded; real AWS rejects it");
        }

        Ensure(
            results.Count == 2 && results.Values.All(r => r == ("MalformedXML", MalformedMessage)),
            $"a two-rule OwnershipControls document must be MalformedXML; got {Py.Repr(results)}");
        var rules = await S3Fidelity.OwnershipRules(s3, bucket);
        Ensure(rules.SequenceEqual(["BucketOwnerPreferred"]), $"the refused puts must change nothing; got {Py.Repr(rules)}");
        await PutRules(s3, bucket, docs["repeated"][..1]);
        rules = await S3Fidelity.OwnershipRules(s3, bucket);
        Ensure(rules.SequenceEqual(["ObjectWriter"]), $"positive control: the same rule alone lands; got {Py.Repr(rules)}");
    }

    /// <summary>The exact message real AWS returns for a Rules list with more than one entry.</summary>
    private const string MalformedMessage = "The XML you provided was not well-formed or did not validate against our published schema";

    /// <summary><c>s3.put_bucket_ownership_controls(Bucket=bucket, OwnershipControls={"Rules": [...]})</c>.</summary>
    private static Task PutRules(IAmazonS3 s3, string bucket, string[] values) =>
        s3.PutBucketOwnershipControlsAsync(new PutBucketOwnershipControlsRequest
        {
            BucketName = bucket,
            OwnershipControls = new OwnershipControls { Rules = [.. values.Select(v => new OwnershipControlsRule { ObjectOwnership = new ObjectOwnership(v) })] },
        });
}
