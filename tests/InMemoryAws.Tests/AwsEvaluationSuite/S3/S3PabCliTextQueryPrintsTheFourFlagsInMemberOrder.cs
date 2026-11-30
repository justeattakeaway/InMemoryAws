// Translated from behavioral/s3/check_s3_pab_cli_text_query_prints_the_four_flags_in_member_order.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-pab-cli-text-query-prints-the-four-flags-in-member-order</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3PabCliTextQueryPrintsTheFourFlagsInMemberOrder
{
    /// <summary>
    /// `get-public-access-block --output text` prints the four flags as one tab-separated line in
    /// member order: all True when fully blocked, BlockPublicAcls False when the put omitted it.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-pab-cli-text-query-prints-the-four-flags-in-member-order")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var full = await S3Fidelity.NewBucket(ctx, "sim2real-scn-pab-cli-", _ => { });
        var partial = await S3Fidelity.NewBucket(ctx, "sim2real-scn-pab-cli-", _ => { });
        await S3Fidelity.PutPab(s3, partial, ignoreAcls: true, policy: true, restrict: true);

        var lines = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var bucket in new[] { full, partial })
        {
            lines[bucket] = await CliFlags(s3, bucket);
        }

        Ensure(lines[full] == AllTrue, $"the fully blocked bucket must print exactly {Py.Repr(AllTrue)}; the CLI printed {Py.Repr(lines[full])}");
        Ensure(
            lines[partial] == "False\tTrue\tTrue\tTrue",
            $"the three-member bucket must print BlockPublicAcls first as False and the other three True, tab-separated; the CLI printed {Py.Repr(lines[partial])}");

        var deviant = lines.Where(p => p.Value != AllTrue).Select(p => p.Key).ToList();
        Ensure(
            deviant.SequenceEqual([partial]),
            $"the case-match must single out exactly the three-member bucket; it singled out {Py.Repr(deviant)} from {Py.Repr(lines)}");
    }

    private const string AllTrue = "True\tTrue\tTrue\tTrue";

    /// <summary>
    /// <c>_cli_flags(ctx, bucket)</c>: <c>aws s3api get-public-access-block --bucket &lt;bucket&gt; --query
    /// PublicAccessBlockConfiguration.[BlockPublicAcls,IgnorePublicAcls,BlockPublicPolicy,RestrictPublicBuckets]
    /// --output text</c>, without its trailing newline. The AWS CLI is not run here (as in the other CLI
    /// ports): the command is the request it sends, made through the SDK, and its output is rendered as
    /// the CLI renders a JMESPath list in text mode (Python's <c>str</c> of each value, tab-separated).
    /// </summary>
    private static async Task<string> CliFlags(IAmazonS3 s3, string bucket)
    {
        var config = (await s3.GetPublicAccessBlockAsync(new GetPublicAccessBlockRequest { BucketName = bucket })).PublicAccessBlockConfiguration;
        bool?[] values = [config?.BlockPublicAcls, config?.IgnorePublicAcls, config?.BlockPublicPolicy, config?.RestrictPublicBuckets];
        return string.Join("\t", values.Select(v => v switch { true => "True", false => "False", null => "None" }));
    }
}
