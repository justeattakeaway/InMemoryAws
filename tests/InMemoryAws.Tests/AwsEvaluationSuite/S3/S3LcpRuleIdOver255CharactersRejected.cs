// Translated from behavioral/s3/check_s3_lcp_rule_id_over_255_characters_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-lcp-rule-id-over-255-characters-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3LcpRuleIdOver255CharactersRejected
{
    /// <summary>The exact message S3 returns for an over-limit lifecycle rule ID.</summary>
    private const string IdTooLongMessage = "ID length should not exceed allowed limit of 255";

    /// <summary>
    /// A 256-character rule ID rejects the WHOLE document, even beside an otherwise-valid new rule. The
    /// invalid rule does not get dropped while its sibling lands: the refused PUT leaves the bucket's
    /// existing configuration untouched, not partially replaced by the valid half.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-lcp-rule-id-over-255-characters-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3LcpFidelity.MakeBucket(ctx);
        var atLimit = new string('r', 255);
        await S3Fidelity.PutLifecycle(s3, bucket, S3LcpFidelity.Expiring(atLimit, null, 3));
        var read = await S3LcpFidelity.SettledLifecycle(s3, bucket, r => S3LcpFidelity.RuleIds(r).SequenceEqual([atLimit]), $"the 255-character rule ID on {bucket}");
        Ensure(S3LcpFidelity.RuleIds(read).SequenceEqual([atLimit]), $"the 255-character ID read back as {Py.Repr(S3LcpFidelity.RuleIds(read))}");

        var (code, message) = await S3LcpFidelity.Error(() => S3Fidelity.PutLifecycle(
            s3, bucket, S3LcpFidelity.Expiring("extra-valid-rule", null, 5), S3LcpFidelity.Expiring(new string('r', 256), null, 3)));
        Ensure(code == "InvalidArgument", $"a 256-character rule ID: expected InvalidArgument, got {Py.Repr(code)}");
        Ensure(message == IdTooLongMessage, $"a 256-character rule ID: expected {Py.Repr(IdTooLongMessage)}, got {Py.Repr(message)}");

        var after = await S3LcpFidelity.AfterRefusal(s3, bucket);
        Ensure(
            S3LcpFidelity.RuleIds(after).SequenceEqual([atLimit]),
            "a document with one invalid rule must be refused WHOLE, not applied for its valid half: "
            + $"the rules are now {Py.Repr(S3LcpFidelity.RuleIds(after))}");
    }
}
